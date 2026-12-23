using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Diagnostics;
using BugReportApiSink = SimpleLauncher.Core.Services.DebugAndBugReport.BugReportApiSink;
using Serilog.Events;
using SimpleLauncher.Avalonia.Composition;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.SettingsDatabase;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.Services.Theme;
using SimpleLauncher.Avalonia.Services.TrayIcon;
using SimpleLauncher.Avalonia.Services.UsageStats;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Views;
using SimpleLauncher.Core;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.SettingsManager;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
#if WINDOWS
using SimpleLauncher.Avalonia.Services.TakeScreenshot;
#endif
namespace SimpleLauncher.Avalonia;

/// <summary>
///     Application entry point handling DI container setup, single-instance enforcement, and global error handling.
/// </summary>
public class App : Application, IDisposable
{
    private EventWaitHandle? _instanceSignal;
    private bool _isFirstInstance;
    private bool _ownsSingleInstanceMutex;

    private Mutex? _singleInstanceMutex;
    private FileStream? _singleInstanceLock;

    /// <summary>
    ///     Gets the application's dependency injection service provider.
    /// </summary>
    public static IServiceProvider ServiceProvider { get; private set; } = null!;

    #region IDisposable

    /// <summary>
    ///     Releases the single-instance mutex only when this thread actually owns it.
    ///     A losing instance (or one that opened an existing mutex) does not own it, and
    ///     <see cref="Mutex.ReleaseMutex" /> would throw <see cref="ApplicationException" />;
    ///     that race is benign and must not be reported as a bug (bug #68430).
    /// </summary>
    private void ReleaseSingleInstanceMutex()
    {
        if (!_ownsSingleInstanceMutex || _singleInstanceMutex is null) return;

        try
        {
            _singleInstanceMutex.ReleaseMutex();
        }
        catch (Exception ex) when (ex is ApplicationException or ObjectDisposedException or InvalidOperationException)
        {
            Log.Debug(ex, "Single-instance mutex was not owned at exit; ignoring release failure");
        }
        finally
        {
            _ownsSingleInstanceMutex = false;
        }
    }

