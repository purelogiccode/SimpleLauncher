using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Converters;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.ContextMenus;
using SimpleLauncher.Avalonia.Services.GamePad;
using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Avalonia.Services.LoadingOverlay;
using SimpleLauncher.Avalonia.Services.QuitOrReinstall;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.Services.SystemSelection;
using SimpleLauncher.Avalonia.Services.SystemSelectionOrchestrator;
using SimpleLauncher.Avalonia.Services.Theme;
using SimpleLauncher.Avalonia.Services.UIReset;
using SimpleLauncher.Avalonia.Services.WindowBounds;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Main application window — OpenEmu-inspired shell with sidebar, toolbar, and game content area.
///     Avalonia port of the WPF-UI MainWindow.
/// </summary>
internal partial class MainWindow : Window, IPaginationHost
{
    private readonly AvaloniaContextMenuService _contextMenuService;
    private readonly GameContextMenuCoordinator _gameContextMenuCoordinator;
    private readonly AvaloniaGameFileWatcherService _fileWatcher;
    private readonly EventHandler<EventArgs<string>> _gameFilesChangedHandler;
    private readonly GamePadController _gamePadController;
    private readonly GamepadNavigationService _gamepadNavigationService;
    private readonly GameScannerService _gameScannerService;
    private readonly AvaloniaLoadingOverlayService _loadingOverlay;
    private readonly ILogger _logger;
    private readonly LocalizationService _localization;
    private readonly IPaginationService _pagination;
    private readonly PlaySoundEffects _playSound;
    private readonly EventHandler<PointerWheelEventArgs> _pointerWheelChangedHandler;
    private readonly AvaloniaQuitSimpleLauncher _quitSimpleLauncher;
    private readonly IServiceProvider _serviceProvider;
    private readonly SettingsManagerService _settings;
    private readonly AvaloniaStartupInitializationService _startupInitializationService;
    private readonly SystemManagerService _systemManagerService;
    private readonly SystemSelectionGridBuilder _systemSelectionGridBuilder;
    private readonly AvaloniaSystemSelectionOrchestratorService _systemSelectionOrchestrator;
    private readonly ThemeMenuCoordinator _themeMenuCoordinator;

    // Event handler references for cleanup
    private readonly Action<string, string> _toastRequestedHandler;
    private readonly Action _showGamesFilterChangedHandler;
    private readonly System.ComponentModel.PropertyChangedEventHandler _viewModelPropertyChangedHandler;
    private readonly UiResetService _uiResetService;
    private readonly WindowBoundsStore _windowBoundsStore;
    private readonly MainViewModel _viewModel;
    private bool _openedInitialized;
    private bool _systemCountsStarted;
    private bool _wasControllerRunningBeforeDeactivation;
    private RetroAchievementsWindow? _retroAchievementsWindow;

