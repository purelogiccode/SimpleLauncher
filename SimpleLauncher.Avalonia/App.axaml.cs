using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Composition;
using SimpleLauncher.Core;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Diagnostics;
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
    ///     Cleans up the single-instance mutex and event handle, and disposes application services.
    /// </summary>
    public void Dispose()
    {
        // Unsubscribe global exception handlers
        AppDomain.CurrentDomain.UnhandledException -= CurrentDomain_UnhandledException;
        Dispatcher.UIThread.UnhandledException -= App_DispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= TaskScheduler_UnobservedTaskException;

        new ShutdownCoordinator(ServiceProvider).Shutdown();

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
        var (bugReportSink, appDataLogFolder) = AppLogging.Configure(configuration);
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

        var startup = new StartupOrchestrator(ServiceProvider, desktopLifetime, startupArgs, isDebugMode,
            displayHistoryWindow, startupSw);
        startup.RunPreUiStartup(bugReportSink, appDataLogFolder);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            lifetime.ShutdownMode = ShutdownMode.OnMainWindowClose;
            lifetime.Exit += (_, _) => Dispose();

            // Start listening for second-instance signals
            _ = ListenForSecondInstanceAsync(lifetime);

            startup.RunUiStartup();
        }

        base.OnFrameworkInitializationCompleted();
        startup.ApplyTheme();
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
    internal static string? TryGetLanguageArg(string[] args) => StartupArguments.TryGetLanguageArg(args);

    /// <summary>
    ///     Resolves the startup language: an explicit --language launch argument wins when
    ///     it names a supported language, otherwise the configured language is used.
    /// </summary>
    internal static string ResolveStartupLanguage(string[] args, string configuredLanguage) =>
        StartupArguments.ResolveStartupLanguage(args, configuredLanguage);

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