    /// <summary>
    ///     Cleans up the single-instance mutex and event handle, and disposes the tray icon.
    /// </summary>
    public void Dispose()
    {
        // Unsubscribe global exception handlers
        AppDomain.CurrentDomain.UnhandledException -= CurrentDomain_UnhandledException;
        Dispatcher.UIThread.UnhandledException -= App_DispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= TaskScheduler_UnobservedTaskException;

        try
        {
            ServiceProvider?.GetService<AvaloniaTrayIconManager>()?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the tray icon manager");
        }

        // Cancel any running RetroAchievements hash scan and wait (bounded) so no
        // scan threads or CLI hashing processes are orphaned by the shutdown.
        try
        {
            ServiceProvider?.GetService<IRetroAchievementsHashScanner>()
                ?.CancelScanAndWaitAsync(TimeSpan.FromSeconds(10))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error canceling the RetroAchievements hash scan on shutdown");
        }

        try
        {
            var gamePadController = ServiceProvider?.GetService<GamePadController>();
            if (gamePadController is not null)
            {
                // Observe faults but don't block: Dispose would destroy the controller
                // while an awaited StopAsync is still in flight (AV-11).
                _ = gamePadController.StopAsync().ContinueWith(static t =>
                {
                    if (t.IsFaulted) Log.Debug(t.Exception, "Failed to stop the gamepad controller on shutdown");
                }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                gamePadController.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the gamepad controller");
        }

        try
        {
            ServiceProvider?.GetService<AvaloniaGameFileWatcherService>()?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the game file watcher service");
        }

        // WPF parity: close the debug window singleton and flush the log tail before exit.
        try
        {
            DebugWindow.ShutdownWindow();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error shutting down the debug window");
        }

        try
        {
            Log.CloseAndFlush();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error flushing the log on shutdown");
        }

        ReleaseSingleInstanceMutex();
        _singleInstanceMutex?.Dispose();
        _instanceSignal?.Dispose();
        _singleInstanceLock?.Dispose();
        GC.SuppressFinalize(this);
    }

    #endregion

    /// <summary>
    ///     Handles application startup including DI registration, single-instance check, and theme initialization.
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        // The XAML Previewer (Avalonia.Designer.HostApp) runs this App class too.
        // It must never acquire the single-instance mutex or start DI/logging,
        // otherwise real launches silently exit as "second instance".
        if (Design.IsDesignMode) return;

        // Detect if the application is running from a temporary extraction folder
        // (e.g., user double-clicked the .exe inside a ZIP/RAR archive). Shared with WPF.
        // AppImage type-2 mounts its payload under /tmp/.mount_* by design; that is a
        // packaged read-only install, not an archive viewer's temporary folder.
        if (!PackagingEnvironment.HasReadOnlyInstall &&
            TemporaryExtractionGuard.IsRunningFromTemporaryExtraction() && ShowTemporaryExtractionWarning())
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        var startupSw = System.Diagnostics.Stopwatch.StartNew();

        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        Dispatcher.UIThread.UnhandledException += App_DispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

        // Parse command-line arguments up front (WPF parity).
        // -debug    → open the debug window alongside the main window (WPF isDebugMode).
        // -whatsnew → show the update-history window; the updater restarts the app with
        //             this flag after a successful update (WPF displayHistoryWindow).
        var desktopLifetime = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var startupArgs = desktopLifetime?.Args ?? [];
        var isDebugMode = startupArgs.Any(static arg => arg.Equals("-debug", StringComparison.OrdinalIgnoreCase));
        var displayHistoryWindow =
            startupArgs.Any(static arg => arg.Equals("-whatsnew", StringComparison.OrdinalIgnoreCase));

        // Single-instance enforcement. The mutex name is shared with the WPF app, so only
        // one SimpleLauncher (WPF or Avalonia) can run at a time; a second launch signals
        // the running instance to come to the foreground and exits. --restarting skips the
        // check (WPF parity) so the app can replace itself while the previous process is
        // still shutting down.
        var isRestarting =
            startupArgs.Any(static arg => arg.Equals("--restarting", StringComparison.OrdinalIgnoreCase));
        if (!isRestarting)
        {
            // Cross-platform guard: a lock file held open for the process lifetime. On Unix,
            // .NET named mutexes are scoped to the login session, so an instance started from
            // another session (or detached with setsid) would not see the first.
            FileStream? singleInstanceLock = null;
            var lockFileUnavailable = false;
            try
            {
                singleInstanceLock = SingleInstance.TryAcquireLockFile(SingleInstance.GetLockFilePath());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Environment error using the lock file (contention already returns null):
                // fall back to the named-mutex verdict instead of refusing to start.
                lockFileUnavailable = true;
                Log.Debug(ex, "Could not use the single-instance lock file; falling back to the named mutex");
            }

            _singleInstanceLock = singleInstanceLock;
            _isFirstInstance = singleInstanceLock is not null;

            if (OperatingSystem.IsWindows())
            {
                // Only the instance that is allowed to run (or the fallback that needs the
                // mutex verdict because the lock file was unavailable) creates the mutex.
                // A process that already lost the lock-file race must NOT create/own it:
                // disposing an owned named mutex makes it abandoned, and the winner (WPF)
                // would then throw on exit calling ReleaseMutex (#68430).
                if (_isFirstInstance || lockFileUnavailable)
                {
                    try
                    {
                        _singleInstanceMutex = new Mutex(true, SingleInstance.MutexName, out var mutexCreatedNew);

                        // Initial ownership is granted only when this call creates the mutex;
                        // when the mutex already exists the constructor does not acquire it.
                        _ownsSingleInstanceMutex = mutexCreatedNew;

                        // The lock file is authoritative when it was acquired: during a simultaneous
                        // double launch the losing process may create the mutex before it exits, and
                        // that must not flip the lock-file winner's verdict (or both would quit).
                        if (lockFileUnavailable) _isFirstInstance = mutexCreatedNew;
                    }
                    catch (AbandonedMutexException)
                    {
                        // The mutex was abandoned by a previous instance (e.g., due to a crash).
                        // We successfully acquired it; the lock-file verdict still decides whether
                        // this is the first instance.
                        _ownsSingleInstanceMutex = true;
                        Log.Debug(
                            "Mutex was abandoned by a previous instance, but successfully acquired by this instance");
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Failed to create or acquire the single-instance mutex");
                    }
                }

                _instanceSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.EventName);
            }
            else if (lockFileUnavailable)
            {
                // Unix has no named mutex; the lock file is the only guard. An environment
                // error using it must not keep the app from starting.
                _isFirstInstance = true;
            }

            if (!_isFirstInstance)
            {
                // Signal the first instance to come to foreground
                try
                {
                    _instanceSignal?.Set();
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Failed to signal first instance");
                }

                if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime nonFirstInstanceLifetime)
                {
                    // Do NOT call Shutdown() synchronously here: the dispatcher main loop has not
                    // started yet, and DoShutdown() -> Dispatcher.UIThread.InvokeShutdown() leaves
                    // the dispatcher permanently shut down, so StartCore() then throws
                    // "Cannot perform requested operation because the Dispatcher shut down" when it
                    // calls Dispatcher.UIThread.MainLoop(...). Post the shutdown instead so it runs
                    // once the main loop is pumping (same clean-exit path as closing the main window).
                    Dispatcher.UIThread.Post(() => nonFirstInstanceLifetime.Shutdown());
                }

                // A losing instance must not leave an owned named mutex abandoned for the
                // running instance (which would then fail to release it on exit, #68430).
                ReleaseSingleInstanceMutex();

                return;
            }
        }