    public MainWindow(
        MainViewModel viewModel,
        SystemArtRatioService ratioService,
        SystemManagerService systemManagerService,
        SettingsManagerService settings,
        LocalizationService localization,
        PlaySoundEffects playSound,
        GameScannerService gameScannerService,
        FavoritesSectionViewModel favoritesSection,
        PlayHistorySectionViewModel playHistorySection,
        GlobalSearchSectionViewModel globalSearchSection,
        IPaginationService pagination,
        AvaloniaGameFileWatcherService fileWatcher,
        GamePadController gamePadController,
        GamepadNavigationService gamepadNavigationService,
        UiResetService uiResetService,
        AvaloniaSystemSelectionOrchestratorService systemSelectionOrchestrator,
        SystemSelectionGridBuilder systemSelectionGridBuilder,
        AvaloniaContextMenuService contextMenuService,
        AvaloniaLoadingOverlayService loadingOverlay,
        AvaloniaQuitSimpleLauncher quitSimpleLauncher,
        AvaloniaStartupInitializationService startupInitializationService,
        WindowBoundsStore windowBoundsStore,
        ILogger logger,
        IServiceProvider serviceProvider)
    {
        var ctorSw = Stopwatch.StartNew();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serviceProvider = serviceProvider;
        _viewModel = viewModel;
        _systemManagerService = systemManagerService;
        _settings = settings;
        _localization = localization;
        _playSound = playSound;
        _gameScannerService = gameScannerService;
        _pagination = pagination;
        _fileWatcher = fileWatcher;
        _gamePadController = gamePadController;
        _gamepadNavigationService = gamepadNavigationService;
        _uiResetService = uiResetService;
        _systemSelectionOrchestrator = systemSelectionOrchestrator;
        _systemSelectionGridBuilder = systemSelectionGridBuilder;
        _contextMenuService = contextMenuService;
        _gameContextMenuCoordinator = new GameContextMenuCoordinator(contextMenuService, serviceProvider,
            systemManagerService, viewModel, localization, _logger);
        _loadingOverlay = loadingOverlay;
        _quitSimpleLauncher = quitSimpleLauncher;
        _startupInitializationService = startupInitializationService;
        _windowBoundsStore = windowBoundsStore;
        FavoritesSection = favoritesSection;
        PlayHistorySection = playHistorySection;
        GlobalSearchSection = globalSearchSection;
        DataContext = _viewModel;

        // Surface ViewModel toast requests (e.g. RetroAchievements hash scan status)
        _toastRequestedHandler = (title, message) => ShowToast(title, message);
        _viewModel.ToastRequested += _toastRequestedHandler;

        // Favorites/random navigation force Show Games to ShowAll; keep the menu check mark
        // in sync (WPF ApplyShowGamesSetting parity).
        _showGamesFilterChangedHandler = () => UpdateShowGamesCheckMarks(_settings.ShowGames);
        _viewModel.ShowGamesFilterChanged += _showGamesFilterChangedHandler;

        // WPF parity: every status message auto-clears after the configured timeout.
        _viewModelPropertyChangedHandler = (_, e) =>
        {
            if (!string.Equals(e.PropertyName, nameof(MainViewModel.StatusText), StringComparison.Ordinal))
                return;

            // StatusText can be set from batch-launch background threads; DispatcherTimer
            // must be created/restarted on the UI thread.
            if (Dispatcher.UIThread.CheckAccess())
                _startupInitializationService.RestartStatusBarTimer();
            else
                Dispatcher.UIThread.Post(() => _startupInitializationService.RestartStatusBarTimer());
        };
        _viewModel.PropertyChanged += _viewModelPropertyChangedHandler;

        // Initialize converter with ratio service
        ConsoleToCardHeightConverter.SetRatioService(ratioService);
        BooleanToFavoriteStatusConverter.SetLocalizationService(localization);

        InitializeComponent();
        _themeMenuCoordinator = new ThemeMenuCoordinator(_settings, BaseThemeMenu, AccentColorMenu, _logger);
        _logger.Debug("Ctor phase: InitializeComponent done at {ElapsedMs} ms", ctorSw.ElapsedMilliseconds);

        // Storefront scanning reads the Windows registry and store databases; it is a
        // The scan now has Linux/macOS implementations as well.
        ScanForMicrosoftWindowsGamesMenuItem.IsVisible = true;

        // Emulator config injection targets the Windows config locations of each emulator;
        // a Linux-native implementation is a future feature.
        InjectEmulatorConfigMenuItem.IsVisible = OperatingSystem.IsWindows();

        // Wire the extracted services to this host (WPF parity)
        _uiResetService.Initialize(this);
        _systemSelectionOrchestrator.Initialize(this);
        _loadingOverlay.Initialize(this);

        // In-app gamepad navigation (non-Windows; the controller stays silent on Windows,
        // where the WPF-compatible OS-level mouse simulation runs instead).
        _gamepadNavigationService.Attach(this, OpenGamepadContextMenuForSelection);

        // Localize the emergency return button (WPF DynamicResource ReturnButton parity)
        EmergencyReturnButton.Content = _localization.GetString("ReturnButton");
        ToolTip.SetTip(EmergencyReturnButton,
            _localization.GetString("ClickHereIfTheLoadingScreenIsStuckToReturnToTheMainMenu"));

        // Bind the page-section ViewModels (WPF FavoritesPage / PlayHistoryPage / GlobalSearchPage equivalents)
        FavoritesSectionRoot.DataContext = FavoritesSection;
        PlayHistorySectionRoot.DataContext = PlayHistorySection;
        GlobalSearchSectionRoot.DataContext = GlobalSearchSection;

        // Avalonia's DataGrid marks Enter as handled (cell/row editing navigation), so the
        // XAML KeyDown wiring never saw it and Enter did not launch from these grids.
        // Subscribe with handledEventsToo so Delete (remove) and Enter (launch) both work.
        FavoritesDataGrid.AddHandler(KeyDownEvent,
            (sender, e) => _ = HandleFavoritesKeyDownAsync(e), RoutingStrategies.Bubble, true);
        PlayHistoryDataGrid.AddHandler(KeyDownEvent,
            (sender, e) => _ = HandlePlayHistoryKeyDownAsync(e), RoutingStrategies.Bubble, true);

        // Populate the top System ComboBox before the window shows. The sidebar and its
        // icons are filled by ShowSystemSelectionScreenAsync after the window opens:
        // resolving every system icon here delayed the first frame and was not visible
        // on the startup screen.
        _systemSelectionOrchestrator.LoadOrReloadSystemManager();
        _logger.Debug("Ctor phase: systems loaded at {ElapsedMs} ms", ctorSw.ElapsedMilliseconds);

        // NOTE: no initial System ComboBox selection here — selecting a system would
        // fire SystemComboBox_SelectionChanged synchronously and trigger a full library
        // scan on the UI thread during construction. Window_Opened → InitializeAsync
        // does the single initial scan asynchronously instead.

        // Restore window position/size before the window is shown
        RestoreWindowBounds();
        _logger.Debug("Ctor phase: window bounds restored at {ElapsedMs} ms", ctorSw.ElapsedMilliseconds);

        // Pause/resume gamepad controller on window focus changes to prevent
        // mouse input leaking to other windows (mirrors the WPF app behavior).
        Activated += (_, _) =>
        {
            if (_wasControllerRunningBeforeDeactivation)
            {
                _ = _gamePadController.StartAsync();
                _logger.Debug("Gamepad controller restarted on window activation");
            }

            _wasControllerRunningBeforeDeactivation = false;
        };
        Deactivated += (_, _) =>
        {
            if (_gamePadController.IsRunning)
            {
                _wasControllerRunningBeforeDeactivation = true;
                _ = _gamePadController.StopAsync();
                _logger.Debug("Gamepad controller temporarily stopped on window deactivation");
            }
            else
            {
                _wasControllerRunningBeforeDeactivation = false;
            }
        };

        // Minimize-to-tray: hide the window and remove from taskbar when minimized
        // (WPF MainWindow_StateChanged parity). The tray icon's Clicked handler
        // already calls OnOpen() which restores ShowInTaskbar + WindowState + Show.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && e.NewValue is WindowState.Minimized)
            {
                Hide();
                ShowInTaskbar = false;
            }
        };

