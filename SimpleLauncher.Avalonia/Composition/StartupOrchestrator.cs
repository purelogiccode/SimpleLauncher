using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.SettingsDatabase;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.Services.Theme;
using SimpleLauncher.Avalonia.Services.TrayIcon;
using SimpleLauncher.Avalonia.Services.UsageStats;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Views;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UnifiedSettings;
using BugReportApiSink = SimpleLauncher.Core.Services.DebugAndBugReport.BugReportApiSink;

namespace SimpleLauncher.Avalonia.Composition;

/// <summary>
///     Runs the post-composition-root startup sequence and wires the main window's runtime services.
/// </summary>
internal sealed class StartupOrchestrator
{
    private readonly bool _displayHistoryWindow;
    private readonly bool _isDebugMode;
    private readonly IClassicDesktopStyleApplicationLifetime? _lifetime;
    private readonly ILogger _logger;
    private readonly IServiceProvider _services;
    private readonly string[] _startupArgs;
    private readonly Stopwatch _startupSw;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StartupOrchestrator" /> class.
    /// </summary>
    /// <param name="services">The built service provider.</param>
    /// <param name="lifetime">The Avalonia desktop lifetime, when running the desktop app.</param>
    /// <param name="startupArgs">The command-line arguments.</param>
    /// <param name="isDebugMode">Whether to open the debug window at startup.</param>
    /// <param name="displayHistoryWindow">Whether to show the update-history window after startup.</param>
    /// <param name="startupSw">The startup stopwatch for phase logging.</param>
    internal StartupOrchestrator(IServiceProvider services,
        IClassicDesktopStyleApplicationLifetime? lifetime, string[] startupArgs, bool isDebugMode,
        bool displayHistoryWindow, Stopwatch startupSw)
    {
        _services = services;
        _logger = services.GetRequiredService<ILogger>();
        _lifetime = lifetime;
        _startupArgs = startupArgs;
        _isDebugMode = isDebugMode;
        _displayHistoryWindow = displayHistoryWindow;
        _startupSw = startupSw;
    }