        // Configuration
        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", false, true);

        var configuration = builder.Build();

        // Decrypt the API key once at launch so it is available to every service at runtime.
        AppConstants.InitializeApiKey(configuration["ApiKey"]);

        // Serilog setup
        var appDataLogFolder = AppDataPaths.SimpleLauncherDataFolder;
        Directory.CreateDirectory(appDataLogFolder);

        // Sink that forwards Warning+ events to the bug report API
        var bugReportSink = new BugReportApiSink();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.Debug(outputTemplate: "[{Level}] {Timestamp:HH:mm:ss.fff} - {Message}{NewLine}{Exception}")
            .WriteTo.Async(a => a.File(
                PathHelper.ResolveLogFilePath(configuration),
                LogEventLevel.Warning,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level}] {Message}{NewLine}{Exception}",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7))
            .WriteTo.Sink(new DebugWindowSink())
            .WriteTo.Sink(bugReportSink)
            .CreateLogger();
        Log.Information("SimpleLauncher.Avalonia starting up");
        Log.Debug("Startup phase: logging ready at {ElapsedMs} ms", startupSw.ElapsedMilliseconds);

        // DI container
        var serviceCollection = new ServiceCollection();
        AvaloniaServiceRegistration.ConfigureServices(serviceCollection, configuration, bugReportSink);

        ServiceProvider = serviceCollection.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
        Log.Debug("Startup phase: DI container built at {ElapsedMs} ms", startupSw.ElapsedMilliseconds);

        // One-time migration from the legacy files (favorites.dat, playhistory.dat,
        // settings.xml, system.xml) into the unified SQLite database (settings.dat in
        // AppData). Idempotent: does nothing when settings.dat is already valid. On
        // success legacy files are shelved as .bak; on failure they are left untouched
        // and the managers fall back to reading them.
        try
        {
            AvaloniaLegacyMigrator.EnsureMigrated(
                ServiceProvider.GetRequiredService<IConfiguration>(),
                ServiceProvider.GetRequiredService<ILogger>(),
                ServiceProvider.GetRequiredService<ICredentialProtector>());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Legacy settings migration failed; continuing with legacy files");
        }
        Log.Debug("Startup phase: legacy migration done at {ElapsedMs} ms", startupSw.ElapsedMilliseconds);

        // Apply the saved language (from settings.xml) once at startup, BEFORE any UI is
        // constructed. Resolving SettingsManagerService here also forces the settings ->
        // message-box-library -> localization chain to build once, in a safe order.
        var localizationService = ServiceProvider.GetRequiredService<LocalizationService>();
        var savedLanguage = ServiceProvider.GetRequiredService<SettingsManagerService>().Language;
        var startupLanguage = ResolveStartupLanguage(startupArgs, savedLanguage);
        if (!string.IsNullOrEmpty(startupLanguage) &&
            !string.Equals(startupLanguage, "en", StringComparison.OrdinalIgnoreCase))
        {
            localizationService.LoadLanguage(startupLanguage);
        }