        // Start the hash-scan drain at close initiation (not after): App.Dispose's
        // bounded backstop wait then usually returns immediately instead of blocking
        // shutdown on the exit thread (AV-11). Fire-and-forget is safe — the method
        // observes all exceptions internally.
        Closing += (_, _) =>
        {
            try
            {
                var scanner = _serviceProvider?.GetService<IRetroAchievementsHashScanner>();
                if (scanner is not null) _ = scanner.CancelScanAndWaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Error starting hash scan drain on close");
            }
        };

        // Failsafe shutdown watchdog: if normal shutdown has not terminated the process
        // within the grace period, force-exit so the app can never linger in the background.
        Closed += (_, _) =>
        {
            _logger.Information("Main window closed; cleaning up resources");

            // WPF CloseWindowEvents parity: full cleanup on window close — unsubscribe
            // handlers, stop the gamepad, stop the ROM watcher, and kill any lingering
            // CHD mounter processes so no background processes outlive the window.
            try
            {
                _viewModel.ToastRequested -= _toastRequestedHandler;
                _viewModel.ShowGamesFilterChanged -= _showGamesFilterChangedHandler;
                _viewModel.PropertyChanged -= _viewModelPropertyChangedHandler;
                _fileWatcher.GameFilesChanged -= _gameFilesChangedHandler;
                RemoveHandler(PointerWheelChangedEvent, _pointerWheelChangedHandler);

                _gamepadNavigationService.Detach(this);
                if (_gamePadController.IsRunning) _ = _gamePadController.StopAsync();

                _fileWatcher.StopWatching();

                if (_serviceProvider?.GetService<IMountChdFiles>() is { } mountChdFiles)
                    mountChdFiles.KillAllChdMounterProcesses(_logger);
                if (_serviceProvider?.GetService<IMountZipFiles>() is { } mountZipFiles)
                    mountZipFiles.KillAllSimpleZipDriveProcesses(_logger);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Error during main window cleanup");
            }

            _shutdownWatchdogCts?.Cancel();
            _shutdownWatchdogCts?.Dispose();
            _shutdownWatchdogCts = new CancellationTokenSource();
            var token = _shutdownWatchdogCts.Token;

            // 30s grace: must cover App.Dispose's bounded drains (10s hash-scan drain
            // plus saves). A 5s watchdog truncates healthy shutdowns mid-drain and
            // orphans CLI hash processes (AV-12).
            _ = Task.Delay(TimeSpan.FromSeconds(30), token).ContinueWith(_ =>
            {
                try
                {
                    _logger.Warning("Shutdown watchdog fired after window close; forcing process exit");
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    // Last resort — nothing else we can do
                    _logger.Debug(ex, "Shutdown watchdog failed to force exit");
                }
            }, token);
        };