    /// <summary>
    ///     Runs startup steps that do not require the UI: legacy migration, language selection,
    ///     bug-report sink initialization, and background folder cleanup.
    /// </summary>
    /// <param name="bugReportSink">The bug-report sink created during logging setup.</param>
    /// <param name="appDataLogFolder">The application log folder.</param>
    internal void RunPreUiStartup(BugReportApiSink bugReportSink, string appDataLogFolder)
    {
        // One-time migration from the legacy files (favorites.dat, playhistory.dat,
        // settings.xml, system.xml) into the unified SQLite database (settings.dat in
        // AppData). Idempotent: does nothing when settings.dat is already valid. On
        // success legacy files are shelved as .bak; on failure they are left untouched
        // and the managers fall back to reading them.
        try
        {
            AvaloniaLegacyMigrator.EnsureMigrated(
                _services.GetRequiredService<IConfiguration>(),
                _services.GetRequiredService<ILogger>(),
                _services.GetRequiredService<ICredentialProtector>(),
                _services.GetRequiredService<IAppDataStore>());
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Legacy settings migration failed; continuing with legacy files");
        }

        _logger.Debug("Startup phase: legacy migration done at {ElapsedMs} ms", _startupSw.ElapsedMilliseconds);

        // Apply the saved language once at startup, BEFORE any UI is constructed. Resolving
        // SettingsManagerService here also forces the settings -> message-box-library ->
        // localization chain to build once, in a safe order.
        var localizationService = _services.GetRequiredService<LocalizationService>();
        var savedLanguage = _services.GetRequiredService<SettingsManagerService>().Language;
        var startupLanguage = StartupArguments.ResolveStartupLanguage(_startupArgs, savedLanguage);
        if (!string.IsNullOrEmpty(startupLanguage) &&
            !string.Equals(startupLanguage, "en", StringComparison.OrdinalIgnoreCase))
        {
            localizationService.LoadLanguage(startupLanguage);
        }

        // Initialize the bug report sink with DI services (queues Warning+ events to the API)
        bugReportSink.Initialize(
            _services.GetRequiredService<IHttpClientFactory>(),
            _services.GetRequiredService<IConfiguration>(),
            _services.GetRequiredService<IDeleteFilesService>(),
            appDataLogFolder);

        // Delete temp folders and unneeded files in the background. Resolve the service
        // up front so the fire-and-forget task never resolves from a disposed container.
        try
        {
            var cleanupService = _services.GetRequiredService<ICleanSimpleLauncherFolderService>();
            _services.GetRequiredService<BackgroundTaskTracker>().Run("SimpleLauncher folder cleanup", _ =>
            {
                try
                {
                    cleanupService.CleanupTrash();
                    cleanupService.CleanupTempFiles();
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed to cleanup trash in SimpleLauncher folder");
                }

                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to resolve the background folder cleanup service");
        }
    }

    /// <summary>
    ///     Shows the main window and initializes optional desktop features (debug window, Windows
    ///     hotkey, tray icon, startup lifecycle, and -whatsnew window).
    /// </summary>
    internal void RunUiStartup()
    {
        if (_lifetime is null) return;

        // Start listening for second-instance signals is owned by App; by this point the
        // lifetime is ready and the main window can be resolved and shown.
        var mainWindow = _services.GetRequiredService<MainWindow>();
        _logger.Debug("Startup phase: MainWindow resolved at {ElapsedMs} ms", _startupSw.ElapsedMilliseconds);
        _lifetime.MainWindow = mainWindow;
        mainWindow.Show();
        _logger.Debug("Startup phase: MainWindow shown at {ElapsedMs} ms", _startupSw.ElapsedMilliseconds);

        // WPF parity: open the debug window when launched with -debug
        if (_isDebugMode) DebugWindow.ShowDebugWindow(_services);

        // F8 global hotkey → active window screenshot (Windows-only)
        try
        {
            var hotkeyService = _services.GetRequiredService<IGlobalHotkeyService>();
            var screenshotService = _services.GetRequiredService<IActiveWindowScreenshotService>();
            hotkeyService.F8Pressed += async () =>
            {
                try
                {
                    await screenshotService.CaptureActiveWindowAsync();
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Error in the F8 screenshot handler");
                }
            };
            hotkeyService.Initialize();

            if (hotkeyService.IsSupported && !hotkeyService.IsRegistered)
            {
                var localization = _services.GetService<LocalizationService>();
                var msg = localization?.GetString("F8ShortcutInUse")
                          ??
                          "The F8 shortcut key is already in use by another program. Because of this, the screenshot functionality is turned off.";
                _ = MessageDialogWindow.ShowAsync(mainWindow, msg, "SimpleLauncher", MessageButtons.Ok,
                    MessageIcon.Warning, localization);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error initializing the F8 global hotkey. The screenshot functionality is turned off");
        }

        // Tray icon (cross-platform)
        try
        {
            var trayManager = _services.GetRequiredService<AvaloniaTrayIconManager>();
            trayManager.Initialize(mainWindow);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error initializing the tray icon. The application will continue without it");
        }

        // Phase 3 lifecycle: status-bar timer, write-access + required-files checks,
        // play-history migration, usage stats, and the silent update check.
        try
        {
            var lifecycle = _services.GetRequiredService<AvaloniaApplicationLifecycleService>();
            var startupService = _services.GetRequiredService<AvaloniaStartupInitializationService>();

            // Status text auto-clears after the configured timeout (default 3 s)
            startupService.StatusBarTimeout += mainWindow.ResetStatusText;
            // Pagination buttons start disabled until the first library load
            startupService.PaginationReset += () =>
            {
                mainWindow.SetPrevPageButtonEnabled(false);
                mainWindow.SetNextPageButtonEnabled(false);
            };

            // The startup sequence touches UI-affine state (status-bar timer, pagination
            // buttons) and the silent update check creates dialogs/windows that must stay on
            // the Avalonia dispatcher. Start it directly on the UI thread (like the original
            // startup flow); the background subtasks it spawns are tracked by
            // BackgroundTaskTracker, and shutdown does not block the UI thread waiting on
            // this UI-affine sequence.
            _ = RunStartupTasksAsync(lifecycle);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error initializing the application lifecycle service");
        }

        // WPF parity: the updater restarts the app with -whatsnew after a successful
        // update; show the update-history window (modal over the main window) once the
        // main loop is pumping.
        if (_displayHistoryWindow)
            Dispatcher.UIThread.Post(() => _ = ShowUpdateHistoryWindowAsync(mainWindow));
    }

    /// <summary>
    ///     Applies the saved base theme and accent color after the framework initialization completes.
    /// </summary>
    internal void ApplyTheme()
    {
        try
        {
            var settingsManager = _services.GetRequiredService<SettingsManagerService>();
            AvaloniaThemeService.ApplyTheme(settingsManager.BaseTheme, settingsManager.AccentColor);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to apply the saved theme at startup");
        }
    }

    /// <summary>
    ///     Shows the update-history window when the app is restarted with the -whatsnew argument.
    /// </summary>
    private async Task ShowUpdateHistoryWindowAsync(Window owner)
    {
        try
        {
            var updateHistoryWindow = _services.GetRequiredService<UpdateHistoryWindow>();
            // Same startup race as the first-run wizard: the main window may already be
            // minimized to the tray (hidden), where ShowDialog would throw (bug 70742).
            await DialogWindowHelper.ShowDialogAsync(owner, updateHistoryWindow, _logger);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error showing UpdateHistoryWindow with -whatsnew argument");
        }
    }

    /// <summary>
    ///     Runs the startup sequence in the background: play-history migration, startup
    ///     initialization checks, usage stats, and the silent update check. All failures
    ///     are logged - none of them should block the main window from showing.
    /// </summary>
    private async Task RunStartupTasksAsync(AvaloniaApplicationLifecycleService lifecycle)
    {
        var backgroundTasks = _services.GetRequiredService<BackgroundTaskTracker>();
        var shutdownToken = backgroundTasks.ShutdownToken;
        if (shutdownToken.IsCancellationRequested) return;

        try
        {
            // Migrate legacy play-history entries (filename → full path) before the
            // first library scan so "Recently Played" resolves old entries correctly.
            var systems = _services.GetRequiredService<SystemManagerService>().LoadSystems();
            await lifecycle.MigratePlayHistoryAsync(systems);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to migrate play history on startup");
        }

        if (shutdownToken.IsCancellationRequested) return;

        try
        {
            await lifecycle.RunStartupInitializationAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to run the startup initialization tasks");
        }

        if (shutdownToken.IsCancellationRequested) return;

        backgroundTasks.Run("Usage stats reporting", async token =>
        {
            if (token.IsCancellationRequested) return;
            try
            {
                await lifecycle.ReportUsageAsync();
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Usage stats reporting failed on startup");
            }
        });

        // Call ApplicationStats API on startup (WPF parity)
        backgroundTasks.Run("ApplicationStats startup call", async token =>
        {
            if (token.IsCancellationRequested) return;
            try
            {
                var configuration = _services.GetRequiredService<IConfiguration>();
                var logger = _services.GetRequiredService<ILogger>();
                var httpClientFactory = _services.GetRequiredService<IHttpClientFactory>();
                await ApplicationStats.CallApplicationStatsAsync(configuration, logger, httpClientFactory);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "ApplicationStats API call failed on startup");
            }
        });

        if (shutdownToken.IsCancellationRequested) return;

        // Await on the UI thread (WPF parity): the check's continuations must stay on the
        // dispatcher, because when an update exists the service shows the confirmation
        // dialog, the update log window, and finally shuts the application down. Running
        // this inside Task.Run created those windows on a pool thread, and Avalonia
        // silently failed. The network calls are fully asynchronous, so this does not
        // block startup.
        try
        {
            await lifecycle.SilentCheckForUpdatesAsync(shutdownToken);
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
            // Application shutdown canceled the UI-affine startup sequence.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            // Expected network conditions (offline, rate limit, timeout) are never bugs.
            _logger.Information(ex, "Silent update check failed on startup");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Silent update check failed on startup");
        }
    }
}