        // Initialize the bug report sink with DI services (queues Warning+ events to the API)
        bugReportSink.Initialize(
            ServiceProvider.GetRequiredService<IHttpClientFactory>(),
            ServiceProvider.GetRequiredService<IConfiguration>(),
            ServiceProvider.GetRequiredService<IDeleteFilesService>(),
            appDataLogFolder);

        // Delete temp folders and unneeded files in the background.
        // Resolve the service up front so the fire-and-forget task never reaches into
        // App.ServiceProvider later (it may be disposed once the application shuts down).
        try
        {
            var cleanupService = ServiceProvider.GetRequiredService<ICleanSimpleLauncherFolderService>();
            _ = Task.Run(() =>
            {
                try
                {
                    cleanupService.CleanupTrash();
                    cleanupService.CleanupTempFiles();
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to cleanup trash in SimpleLauncher folder");
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to resolve the background folder cleanup service");
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.ShutdownMode = ShutdownMode.OnMainWindowClose;
            lifetime.Exit += (_, _) => Dispose();

            // Start listening for second-instance signals
            _ = ListenForSecondInstanceAsync(lifetime);

            // Show main window
            var mainWindow = ServiceProvider.GetRequiredService<MainWindow>();
            Log.Debug("Startup phase: MainWindow resolved at {ElapsedMs} ms", startupSw.ElapsedMilliseconds);
            lifetime.MainWindow = mainWindow;
            mainWindow.Show();
            Log.Debug("Startup phase: MainWindow shown at {ElapsedMs} ms", startupSw.ElapsedMilliseconds);

            // WPF parity: open the debug window when launched with -debug
            if (isDebugMode) DebugWindow.ShowDebugWindow(ServiceProvider);

            // F8 global hotkey → active window screenshot (Windows-only)
#if WINDOWS
            try
            {
                var hotkeyService = ServiceProvider.GetRequiredService<AvaloniaGlobalHotkeyService>();
                var screenshotService = ServiceProvider.GetRequiredService<AvaloniaActiveWindowScreenshotService>();
                hotkeyService.F8Pressed += async () =>
                {
                    try
                    {
                        await screenshotService.CaptureActiveWindowAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Error in the F8 screenshot handler");
                    }
                };
                hotkeyService.Initialize();

                if (!hotkeyService.IsRegistered)
                {
                    var localization = ServiceProvider.GetService<LocalizationService>();
                    var msg = localization?.GetString("F8ShortcutInUse")
                              ??
                              "The F8 shortcut key is already in use by another program. Because of this, the screenshot functionality is turned off.";
                    _ =
                        MessageDialogWindow.ShowAsync(mainWindow, msg, "SimpleLauncher", MessageButtons.Ok,
                            MessageIcon.Warning, localization);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error initializing the F8 global hotkey. The screenshot functionality is turned off");
            }
#endif

            // Tray icon (cross-platform)
            try
            {
                var trayManager = ServiceProvider.GetRequiredService<AvaloniaTrayIconManager>();
                trayManager.Initialize(mainWindow);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error initializing the tray icon. The application will continue without it");
            }

            // Phase 3 lifecycle: status-bar timer, write-access + required-files checks,
            // play-history migration, usage stats, and the silent update check.
            try
            {
                var lifecycle = ServiceProvider.GetRequiredService<AvaloniaApplicationLifecycleService>();
                var startupService = ServiceProvider.GetRequiredService<AvaloniaStartupInitializationService>();

                // Status text auto-clears after the configured timeout (default 3 s)
                startupService.StatusBarTimeout += mainWindow.ResetStatusText;
                // Pagination buttons start disabled until the first library load
                startupService.PaginationReset += () =>
                {
                    mainWindow.SetPrevPageButtonEnabled(false);
                    mainWindow.SetNextPageButtonEnabled(false);
                };

                _ = RunStartupTasksAsync(lifecycle, ServiceProvider);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error initializing the application lifecycle service");
            }

            // WPF parity: the updater restarts the app with -whatsnew after a successful
            // update; show the update-history window (modal over the main window) once the
            // main loop is pumping.
            if (displayHistoryWindow)
                Dispatcher.UIThread.Post(() => _ = ShowUpdateHistoryWindowAsync(mainWindow));
        }

        base.OnFrameworkInitializationCompleted();

        // Apply the saved base theme + accent color (parity with WPF ThemeMenuService).
        try
        {
            var settingsManager = ServiceProvider.GetRequiredService<SettingsManagerService>();
            AvaloniaThemeService.ApplyTheme(settingsManager.BaseTheme, settingsManager.AccentColor);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to apply the saved theme at startup");
        }
    }

    /// <summary>
    ///     Shows a blocking warning window and makes it the main window, so closing it
    ///     exits the application (same outcome as the WPF message box + Shutdown).
    /// </summary>
    private bool ShowTemporaryExtractionWarning()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime lifetime) return false;

        var okButton = new Button
        {
            Content = "OK",
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 18),
            Padding = new Thickness(24, 6),
            IsDefault = true
        };
        okButton.Classes.Add("primary");

        var messageText = new TextBlock
        {
            Text = TemporaryExtractionGuard.WarningMessage,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 14
        };

        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(20)
        };
        panel.Children.Add(messageText);
        Grid.SetRow(okButton, 1);
        panel.Children.Add(okButton);