        // Set initial check marks from the saved settings (settings.xml)
        UpdateMenuCheckMarks();

        // Slider twin of the Button Size menu (WPF CardSizeSlider parity): sync the handle
        // to the applied size, then wire ValueChanged. The handler is attached after the
        // initial sync so startup programmatic changes can never persist a bogus size.
        CardSizeSlider.Value = _viewModel.CardWidth;
        CardSizeSlider.ValueChanged += CardSizeSlider_ValueChanged;

        // Wire the pagination service to the status-bar controls and apply the saved
        // Games Per Page preference (mirrors the WPF app, which paginates the game
        // list once the total exceeds the configured page size).
        _pagination.Initialize(this);
        _viewModel.ConfigurePagination(_settings.GamesPerPage);

        // Populate the letter/number quick-filter bar (WPF FilterMenu parity) and
        // sync the MAME sort-order button tooltip from the current setting.
        PopulateLetterFilterBar();
        UpdateMameSortOrderButtonToolTip();

        // Ctrl+wheel zooms the card size over the game grid (WPF MainWindow_MouseWheelAsync parity).
        _pointerWheelChangedHandler = OnPointerWheelChangedForZoom;
        AddHandler(PointerWheelChangedEvent, _pointerWheelChangedHandler, handledEventsToo: true);

        // Grid/List right-click parity: ListBox (grid view) had only per-card Button handlers
        // like the early System grid; right-clicks that land on the ListBoxItem chrome
        // (or when the Button's PointerPressed is swallowed) would never open the menu.
        // Wire all right-click handlers with handledEventsToo — Avalonia DataGrid/ListBox
        // may mark PointerReleased handled before it bubbles, which would swallow the
        // axaml PointerReleased without handledEventsToo (previous Delete System fix).
        // GridView fallback uses PointerPressed so it can coalesce with the per-card
        // Button's PointerPressed via e.Handled (Pressed+Released would double-open).
        GameGridView.AddHandler(PointerPressedEvent, GameGridView_RightClick, handledEventsToo: true);
        GameDataGrid.AddHandler(PointerReleasedEvent, GameDataGrid_RightClick, handledEventsToo: true);
        FavoritesDataGrid.AddHandler(PointerReleasedEvent, FavoritesDataGrid_RightClick, handledEventsToo: true);
        PlayHistoryDataGrid.AddHandler(PointerReleasedEvent, PlayHistoryDataGrid_RightClick, handledEventsToo: true);
        GlobalSearchResultsDataGrid.AddHandler(PointerReleasedEvent, GlobalSearchResults_RightClick,
            handledEventsToo: true);

        // Live library refresh: when a watched ROM folder changes on disk, reload the
        // current view on the UI thread (same debounced behavior as the WPF app).
        _gameFilesChangedHandler = (sender, e) =>
        {
            try
            {
                Dispatcher.UIThread.Post(() =>
                {
                    // WPF parity: only refresh when the affected system is the currently
                    // selected system (or when viewing all systems / favorites / etc.).
                    var selectedSystem = _viewModel.SelectedSystem;
                    if (!string.IsNullOrEmpty(selectedSystem)
                        && !string.Equals(selectedSystem, e.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        // File change is for a different system — ignore it.
                        return;
                    }

                    // The affected system's cached file list is stale — drop it so the
                    // refresh below re-scans that system's folders from disk.
                    _viewModel.InvalidateGameFileCacheForSystem(e.Value);

                    // The watcher also covers image folders: a cover replaced under the
                    // same file name must not keep rendering the decoded old bitmap.
                    _viewModel.InvalidateCoverCache();

                    _ = RefreshCurrentViewSafelyAsync();
                    RefreshSidebarCounts();
                    ShowToast(_localization.GetString("GameLibrary", "Game Library"),
                        _localization.GetString("Toast.Refreshed", "Game list reloaded."));
                    _playSound.PlayNotificationSound();
                });
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Failed to refresh the game list after a file change for system '{System}'", e.Value);
            }
        };
        _fileWatcher.GameFilesChanged += _gameFilesChangedHandler;

        _logger.Information("Main window initialized");
        _logger.Debug("Ctor phase: completed at {ElapsedMs} ms", ctorSw.ElapsedMilliseconds);
    }


