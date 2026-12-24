using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Converters;
using SimpleLauncher.Avalonia.Models;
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

    /// <summary>
    ///     Reloads the current view after a watched file change. Fire-and-forget on the UI
    ///     thread, but the task is observed: a failure is logged here instead of surfacing
    ///     later as an unobserved task exception.
    /// </summary>
    private async Task RefreshCurrentViewSafelyAsync()
    {
        try
        {
            await _viewModel.RefreshCurrentViewAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh the current view after a file change");
        }
    }

    /// <summary>Favorites page section ViewModel (WPF FavoritesPage equivalent).</summary>
    public FavoritesSectionViewModel FavoritesSection { get; }

    /// <summary>Play history page section ViewModel (WPF PlayHistoryPage equivalent).</summary>
    public PlayHistorySectionViewModel PlayHistorySection { get; }

    /// <summary>Global search page section ViewModel (WPF GlobalSearchPage equivalent).</summary>
    public GlobalSearchSectionViewModel GlobalSearchSection { get; }

    /// <summary>
    ///     Loads the game library after the window is shown so the UI thread is not
    ///     blocked during window construction. Refreshes sidebar count badges when done.
    /// </summary>
    private async void Window_Opened(object? sender, EventArgs e)
    {
        // Avalonia raises Opened again every time a hidden-to-tray window is re-shown.
        // Startup initialization and the system-selection reset must run only once or
        // restoring from the tray would throw away the user's current view.
        if (_openedInitialized) return;
        _openedInitialized = true;

        try
        {
            _logger.Debug("Main window opened; initializing the game library");

            _themeMenuCoordinator.Initialize();

            // Load the system list only: InitializeAsync's default count pass scans
            // every configured ROM folder, which delayed the system-selection grid on
            // large libraries. The grid only needs the cheap system list; the counts
            // refresh in the background once the grid is visible (WPF shows the grid
            // first and scans a system only when it is opened).
            var startupStopwatch = Stopwatch.StartNew();
            await _viewModel.InitializeAsync(includeGameCounts: false);
            _logger.Debug("System list loaded in {ElapsedMilliseconds} ms", startupStopwatch.ElapsedMilliseconds);
            RefreshSidebarCounts();

            var systems = _systemManagerService.LoadSystems();

            // First-run experience (parity with WPF MainWindow.HandleLoadedAsync):
            // if no systems are configured yet, try to auto-discover Windows Store
            // games and, failing that, offer Easy Mode to bootstrap configuration.
            if (systems.Count == 0)
            {
                await RunFirstRunExperienceAsync();
            }

            // WPF parity: show system selection screen at startup instead of
            // the All Games browser. User picks a system from the grid to begin.
            startupStopwatch.Restart();
            await ShowSystemSelectionScreenAsync();
            _logger.Debug("System selection grid shown in {ElapsedMilliseconds} ms",
                startupStopwatch.ElapsedMilliseconds);
            _logger.Debug("DisplaySystemSelectionScreenAsync called");

            // Neither count badges nor live-refresh watchers are needed to draw the
            // system-selection grid. They are started only after the first system (or
            // All Games) is opened: scanning every ROM folder and creating 80+ file
            // watchers while the 85-card grid is rendering was the main startup jank
            // source on large libraries.
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Main window load failed");
        }
    }

    /// <summary>
    ///     First-run flow: scans for installed storefront games when no systems exist, then
    ///     opens the first-run wizard if the scan still found nothing. The scanner itself is
    ///     platform-specific (registry on Windows, Steam/Heroic/Lutris/desktop entries on
    ///     Linux, bundles/manifests on macOS).
    /// </summary>
    private async Task RunFirstRunExperienceAsync()
    {
        _logger.Debug("Running first-run experience: no systems configured");
        var cancellationToken = ((IUiResetHost)this).CurrentCancellationToken;

        try
        {
            var scanningText = _localization.GetString("ScanningForGames", "Scanning for games...");
            _loadingOverlay.SetLoadingState(true, scanningText);
            _viewModel.StatusText = scanningText;
            var result = await _gameScannerService.ScanForStoreGamesAsync(cancellationToken);
            if (result.SystemWasCreated)
            {
                var foundText = _localization.GetString("FoundNewGames",
                    "Found new games. Refreshing system list.");
                _viewModel.StatusText = foundText;
                ShowToast(GameScannerService.GetPlatformSystemName(), foundText, ToastType.Success);
                _systemSelectionOrchestrator.LoadOrReloadSystemManager();
                RefreshSidebarCounts();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Information("Initial store game scan was cancelled");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error during initial store games scan");
        }
        finally
        {
            _loadingOverlay.SetLoadingState(false);
        }

        var systems = _systemManagerService.LoadSystems();
        if (systems.Count == 0)
        {
            _logger.Information("No systems configured; opening the first-run wizard");

            // The main window may have been minimized to the tray while the store scan was
            // running, which hides it; ShowDialog would then throw "Cannot show window with
            // non-visible owner" (bug 70742), so the helper falls back to a standalone window.
            var wizard = _serviceProvider.GetRequiredService<FirstRunWizardWindow>();
            if (await DialogWindowHelper.ShowDialogAsync(this, wizard, _logger) && wizard.SystemAdded)
                // The wizard embeds Easy Mode for the Add System step; refresh the grid/sidebar
                // when a system was actually saved (Skip/Finish without adding leaves it untouched).
                await RefreshAfterSystemConfigurationChangeAsync();
        }
    }

    private void ChangeBaseTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item) _themeMenuCoordinator.ApplyBaseTheme(item);
    }

    /// <summary>
    ///     Populates the sidebar system groups (manufacturer mapping, icons, counts)
    ///     from system.xml — logic lives in SidebarViewModel.
    /// </summary>
    private void PopulateSidebarFromSystemXml()
    {
        try
        {
            var systems = _systemManagerService.LoadSystems();
            _viewModel.PopulateSidebar(systems);
            _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
            _systemSelectionOrchestrator.LoadOrReloadSystemManager();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to populate sidebar from system.xml");
        }
    }

    /// <summary>
    ///     Refreshes count badges on sidebar system entries after scanning.
    /// </summary>
    public void RefreshSidebarCounts()
    {
        _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
    }

    /// <summary>
    ///     Refreshes the sidebar count badges in the background after the system-selection
    ///     grid is visible. The scan enumerates every system's ROM folders, so it must
    ///     never delay the first frame (see Window_Opened).
    /// </summary>
    private async Task RefreshSystemCountsInBackgroundAsync()
    {
        try
        {
            // Let the selected system's game list and the system-icon decode finish
            // before starting the full disk scan (84 systems on a large library). The
            // badges are cosmetic; competing with the first frame only made startup slow.
            await Task.Delay(TimeSpan.FromMilliseconds(750));

            await _viewModel.RefreshSystemCountsAsync();
            RefreshSidebarCounts();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh the sidebar game counts");
        }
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

    #region IPaginationHost

    /// <inheritdoc />
    public void SetPrevPageButtonEnabled(bool enabled)
    {
        PrevPageButton.IsEnabled = enabled;
    }

    /// <inheritdoc />
    public void SetNextPageButtonEnabled(bool enabled)
    {
        NextPageButton.IsEnabled = enabled;
    }

    /// <inheritdoc />
    public void ScrollToTop()
    {
        if (GameGridView.Items.Count > 0) GameGridView.ScrollIntoView(GameGridView.Items[0]!);

        if (_viewModel.Games.Count > 0) GameDataGrid.ScrollIntoView(_viewModel.Games[0], null);
    }

    /// <inheritdoc />
    public void UpdateTotalFilesLabel(string? text)
    {
        PaginationPanel.IsVisible = !string.IsNullOrEmpty(text);
        PaginationLabel.Text = text;
    }

    /// <inheritdoc />
    public void AddNoFilesMessage()
    {
        PaginationLabel.Text = "";
        StatusRight.Text = _localization.GetString("Empty.Title", "No Games Found");

        // The timer is one-shot: restart it so this message auto-clears after the
        // configured timeout instead of staying on screen until the next one.
        _startupInitializationService.RestartStatusBarTimer();
    }

    /// <summary>
    ///     Clears the status text (wired to the status-bar timeout timer of the startup
    ///     initialization service).
    /// </summary>
    public void ResetStatusText()
    {
        _viewModel.StatusText = "";
        StatusRight.Text = "";
    }

    private void PrevPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Navigating to the previous page");
            _viewModel.GoToPreviousPage();
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error navigating to the previous page");
        }
    }

    private void NextPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Navigating to the next page");
            _viewModel.GoToNextPage();
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error navigating to the next page");
        }
    }

    #endregion

    #region Window Bounds Persistence

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        _logger.Debug("Main window closing");

        // WPF CloseWindowEvents parity: cancel in-flight background work first so
        // background threads release locks sooner.
        try
        {
            _uiResetCancellationSource.Cancel();
            _uiResetCancellationSource.Dispose();
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Error cancelling the UI reset token on close");
        }

        SaveBounds();
    }

    private CancellationTokenSource? _shutdownWatchdogCts;

    private void SaveBounds()
    {
        var data = new WindowBoundsData
        {
            // Only Normal/Maximized are persisted: exiting via minimize-to-tray would
            // otherwise save "Minimized" and the next launch could start hidden.
            State = WindowState == WindowState.Maximized
                ? nameof(WindowState.Maximized)
                : nameof(WindowState.Normal)
        };

        if (WindowState == WindowState.Normal)
        {
            data.Left = Position.X;
            data.Top = Position.Y;
            data.Width = Width;
            data.Height = Height;
        }

        _windowBoundsStore.Save(data);
    }

    private void RestoreWindowBounds()
    {
        try
        {
            var data = _windowBoundsStore.Load();
            if (data is null) return;

            switch (data)
            {
                case { Left: not null, Top: not null, Width: not null, Height: not null }:
                {
                    // Only restore when the saved top-left corner is still on some screen
                    // (positions may be negative on multi-monitor setups with left displays).
                    var corner = new PixelPoint((int)data.Left.Value, (int)data.Top.Value);
                    var onScreen = Screens?.All.Any(s => s.Bounds.Contains(corner)) ?? false;

                    if (onScreen)
                    {
                        Position = corner;
                        Width = data.Width.Value;
                        Height = data.Height.Value;
                    }

                    break;
                }
            }

            // Never restore Minimized: the window would be hidden before the
            // hide-on-minimize handler is wired, leaving a tray-only session.
            if (data.State is not null && Enum.TryParse<WindowState>(data.State, out var state) &&
                state is WindowState.Normal or WindowState.Maximized)
            {
                WindowState = state;
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to restore window bounds");
        }
    }

    #endregion

    #region View Toggle — DataGrid parity (WPF 6 columns: Favorite / FileName / MachineDescription / FolderPath / TimesPlayed / PlayTime)

    private string _lastSortColumn = "";
    private bool _sortAscending = true;

    private void GameDataGrid_Sorting(object? sender, DataGridColumnEventArgs e)
    {
        // Intercept DataGrid's built-in sort and apply it to the underlying Games collection
        // so pagination / status counts remain correct (WPF parity).
        var column = e.Column;
        var sortMember = column.SortMemberPath;
        if (string.IsNullOrEmpty(sortMember))
        {
            // Map header translate fallback
            sortMember = column.Header?.ToString() ?? "";
        }

        // Map WPF header keys to sort fields
        var columnName = sortMember switch
        {
            "IsFavorite" => "Favorite",
            "FileName" => "FileName",
            "MachineDescription" => "MachineDescription",
            "FolderPath" => "FolderPath",
            "TimesPlayed" => "TimesPlayed",
            "PlayTime" => "PlayTime",
            _ => sortMember
        };

        // Prevent DataGrid's default view-sort (we sort the source)
        e.Handled = true;

        // Toggle direction
        SortGamesByColumn(columnName);
    }

    private void SortGamesByColumn(string columnName)
    {
        // Sort the backing (full) list, never the paginated Games slice: sorting the
        // slice only reordered the current page and was reverted by paging/filters.
        var collection = _viewModel.CurrentBaseGames;
        if (string.Equals(_lastSortColumn, columnName, StringComparison.OrdinalIgnoreCase))
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortAscending = true;
            _lastSortColumn = columnName;
        }

        _logger.Debug("Sorting games by {Column} ({Direction})", columnName,
            _sortAscending ? "ascending" : "descending");

        var sorted = columnName switch
        {
            "Favorite" => _sortAscending
                ? collection.OrderBy(g => g.IsFavorite)
                : collection.OrderByDescending(g => g.IsFavorite),
            "FileName" => _sortAscending
                ? collection.OrderBy(g => g.FileName, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FileName, StringComparer.OrdinalIgnoreCase),
            "MachineDescription" => _sortAscending
                ? collection.OrderBy(
                    g => string.IsNullOrEmpty(g.MachineDescription) ? g.FileName : g.MachineDescription,
                    StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(
                    g => string.IsNullOrEmpty(g.MachineDescription) ? g.FileName : g.MachineDescription,
                    StringComparer.OrdinalIgnoreCase),
            "FolderPath" => _sortAscending
                ? collection.OrderBy(g => g.FolderPath, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FolderPath, StringComparer.OrdinalIgnoreCase),
            "TimesPlayed" or "Times Played" => _sortAscending
                ? collection.OrderBy(g => g.PlayCount)
                : collection.OrderByDescending(g => g.PlayCount),
            "PlayTime" or "Play Time" => _sortAscending
                ? collection.OrderBy(g => ParsePlayTimeSeconds(g.PlayTime))
                : collection.OrderByDescending(g => ParsePlayTimeSeconds(g.PlayTime)),
            "Name" => _sortAscending
                ? collection.OrderBy(g => g.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.DisplayTitle, StringComparer.OrdinalIgnoreCase),
            "System" => _sortAscending
                ? collection.OrderBy(g => g.SystemName, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.SystemName, StringComparer.OrdinalIgnoreCase),
            "Path" => _sortAscending
                ? collection.OrderBy(g => g.FilePath, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FilePath, StringComparer.OrdinalIgnoreCase),
            _ => collection.OrderBy(g => g.FileName, StringComparer.OrdinalIgnoreCase)
        };

        _viewModel.ApplySortedCurrentView(sorted.ToList());
    }

    /// <summary>
    ///     Parses the display play-time format ("1h 2m 3s" / "4m 5s") into seconds so the
    ///     Play Time list column sorts numerically instead of lexicographically.
    /// </summary>
    private static double ParsePlayTimeSeconds(string? playTime)
    {
        if (string.IsNullOrWhiteSpace(playTime)) return 0;

        double seconds = 0;
        foreach (var part in playTime.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length < 2) continue;
            var unit = char.ToLowerInvariant(part[^1]);
            if (!double.TryParse(part[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                continue;

            seconds += unit switch
            {
                'h' => value * 3600,
                'm' => value * 60,
                's' => value,
                _ => 0
            };
        }

        return seconds;
    }

    private void GameDataGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (GameDataGrid.SelectedItem is GameCardViewModel game)
        {
            _logger.Debug("Game list double-click: launching {Game}", game.FilePath);
            _viewModel.PlayGameCommand.Execute(game);
        }
    }

    private void GameDataGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            // The CoverImage control decodes on the thread pool; never block the UI thread
            // here while the user arrows through a long list.
            ListViewPreviewImage.SourcePath =
                GameDataGrid.SelectedItem is GameCardViewModel game ? game.CoverPath : null;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to update list view preview");
            ListViewPreviewImage.SourcePath = null;
        }
    }

    private void GameDataGrid_RightClick(object? sender, PointerReleasedEventArgs e)
    {
        // Only handle right button
        if (!e.InitialPressMouseButton.HasFlag(MouseButton.Right)) return;

        var point = e.GetPosition(GameDataGrid);
        // Walk up to the row
        var row = GameDataGrid.InputHitTest(point) is Visual hit ? FindParent<DataGridRow>(hit) : null;
        if (row?.DataContext is not GameCardViewModel game) return;

        // Ensure row is selected
        GameDataGrid.SelectedItem = game;
        _gameContextMenuCoordinator.ShowGameContextMenu(this, game, GameDataGrid, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
        e.Handled = true;
    }

    private void GameGridView_RightClick(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        var props = e.GetCurrentPoint(GameGridView).Properties;
        if (!props.IsRightButtonPressed) return;

        var point = e.GetPosition(GameGridView);
        var item = GameGridView.InputHitTest(point) is Visual hit ? FindParent<ListBoxItem>(hit) : null;
        if (item?.DataContext is not GameCardViewModel game) return;

        GameGridView.SelectedItem = game;
        _gameContextMenuCoordinator.ShowGameContextMenu(this, game, GameGridView, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
        e.Handled = true;
    }

    #endregion

    #region Category Tabs

    /// <summary>
    ///     The page sections embedded in the content area (WPF FavoritesPage /
    ///     PlayHistoryPage / GlobalSearchPage equivalents).
    /// </summary>
    private enum MainSection
    {
        None,
        Favorites,
        PlayHistory,
        GlobalSearch
    }

    /// <summary>
    ///     Shows the requested section and hides the others (including the game browser).
    ///     Favorites and Play History reload their data every time they are opened.
    /// </summary>
    private async Task ShowSectionAsync(MainSection section)
    {
        _logger.Debug("Showing section {Section}", section);

        // System selection screen is always hidden when a content view is active
        SystemSelectionRoot.IsVisible = false;

        // WPF parity: Favorites / Play History / Global Search pages replace the whole
        // game-browser content in WPF (MainGameContent vs PageContentFrame), so the top
        // system-selection bar (and its status bar) is never shown on them. Navigating
        // to a system re-shows it (NavigateToSystemAsync) before this method runs.
        TopSystemSelection.IsVisible = section == MainSection.None;

        // WPF parity: the status bar is shown whenever a system/game view is active
        StatusBarArea.IsVisible = true;

        // WPF parity (GlobalSearchPage_Unloaded): leaving the Global Search page cancels an
        // in-flight search so it cannot keep enumerating folders in the background.
        if (section != MainSection.GlobalSearch && GlobalSearchSectionRoot.IsVisible)
        {
            GlobalSearchSection.CancelSearch();
        }

        FavoritesSectionRoot.IsVisible = section == MainSection.Favorites;
        PlayHistorySectionRoot.IsVisible = section == MainSection.PlayHistory;
        GlobalSearchSectionRoot.IsVisible = section == MainSection.GlobalSearch;
        GameBrowserPanel.IsVisible = section == MainSection.None;

        switch (section)
        {
            case MainSection.Favorites:
                await RunWithLoadingOverlayAsync(
                    _localization.GetString("LoadingGames", "Loading Games..."),
                    FavoritesSection.LoadFavoritesAsync);
                break;
            case MainSection.PlayHistory:
                await RunWithLoadingOverlayAsync(
                    _localization.GetString("LoadingGames", "Loading Games..."),
                    PlayHistorySection.LoadHistoryAsync);
                break;
            case MainSection.GlobalSearch:
                // The section ViewModel is a singleton: refresh the system dropdown so
                // systems added/renamed/deleted since the last visit are reflected.
                GlobalSearchSection.RefreshSystemNames();
                break;
        }
    }

    /// <summary>
    ///     Runs an awaited operation with the reference-counted loading overlay visible
    ///     (WPF parity for long shell operations that are not game-file loads). The
    ///     overlay hides again when the operation completes or throws.
    /// </summary>
    private async Task RunWithLoadingOverlayAsync(string message, Func<Task> operation)
    {
        _loadingOverlay.SetLoadingState(true, message);
        try
        {
            await operation();
        }
        finally
        {
            _loadingOverlay.SetLoadingState(false);
        }
    }

    #endregion

    #region Search

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressSearchBoxTextChanged) return;

        var query = SearchBox.Text;
        _viewModel.SearchText = query ?? "";
        _viewModel.StatusText = string.IsNullOrEmpty(query)
            ? _localization.GetString("Status.Ready", "Ready")
            : string.Format(_localization.GetString("Status.SearchQuery", "Search: \"{0}\""), query);
    }

    /// <summary>Enter in the main search box executes the search immediately (WPF parity).</summary>
    private async void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        try
        {
            if (e.Key != Key.Enter) return;

            e.Handled = true;
            await _viewModel.SearchAsync(SearchBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method SearchBox_KeyDown");
            var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
            await messageBox.ShowAsync(UserDialogRequest.Error("Therewasanerrorwiththesearchengine", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    /// <summary>Search button (WPF SearchButton parity): executes the current search.</summary>
    private async void SearchButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var query = SearchBox.Text;
            _logger.Debug("Search button clicked for query '{Query}'", query);

            await _viewModel.SearchAsync(query);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method SearchButton_Click");
            var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
            await messageBox.ShowAsync(UserDialogRequest.Error("Therewasanerrorwiththesearchengine", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
        finally
        {
            SearchBox.Focus();
        }
    }

    #endregion

    #region System & Emulator Selection (Top Bar)

    /// <summary>
    ///     Top System ComboBox: delegates to the system selection orchestrator
    ///     which navigates to the selected system and refreshes the Emulator ComboBox.
    /// </summary>
    private void SystemComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _logger.Debug("System ComboBox selection changed to '{System}'", SystemComboBox.SelectedItem);
        _ = _systemSelectionOrchestrator.HandleSystemSelectionChangedAsync();
    }

    /// <summary>
    ///     Top Emulator ComboBox: stores the chosen emulator so launches use it instead
    ///     of the system's first emulator.
    /// </summary>
    private void EmulatorComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _viewModel.SelectedEmulatorName = EmulatorComboBox.SelectedItem?.ToString();
        _logger.Debug("Emulator ComboBox selection changed to '{Emulator}'", _viewModel.SelectedEmulatorName);
    }

    #endregion

    #region Left Navigation Rail

    /// <summary>Nav rail: restart / home — returns to the All Games view.</summary>
    private void NavRestartButton_Click(object? sender, RoutedEventArgs e)
    {
        HomeButton_Click();
    }

    /// <summary>Nav rail: opens the Favorites section.</summary>
    private async void NavFavoritesButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await ShowSectionAsync(MainSection.Favorites);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavFavoritesButton_Click");
        }
    }

    /// <summary>Nav rail: opens the Global Search section.</summary>
    private async void NavGlobalSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await ShowSectionAsync(MainSection.GlobalSearch);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavGlobalSearchButton_Click");
        }
    }

    /// <summary>Nav rail: opens the Play History section.</summary>
    private async void NavHistoryButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await ShowSectionAsync(MainSection.PlayHistory);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavHistoryButton_Click");
        }
    }

    /// <summary>Nav rail: opens the RetroAchievements window.</summary>
    private void NavRetroAchievementsButton_Click(object? sender, RoutedEventArgs e)
    {
        RetroAchievements_Click(sender, e);
    }

    /// <summary>Nav rail: opens the Edit System (expert) window.</summary>
    private void NavEditSystemButton_Click(object? sender, RoutedEventArgs e)
    {
        ExpertMode_Click(sender, e);
    }

    /// <summary>Nav rail: toggles between grid and list view (WPF ToggleViewMode parity).</summary>
    private void NavToggleViewModeButton_Click(object? sender, RoutedEventArgs e)
    {
        _viewModel.IsGridView = !_viewModel.IsGridView;
        _settings.ViewMode = _viewModel.IsGridView ? "GridView" : "ListView";
        _ = _settings.SaveAsync();
        _logger.Information("View mode toggled to {ViewMode}", _settings.ViewMode);
        UpdateViewModeCheckMarks();
        _playSound.PlayNotificationSound();
    }

    /// <summary>Nav rail: cycles the button aspect ratio (WPF NavToggleButtonAspectRatio parity).</summary>
    private async void NavToggleButtonAspectRatioButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            // WPF parity: ignore the toggle while a game-library load is in progress.
            if (_viewModel.IsLoading) return;

            var aspectRatios = new List<string>
                { "Square", "Wider", "SuperWider", "SuperWider2", "Taller", "SuperTaller", "SuperTaller2" };

            var currentIndex = Math.Max(aspectRatios.IndexOf(_settings.ButtonAspectRatio ?? "Square"), 0);
            var nextIndex = (currentIndex + 1) % aspectRatios.Count;
            var newAspectRatio = aspectRatios[nextIndex];

            _settings.ButtonAspectRatio = newAspectRatio;
            await _settings.SaveAsync();
            // Binding-driven refresh: the card Height MultiBinding carries
            // ButtonAspectRatio, so heights re-render in place. A full ReloadGames
            // here rescans the whole library on the UI thread and freezes the app.
            _viewModel.ButtonAspectRatio = newAspectRatio;
            UpdateButtonAspectRatioCheckMarks(newAspectRatio);
            _logger.Information("Button aspect ratio toggled to {AspectRatio}", newAspectRatio);
            _playSound.PlayNotificationSound();
            ShowToast(_localization.GetString("ButtonAspectRatio", "Button Aspect Ratio"),
                $"{_localization.GetString("TogglingButtonAspectRatio", "Toggling button aspect ratio...")} {newAspectRatio}");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavToggleButtonAspectRatioButton_Click");
        }
    }

    /// <summary>Nav rail: zooms in — system icons on the selection screen, cards otherwise.</summary>
    private async void NavZoomInButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _playSound.PlayNotificationSound();
            await HandleZoomAsync(1);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavZoomInButton_Click");
        }
    }

    /// <summary>Nav rail: zooms out — system icons on the selection screen, cards otherwise.</summary>
    private async void NavZoomOutButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _playSound.PlayNotificationSound();
            await HandleZoomAsync(-1);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method NavZoomOutButton_Click");
        }
    }

    #endregion

    #region RetroAchievements

    /// <summary>
    ///     Opens the RetroAchievements profile window.
    /// </summary>
    private void RetroAchievements_Click(object? sender, RoutedEventArgs e)
    {
        _logger.Information("Opening RetroAchievements window");

        // Track the opened modeless instance: RetroAchievementsWindow is registered transient,
        // so resolving a new instance on every click always returned an invisible window and
        // duplicated the profile windows.
        if (_retroAchievementsWindow is { IsVisible: true } existing)
        {
            existing.Activate();
            return;
        }

        var raWindow = _serviceProvider.GetRequiredService<RetroAchievementsWindow>();
        _retroAchievementsWindow = raWindow;
        raWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_retroAchievementsWindow, raWindow)) _retroAchievementsWindow = null;
        };
        raWindow.Show(this);
    }

    #endregion


}