        var warningWindow = new Window
        {
            Title = TemporaryExtractionGuard.WarningTitle,
            Width = 560,
            Height = 260,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = panel
        };

        okButton.Click += (_, _) => warningWindow.Close();

        lifetime.ShutdownMode = ShutdownMode.OnMainWindowClose;
        lifetime.MainWindow = warningWindow;
        warningWindow.Show();
        return true;
    }

    /// <summary>
    ///     Extracts a language code from the "--language"/"-language"/"--language=" launch argument.
    /// </summary>
    internal static string? TryGetLanguageArg(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--language=", StringComparison.OrdinalIgnoreCase)) return arg["--language=".Length..];

            if (arg.Equals("--language", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-language", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length) return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>
    ///     Resolves the startup language: an explicit --language launch argument wins when
    ///     it names a supported language, otherwise the configured language is used.
    /// </summary>
    internal static string ResolveStartupLanguage(string[] args, string configuredLanguage)
    {
        var argLanguage = TryGetLanguageArg(args);
        if (string.IsNullOrWhiteSpace(argLanguage)) return configuredLanguage;

        var canonical = LocalizationService.AvailableLanguages.Keys
            .FirstOrDefault(code => string.Equals(code, argLanguage, StringComparison.OrdinalIgnoreCase));
        if (canonical is not null) return canonical;

        // Expected user input (e.g. --language zz): fall back to English.
        Log.Information("Unsupported language launch argument '{Language}'. Falling back to English", argLanguage);
        return "en";
    }

    /// <summary>
    ///     Listens for a signal from a second instance and brings the main window to foreground.
    /// </summary>
    private async Task ListenForSecondInstanceAsync(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        while (_instanceSignal is not null)
        {
            try
            {
                await Task.Run(() => _instanceSignal.WaitOne());
            }
            catch (ObjectDisposedException)
            {
                Log.Debug("Instance signal disposed; stopping second-instance listener");
                break;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (lifetime.MainWindow is { } window)
                {
                    // A tray-hidden window was hidden with Hide() and removed from the taskbar;
                    // restore both before activating it.
                    window.ShowInTaskbar = true;
                    if (!window.IsVisible) window.Show();
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;

                    window.Activate();
                    window.Topmost = true;
                    window.Topmost = false;
                    window.Focus();
                }
            });
        }
    }

    /// <summary>
    ///     Shows the update-history window when the app is restarted with the -whatsnew
    ///     argument (WPF parity: the Avalonia updater passes -whatsnew on restart).
    /// </summary>
    private static async Task ShowUpdateHistoryWindowAsync(Window owner)
    {
        try
        {
            var updateHistoryWindow = ServiceProvider.GetRequiredService<UpdateHistoryWindow>();
            // Same startup race as the first-run wizard: the main window may already be
            // minimized to the tray (hidden), where ShowDialog would throw (bug 70742).
            await DialogWindowHelper.ShowDialogAsync(owner, updateHistoryWindow);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error showing UpdateHistoryWindow with -whatsnew argument");
        }
    }

    /// <summary>
    ///     Runs the startup sequence in the background: play-history migration, startup
    ///     initialization checks, usage stats, and the silent update check. All failures
    ///     are logged — none of them should block the main window from showing.
    /// </summary>
    private static async Task RunStartupTasksAsync(AvaloniaApplicationLifecycleService lifecycle,
        IServiceProvider services)
    {
        try
        {
            // Migrate legacy play-history entries (filename → full path) before the
            // first library scan so "Recently Played" resolves old entries correctly.
            var systems = services.GetRequiredService<SystemManagerService>().LoadSystems();
            await lifecycle.MigratePlayHistoryAsync(systems);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to migrate play history on startup");
        }

        try
        {
            await lifecycle.RunStartupInitializationAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to run the startup initialization tasks");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await lifecycle.ReportUsageAsync();
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Usage stats reporting failed on startup");
            }
        });

        // Call ApplicationStats API on startup (WPF parity)
        _ = Task.Run(async () =>
        {
            try
            {
                var configuration = services.GetRequiredService<IConfiguration>();
                var logger = services.GetRequiredService<ILogger>();
                var httpClientFactory = services.GetRequiredService<IHttpClientFactory>();
                await ApplicationStats.CallApplicationStatsAsync(configuration, logger, httpClientFactory);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "ApplicationStats API call failed on startup");
            }
        });

        // Await on the UI thread (WPF parity): the check's continuations must stay on the
        // dispatcher, because when an update exists the service shows the confirmation
        // dialog, the update log window, and finally shuts the application down. Running
        // this inside Task.Run created those windows on a pool thread, and Avalonia
        // silently failed. The network calls are fully asynchronous, so this does not
        // block startup.
        try
        {
            await lifecycle.SilentCheckForUpdatesAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            // Expected network conditions (offline, rate limit, timeout) are never bugs.
            Log.Information(ex, "Silent update check failed on startup");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Silent update check failed on startup");
        }
    }

    #region Global Exception Handlers

    private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        Log.Fatal(ex, "Unhandled domain exception");
        if (ex != null)
            LogExceptionToFile(ex);
    }

    private static void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled dispatcher exception");
        LogExceptionToFile(e.Exception);

        var lifetime = Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

        // If the main window is no longer visible (startup template crash, window already
        // closed, etc.), shutting down avoids a headless process running in the background.
        if (lifetime?.MainWindow is not { IsVisible: true })
        {
            Log.Fatal(e.Exception, "Main window is not visible; shutting down to avoid a background process");
            lifetime?.Shutdown();
            return;
        }

        e.Handled = true; // Prevent crash; app continues
    }

    private static void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // Avalonia's compositor can fault internally while a popup is created during
        // startup/shutdown on some GPU stacks (bug #70967: Windows ARM64, NullReferenceException
        // in Compositor.RequestCommitAsync). The application can neither await nor recover that
        // rendering task, so reporting it as an application error only produced unresolvable
        // bug reports. It stays in the log/crash file, just not at a reportable level.
        if (IsFrameworkInternalException(e.Exception))
            Log.Information(e.Exception, "Unobserved task exception in a framework-internal task");
        else
            Log.Error(e.Exception, "Unobserved task exception");

        LogExceptionToFile(e.Exception);
        e.SetObserved();
    }

    /// <summary>
    ///     Determines whether an exception was thrown entirely inside the Avalonia framework and
    ///     therefore cannot be handled by the application.
    /// </summary>
    /// <param name="exception">The exception to inspect (usually an <see cref="AggregateException" />).</param>
    /// <returns><c>true</c> when the exception originates from the Avalonia framework.</returns>
    internal static bool IsFrameworkInternalException(Exception exception)
    {
        var current = exception;
        while (current.InnerException is not null) current = current.InnerException;

        if (current.Source is not { } source || !source.StartsWith("Avalonia", StringComparison.Ordinal))
            return false;

        // A stack trace that crosses into SimpleLauncher code is ours to diagnose.
        return current.StackTrace is not { } stack ||
               !stack.Contains("SimpleLauncher", StringComparison.Ordinal);
    }

    private static void LogExceptionToFile(Exception ex)
    {
        try
        {
            var crashPath = Path.Combine(
                AppDataPaths.SimpleLauncherDataFolder, "crash_new.log");
            File.AppendAllText(crashPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception logEx)
        {
            Log.Error(logEx, "Failed to write crash log");
        }
    }

    #endregion
}