    /// <summary>Favorites page section ViewModel (WPF FavoritesPage equivalent).</summary>
    public FavoritesSectionViewModel FavoritesSection { get; }

    /// <summary>Play history page section ViewModel (WPF PlayHistoryPage equivalent).</summary>
    public PlayHistorySectionViewModel PlayHistorySection { get; }

    /// <summary>Global search page section ViewModel (WPF GlobalSearchPage equivalent).</summary>
    public GlobalSearchSectionViewModel GlobalSearchSection { get; }


    private void ChangeBaseTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item) _themeMenuCoordinator.ApplyBaseTheme(item);
    }


    #region Keyboard Shortcuts

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
                SearchBox.Text = "";
                _viewModel.SearchText = "";
                _ = _uiResetService.ResetUiAsync();
                e.Handled = true;
                break;
            case Key.F when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
                break;
            case Key.Enter:
                switch (_viewModel.IsGridView)
                {
                    case true when GameGridView.SelectedItem is GameCardViewModel gridGame:
                        _viewModel.PlayGameCommand.Execute(gridGame);
                        break;
                    case false when GameDataGrid.SelectedItem is GameCardViewModel listGame:
                        _viewModel.PlayGameCommand.Execute(listGame);
                        break;
                }

                e.Handled = true;
                break;
            case Key.F5:
                _logger.Debug("F5 pressed: refreshing the game list");
                _viewModel.NavigateToAllGamesCommand.Execute(null);
                RefreshSidebarCounts();
                ShowToast(_localization.GetString("Refreshed", "Refreshed"),
                    _localization.GetString("Toast.Refreshed", "Game list reloaded."));
                e.Handled = true;
                break;
        }
    }

    #endregion

    #region Emergency Return Button

    private void EmergencyReturnButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            // WPF parity (GlobalSearchPage EmergencyOverlayRelease_Click): a stuck global
            // search must be canceled when the user force-releases the overlay.
            GlobalSearchSection.CancelSearch();
            _loadingOverlay.EmergencyRelease();
            ShowToast(_localization.GetString("EmergencyReset", "Emergency Reset"),
                _localization.GetString("Toast.EmergencyReset"));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in EmergencyReturnButton_Click");
        }
    }

    #endregion

    #region EasyMode

    private async void AddSystem_Click()
    {
        try
        {
            _logger.Information("Opening Easy Mode window");

            var easyModeWindow = _serviceProvider.GetRequiredService<EasyModeWindow>();
            // Avalonia ShowDialog returns immediately without a nested pump — must await it
            // before reading the result (otherwise the SystemAdded refresh below never runs).
            await easyModeWindow.ShowDialog(this);

            // If a system was added, refresh the UI and show the updated system list
            if (easyModeWindow.DataContext is EasyModeViewModel { SystemAdded: true })
            {
                _logger.Information("Easy Mode added a system; refreshing the UI");
                _viewModel.InvalidateAllGameFileCaches();
                await RefreshAfterSystemConfigurationChangeAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method AddSystem_Click");
        }
    }

    #endregion

    #region Emulator Settings (config injection)

    private void OpenInjectWindow<T>(Action<T> initialize) where T : Window
    {
        var win = _serviceProvider.GetRequiredService<T>();
        initialize(win);

        // Observed fire-and-forget: dialog faults must never go unobserved (AV-07).
        win.ShowDialog(this).ContinueWith(t =>
        {
            if (t.IsFaulted) _logger.Error(t.Exception, $"Error in injected config dialog {typeof(T).Name}.");
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    #endregion




}
