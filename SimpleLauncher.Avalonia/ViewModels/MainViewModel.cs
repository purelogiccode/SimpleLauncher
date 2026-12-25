using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.GameCards;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.LoadingOverlay;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.Services.ViewLoad;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.RetroAchievements;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     Main ViewModel for the game browser.
///     Phase 6: Wired to real SystemManagerService, ILauncherService, and game scanning.
/// </summary>
internal partial class MainViewModel : ObservableObject, ILoadingState, ILaunchFeedback
{
    private const int MinThumbnailSize = 50;
    private const int MaxThumbnailSize = 800;
    private const int ZoomStep = 50;
    private readonly FavoritesManager _favoritesManager;
    private readonly IFindCoverImageService _findCoverImage;
    private readonly SystemArtRatioService _artRatio;
    private readonly AvaloniaGameFilterService _gameFilter;
    private readonly GameCardLibraryService _gameCards;
    private readonly LauncherService _launcher;
    private readonly Lock _launchGate = new();
    private readonly HashSet<string> _launchingGames = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal);
    private readonly AvaloniaGameFileLoadingOrchestrator _loadingOrchestrator;
    private readonly AvaloniaLoadingOverlayService _loadingOverlay;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly IPaginationService _pagination;
    private readonly PlayHistoryManager _playHistoryManager;
    private readonly IRetroAchievementsHashScanner _raHashScanner;
    private readonly RetroAchievementsGameFilterService _raGameFilter;
    private readonly SettingsManagerService _settings;
    private readonly ISystemImageResolverService? _systemImageResolver;
    private readonly SystemManagerService _systemManager;
    private readonly IWindowContext _windowContext;
    private List<SystemManagerConfig> _allSystems;

    // Owns view-load generations, cancellation, and the loading-overlay reference so a
    // superseded scan cannot overwrite the current view or strand the overlay.
    private readonly ViewLoadCoordinator _viewLoad;

    // True when the Favorites view was opened for the selected system (not the global
    // Favorites view). RefreshCurrentViewAsync uses it to keep the same scope.
    private bool _favoritesScopeIsSystem;

    /// <summary>
    ///     Font size for the game title caption on cards (from the Filename Font Size setting).
    /// </summary>
    [ObservableProperty]
    public partial double CaptionFontSize { get; set; }

    /// <summary>
    ///     Font size for the MAME machine description line on cards
    ///     (from the Machine Name Font Size setting, WPF parity).
    /// </summary>
    [ObservableProperty]
    public partial double MachineNameFontSize { get; set; }

    [ObservableProperty] public partial double CardWidth { get; set; } = 168;

    /// <summary>
    ///     Button aspect-ratio override key (Square/Wider/Taller/…). Bound into the card
    ///     Height MultiBinding so ratio changes re-render card heights in place — no
    ///     library rescan needed (a full ReloadGames here froze the UI on large libraries).
    /// </summary>
    [ObservableProperty]
    public partial string ButtonAspectRatio { get; set; }

    /// <summary>
    ///     The uniform size of one game card, including its outer margin. Used by the
    ///     virtualizing wrap panel to compute the scroll extent and the visible range
    ///     without measuring every card.
    /// </summary>
    public Size CardSize => new(
        CardWidth + SystemArtRatioService.CardOuterMargin,
        _artRatio.GetArtHeight(CardWidth, SelectedSystem, IsMixedView, ButtonAspectRatio) +
        SystemArtRatioService.CardCaptionHeight + SystemArtRatioService.CardOuterMargin);

    partial void OnCardWidthChanged(double value)
    {
        _ = value; // Parameter is required by the generated partial method signature.
        OnPropertyChanged(nameof(CardSize));
    }

    partial void OnSelectedSystemChanged(string value)
    {
        _ = value; // Parameter is required by the generated partial method signature.
        OnPropertyChanged(nameof(CardSize));
    }

    partial void OnIsMixedViewChanged(bool value)
    {
        _ = value; // Parameter is required by the generated partial method signature.
        OnPropertyChanged(nameof(CardSize));
    }

    partial void OnButtonAspectRatioChanged(string value)
    {
        _ = value; // Parameter is required by the generated partial method signature.
        OnPropertyChanged(nameof(CardSize));
    }

    /// <summary>
    ///     The full (un-paginated) game list of the current view. Pagination slices this
    ///     into <see cref="Games" /> when the total exceeds the configured page size.
    /// </summary>
    private List<GameCardViewModel> _currentAllGames = [];

    /// <summary>
    ///     The unfiltered full game list of the current view (before the letter filter
    ///     is applied). Clearing the letter filter restores the games from this list.
    /// </summary>
    private List<GameCardViewModel> _currentBaseGames = [];

    /// <summary>
    ///     Gets the unfiltered full game list of the current view (read-only snapshot).
    ///     The DataGrid header sort reads this list so the sort is applied before pagination.
    /// </summary>
    public IReadOnlyList<GameCardViewModel> CurrentBaseGames => _currentBaseGames;

    [ObservableProperty] public partial string GameCountText { get; set; } = "0 games";

    [ObservableProperty] public partial ObservableCollection<GameCardViewModel> Games { get; set; } = new();

    [ObservableProperty] public partial bool IsGridView { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; set; }

    [ObservableProperty] public partial bool IsMixedView { get; set; } = true;

    /// <summary>
    ///     Whether the play-time display is visible for the selected system (hidden for
    ///     url/lnk systems, matching WPF IsPlayTimeVisible).
    /// </summary>
    [ObservableProperty]
    public partial bool IsPlayTimeVisible { get; set; } = true;

    [ObservableProperty] public partial bool IsShowingFavorites { get; set; }

    /// <summary>
    ///     True while the selected system's configuration summary is shown over the game
    ///     browser. Selecting a system loads its games immediately and only stores the
    ///     summary; the user opens it explicitly with the status-bar info button.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSystemInfoVisible { get; set; }

    /// <summary>
    ///     Display lines of the selected system's configuration summary (empty when none
    ///     is shown). Populated by <see cref="SetSystemInformation" />.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<SystemInfoLine> SystemInfoLines { get; set; } = [];

    /// <summary>
    ///     True when the game list is filtered to RetroAchievements-compatible games
    ///     (hash-based match, same as the WPF "Show Games With RetroAchievements").
    /// </summary>
    [ObservableProperty]
    public partial bool IsShowingRetroAchievements { get; set; }

    [ObservableProperty] public partial string LoadingMessage { get; set; } = "Loading…";

    /// <summary>
    ///     MAME sort order toggle state: "FileName" (default) or "MachineDescription".
    ///     Matches the WPF sort-order toggle button.
    /// </summary>
    private string _mameSortOrder = "FileName";

    /// <summary>
    ///     Play-time string shown for the selected system (WPF PlayTime parity, driven by
    ///     the system selection orchestrator from the user's play-time settings).
    /// </summary>
    [ObservableProperty]
    public partial string PlayTime { get; set; } = "00:00:00";

    private CancellationTokenSource? _searchCts;

    [ObservableProperty] public partial string SearchText { get; set; } = "";

    [ObservableProperty] public partial string SelectedSystem { get; set; } = "";

    [ObservableProperty] public partial string StatusText { get; set; } = "Ready";

    /// <summary>
    ///     Guards the programmatic <see cref="SearchText" /> reset inside
    ///     <see cref="PickRandomGameAsync" /> so it does not start a debounced reload
    ///     that would wipe the random-pick result.
    /// </summary>
    private bool _suppressSearchReload;

    public MainViewModel(
        FavoritesManager favoritesManager,
        PlayHistoryManager playHistoryManager,
        SystemManagerService systemManager,
        LauncherService launcher,
        IFindCoverImageService findCoverImage,
        SettingsManagerService settings,
        IPaginationService pagination,
        AvaloniaGameFileLoadingOrchestrator loadingOrchestrator,
        IRetroAchievementsHashScanner raHashScanner,
        IRetroAchievementsHashStore raHashStore,
        RetroAchievementsManager raManager,
        IUserDialogService messageBox,
        IMameDataService mameData,
        AvaloniaGameFilterService gameFilter,
        AvaloniaLoadingOverlayService loadingOverlay,
        LocalizationService localization,
        ILogger logger,
        IWindowContext windowContext,
        ISystemImageResolverService? systemImageResolver = null,
        IRetroAchievementsSystemMatcher? raSystemMatcher = null,
        SystemArtRatioService? artRatioService = null,
        GameCardLibraryService? gameCardLibrary = null,
        RetroAchievementsGameFilterService? raGameFilter = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _windowContext = windowContext ?? throw new ArgumentNullException(nameof(windowContext));
        _favoritesManager = favoritesManager;
        _playHistoryManager = playHistoryManager;
        _systemManager = systemManager;
        _launcher = launcher;
        _launcher.GamePlayed += OnGamePlayed;
        _findCoverImage = findCoverImage;
        _artRatio = artRatioService ?? new SystemArtRatioService(settings);
        _settings = settings;
        _pagination = pagination;
        _loadingOrchestrator = loadingOrchestrator;
        _raHashScanner = raHashScanner;
        _messageBox = messageBox;
        _gameFilter = gameFilter;
        _gameCards = gameCardLibrary ?? new GameCardLibraryService(
            loadingOrchestrator, favoritesManager, playHistoryManager, findCoverImage,
            mameData, raSystemMatcher, settings, gameFilter, _logger);
        _raGameFilter = raGameFilter ?? new RetroAchievementsGameFilterService(
            _gameCards, raHashStore, raManager, _logger);
        _loadingOverlay = loadingOverlay;
        _viewLoad = new ViewLoadCoordinator(_loadingOverlay.SetLoadingState);
        _systemImageResolver = systemImageResolver;
        _localization = localization;
        Sidebar = new SidebarViewModel();

        _allSystems = _systemManager.LoadSystems();

        // Apply the saved preferences (settings.xml): default view mode and card size
        IsGridView = !string.Equals(settings.ViewMode, "ListView", StringComparison.OrdinalIgnoreCase);
        if (settings.ThumbnailSize is >= 50 and <= 800) CardWidth = settings.ThumbnailSize;
        ButtonAspectRatio = settings.ButtonAspectRatio ?? "Square";

        CaptionFontSize = settings.FilenameFontSize switch
        {
            "Small" => 11,
            "Big" => 16,
            _ => 13
        };

        MachineNameFontSize = settings.MachineNameFontSize switch
        {
            "Small" => 13,
            "Big" => 17,
            _ => 15
        };

        // NOTE: game loading is deferred to InitializeAsync() (called after the window
        // loads) so this constructor never blocks the UI thread scanning large ROM collections.
    }

    /// <summary>
    ///     Gets the current MAME sort order ("FileName" or "MachineDescription").
    /// </summary>
    public string MameSortOrder => _mameSortOrder;

    /// <summary>
    ///     The emulator selected in the top System Selection bar. When set, launches use
    ///     it instead of the system's first configured emulator (WPF EmulatorComboBox parity).
    /// </summary>
    public string? SelectedEmulatorName { get; set; }

    public bool IsEmpty => Games.Count == 0;

    /// <summary>
    ///     Sidebar state (system groups, icons, live counts). Populated by the window after load.
    /// </summary>
    public SidebarViewModel Sidebar { get; }

    /// <summary>
    ///     Gets the number of games per system name. Updated after each navigation/scan.
    /// </summary>
    public Dictionary<string, int> SystemGameCounts { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Gets the current active letter filter (empty string = All).
    ///     Used by the UI reset host to read and restore the filter state.
    /// </summary>
    public string LetterFilter { get; private set; } = "";

    /// <summary>
    ///     Raised when a navigation action forces the Show Games filter to ShowAll, so the
    ///     window can refresh the Options menu check mark (WPF ApplyShowGamesSetting parity).
    /// </summary>
    public event Action? ShowGamesFilterChanged;

    /// <summary>
    ///     ILaunchFeedback implementation for the launcher: raises the toast event.
    /// </summary>
    public void ShowToast(string title, string message)
    {
        ToastRequested?.Invoke(title, message);
    }

    /// <summary>
    ///     ILaunchFeedback implementation for the launcher: sets the status bar text.
    /// </summary>
    public void SetStatusText(string text)
    {
        StatusText = text;
    }

    /// <summary>
    ///     ILoadingState implementation for the launcher: delegates to the
    ///     <see cref="AvaloniaLoadingOverlayService" /> for thread-safe reference-counted
    ///     loading state management.
    /// </summary>
    public void SetLoadingState(bool isLoading, string? message = null)
    {
        _loadingOverlay.SetLoadingState(isLoading, message);
    }

    /// <summary>
    ///     Rebuilds the sidebar from the given system configurations, passing the
    ///     image resolver (if registered) so sidebar icons use annotation-stripped
    ///     and fuzzy matching (WPF SystemImageResolverService parity).
    /// </summary>
    public void PopulateSidebar(IEnumerable<SystemManagerConfig> systems)
    {
        Sidebar.Populate(systems, _systemImageResolver);
    }

    /// <summary>
    ///     Reloads the game list and reapplies the Show Games filter, filename
    ///     display mode, and card sizing (called after menu-driven setting changes).
    /// </summary>
    public async Task ReloadGamesAsync()
    {
        _logger.Debug("Reloading the game list");
        await LoadAllGamesAsync();
    }

    /// <summary>
    ///     Reloads only the currently selected system after its cover files changed. This
    ///     keeps the user in the open system and avoids an unnecessary all-systems scan
    ///     (which used to keep the loading overlay alive after Download Missing Covers).
    /// </summary>
    public async Task ReloadCurrentSystemAsync()
    {
        if (string.IsNullOrEmpty(SelectedSystem))
        {
            await ReloadGamesAsync();
            return;
        }

        _logger.Debug("Reloading the current system {System}", SelectedSystem);
        await NavigateToSystemCoreAsync(SelectedSystem, preservePagination: true);
    }

    /// <summary>
    ///     Re-applies the Filename Preferences display mode (Original / CleanUp / NoFilename)
    ///     to the already-loaded cards in place. Called after the menu-driven setting change
    ///     instead of a full library reload: the mode only affects the caption text, so there
    ///     is no disk work to redo. A full <see cref="ReloadGamesAsync" /> here rescans every
    ///     system under the loading overlay and resets the view to All Games — on large
    ///     libraries the toggle looks stuck "loading forever" and kicks the user out of the
    ///     open system (WPF only rebuilds the current view's buttons). The in-place refresh
    ///     keeps the system, letter filter, pagination and scroll position untouched.
    /// </summary>
    public void RefreshFilenameDisplayTitles()
    {
        if (_currentBaseGames.Count == 0) return;

        _logger.Debug("Refreshing filename display titles ({FilenameDisplayMode})", _settings.FilenameDisplayMode);
        foreach (var game in _currentBaseGames)
            game.DisplayTitle = GetDisplayTitle(game.FileName);
    }

    /// <summary>
    ///     Shows or hides the MAME machine-description line on the loaded cards after the
    ///     Options → Filename Preferences toggle (WPF GameButtonFactory parity). The
    ///     description is already on each card; no disk scan is needed.
    /// </summary>
    public void RefreshMachineNameVisibility()
    {
        if (_currentBaseGames.Count == 0) return;

        _logger.Debug("Refreshing machine name visibility ({DisplayMachineName})", _settings.DisplayMachineName);
        foreach (var game in _currentBaseGames)
        {
            game.ShowMachineDescription = _settings.DisplayMachineName &&
                                          !string.IsNullOrWhiteSpace(game.MachineDescription);
        }
    }

    /// <summary>
    ///     Re-applies the overlay-button menu settings (RetroAchievements / video / info)
    ///     to the loaded cards in place. Called after the menu toggle instead of a full
    ///     library reload: the settings only affect per-card button visibility, so there
    ///     is no disk work to redo and the open system, letter filter, page and scroll
    ///     position stay untouched (WPF reloads the list; this is the Avalonia equivalent
    ///     that does not kick the user out of the open system).
    /// </summary>
    public void RefreshOverlayButtons()
    {
        if (_currentBaseGames.Count == 0) return;

        _logger.Debug("Refreshing overlay buttons (RA={RaEnabled}, Video={VideoEnabled}, Info={InfoEnabled})",
            _settings.OverlayRetroAchievementButton, _settings.OverlayOpenVideoButton,
            _settings.OverlayOpenInfoButton);

        foreach (var game in _currentBaseGames)
        {
            game.ShowRetroAchievementOverlay = _settings.OverlayRetroAchievementButton && game.IsRaSupported;
            game.ShowVideoOverlay = _settings.OverlayOpenVideoButton;
            game.ShowInfoOverlay = _settings.OverlayOpenInfoButton;
        }
    }

    /// <summary>
    ///     Reloads the system snapshot and game counts after the system configuration
    ///     changes (system added/edited/deleted in Easy Mode or Edit System).
    ///     Without this, navigation keeps filtering the stale snapshot: a newly added
    ///     system shows 0 games, an edited system scans the old folders, and a
    ///     deleted system keeps showing its games until restart.
    ///     Disk enumeration runs on the thread pool (startup InitializeAsync parity);
    ///     state is applied back on the UI context.
    /// </summary>
    public async Task ReloadSystemsAfterConfigurationChangeAsync()
    {
        try
        {
            var (systems, counts) = await Task.Run(() =>
            {
                var loadedSystems = _systemManager.LoadSystems();
                var loadedCounts = ComputeSystemCounts(loadedSystems);
                return (loadedSystems, loadedCounts);
            });

            _allSystems = systems;
            SystemGameCounts = counts;
            _logger.Debug("Reloaded {SystemCount} system(s) after a configuration change", systems.Count);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to reload systems after configuration change");
        }
    }

    /// <summary>
    ///     Applies the saved Games Per Page setting to the pagination service (called once
    ///     after the main window loads, and again whenever the setting changes via the menu).
    /// </summary>
    public void ConfigurePagination(int filesPerPage)
    {
        _pagination.FilesPerPage = filesPerPage;
        _pagination.PaginationThreshold = filesPerPage;
    }

    /// <summary>
    ///     Re-applies pagination to the already-loaded current view after the Games Per Page
    ///     preference changes, without rescanning the library or leaving the open view.
    /// </summary>
    public void ReapplyPaginationAfterPageSizeChange()
    {
        _pagination.Reset();
        ReapplyPagination();
    }

    /// <summary>
    ///     Navigates to the previous page of the current view (called by the status-bar button).
    /// </summary>
    public void GoToPreviousPage()
    {
        _pagination.GoToPreviousPage();
        ReapplyPagination();
    }

    /// <summary>
    ///     Navigates to the next page of the current view (called by the status-bar button).
    /// </summary>
    public void GoToNextPage()
    {
        _pagination.GoToNextPage();
        ReapplyPagination();
    }

    /// <summary>
    ///     Re-applies pagination to <see cref="_currentAllGames" /> and updates the displayed
    ///     <see cref="Games" /> collection plus the game count label.
    /// </summary>
    private void ReapplyPagination()
    {
        // Drives the pagination buttons/labels and clamps CurrentPage when the list shrank.
        _pagination.ApplyPagination(_currentAllGames.ConvertAll(g => g.FilePath));

        // Slice the CARDS by index. Mapping the page's file paths back through a HashSet
        // duplicated every card that shares a path (the same folder configured for two
        // systems) and produced pages larger than FilesPerPage / repeated entries.
        var page = _pagination.TotalFiles > _pagination.PaginationThreshold
            ? _currentAllGames
                .Skip((_pagination.CurrentPage - 1) * _pagination.FilesPerPage)
                .Take(_pagination.FilesPerPage)
                .ToList()
            : _currentAllGames;

        Games = new ObservableCollection<GameCardViewModel>(page);
        UpdateGameCount();
    }

    /// <summary>
    ///     Stores the full list for the current view and displays it through pagination
    ///     (every navigation/search/refresh path routes through this method).
    ///     <paramref name="preservePagination" /> is passed explicitly by the reload paths
    ///     (file-watcher refresh) so a concurrent user navigation can never consume a shared
    ///     flag and keep the wrong page.
    /// </summary>
    private void ShowGames(List<GameCardViewModel> fullList, bool preservePagination = false)
    {
        // Loading games replaces the system configuration summary (WPF parity: the
        // letter buttons clear the info panel and render the game buttons).
        IsSystemInfoVisible = false;

        // A freshly loaded list starts on its first page (WPF parity: loading a system
        // and clicking a letter — including "All" — restart pagination). The watcher
        // reload is the exception: it keeps the user on the current page.
        if (!preservePagination) _pagination.Reset();

        _currentBaseGames = fullList;
        ReapplyLetterFilterAndPagination();
    }

    /// <summary>
    ///     Empties the displayed grid before a new view starts scanning the disk. The
    ///     loading overlay is translucent, so without this the previous system's covers
    ///     stayed visible while the new list was being prepared (WPF
    ///     SetUiBeforeLoadGameFilesAsync clears the panel at the start too).
    /// </summary>
    private void ClearGameViewBeforeLoad()
    {
        IsSystemInfoVisible = false;
        _currentBaseGames = [];
        _currentAllGames = [];
        _pagination.Reset();
        Games = []; // OnGamesChanged updates the count and IsEmpty
    }

    /// <summary>
    ///     Scans and filters the library on the thread pool while the reference-counted
    ///     loading overlay is visible (WPF LoadGameFilesAsync parity: the overlay covers
    ///     the disk scan, not just the UI update). Delegates generation, cancellation and
    ///     overlay ownership to <see cref="ViewLoadCoordinator" />; returns null when a newer
    ///     view load superseded this one while it was scanning - callers must not apply the result.
    /// </summary>
    /// <param name="loadingMessage">The message shown on the loading overlay.</param>
    /// <param name="load">The background work producing the view data; observes the supplied cancellation token.</param>
    /// <param name="clearBeforeLoad">
    ///     True for user-initiated view changes: the old grid is emptied immediately so
    ///     it cannot show through the translucent overlay. False for the file-watcher
    ///     refresh, which updates the current view in place.
    /// </param>
    private Task<T?> RunViewLoadAsync<T>(string loadingMessage, Func<CancellationToken, T> load,
        bool clearBeforeLoad = true) where T : class
    {
        return _viewLoad.RunAsync(loadingMessage, load, clearBeforeLoad ? ClearGameViewBeforeLoad : null);
    }

    /// <summary>
    ///     Re-applies the current letter filter to the base game list, then re-applies
    ///     pagination and updates the displayed collection.
    /// </summary>
    private void ReapplyLetterFilterAndPagination()
    {
        _currentAllGames = ApplyLetterFilter(_currentBaseGames);
        ReapplyPagination();
    }

    /// <summary>
    ///     Replaces the backing list of the current view with the given sorted list and
    ///     re-applies the letter filter and pagination. Sorting the backing collection
    ///     (instead of the displayed <see cref="Games" /> slice) keeps the order stable
    ///     across paging and filter changes.
    /// </summary>
    public void ApplySortedCurrentView(List<GameCardViewModel> sortedGames)
    {
        _currentBaseGames = sortedGames;
        ReapplyLetterFilterAndPagination();
    }

    /// <summary>
    ///     Filters the given game list by the active <see cref="LetterFilter" /> ("" = all).
    ///     Delegates to <see cref="AvaloniaGameFilterService.FilterByLetter" />.
    /// </summary>
    private List<GameCardViewModel> ApplyLetterFilter(List<GameCardViewModel> games)
    {
        return AvaloniaGameFilterService.FilterByLetter(games, LetterFilter);
    }

    /// <summary>
    ///     Sets the active letter filter ("" = All) and re-applies it to the current view.
    /// </summary>
    public void SetLetterFilter(string letter)
    {
        // The letter buttons are the "load the games" action (WPF parity): reveal the
        // game browser and drop the selected system's configuration summary.
        IsSystemInfoVisible = false;
        LetterFilter = letter ?? "";

        // WPF parity (HandleTopLetterNumberMenuClickAsync): every letter button —
        // including "All" — restarts pagination on page 1.
        _pagination.Reset();

        ReapplyLetterFilterAndPagination();
        StatusText = string.IsNullOrEmpty(LetterFilter)
            ? _localization.GetString("Status.AllGames", "All Games")
            : string.Format(_localization.GetString("Filteringby", "Filtering by {0}"), LetterFilter);
    }

    /// <summary>
    ///     Handles a letter-bar click (WPF TopLetterNumberMenuClickAsync parity): the
    ///     complete library of the current context — the selected system, or every system
    ///     when none is selected — is reloaded before the letter is applied, so a previous
    ///     RetroAchievements / Favorites / Recently Played / search view never limits the
    ///     results. The search box is cleared like in WPF.
    /// </summary>
    public async Task ApplyLetterFilterAsync(string letter)
    {
        try
        {
            IsSystemInfoVisible = false;
            LetterFilter = letter ?? "";
            ClearSearchTextSilently();
            IsShowingFavorites = false;
            IsShowingRetroAchievements = false;
            IsMixedView = string.IsNullOrEmpty(SelectedSystem);

            _logger.Debug("Letter filter selected: '{Letter}'", LetterFilter);

            var systems = string.IsNullOrEmpty(SelectedSystem)
                ? _allSystems
                : _allSystems
                    .Where(s => string.Equals(s.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase))
                    .ToList();

            // Always prefer the configuration from the system manager (same reason as
            // NavigateToSystemCoreAsync: the snapshot may still predate an edit).
            if (!string.IsNullOrEmpty(SelectedSystem))
            {
                var current = _systemManager.GetSystem(SelectedSystem);
                if (current is not null) systems = [current];
            }

            var games = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                ct =>
                {
                    var scanned = ScanGames(systems, ct);
                    ApplyFavoritesAndHistory(scanned);
                    return scanned;
                });

            if (games is null) return; // superseded by a newer view load

            ShowGames(games);
            StatusText = string.IsNullOrEmpty(LetterFilter)
                ? _localization.GetString("Status.AllGames", "All Games")
                : string.Format(_localization.GetString("Filteringby", "Filtering by {0}"), LetterFilter);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load the library for letter '{Letter}'", letter);
            StatusText = _localization.GetString("Errorloadinggames", "Error loading games");
        }
    }

    /// <summary>
    ///     Stores the selected system's configuration summary without displaying it:
    ///     selecting a system loads its games immediately, and the summary stays one
    ///     click away through the status-bar info button.
    /// </summary>
    public void SetSystemInformation(IReadOnlyList<SystemInfoLine> lines)
    {
        SystemInfoLines = lines;
    }

    /// <summary>
    ///     Displays the stored configuration summary over the game browser (invoked
    ///     explicitly by the status-bar info button). Any game load hides it again.
    /// </summary>
    public void ShowSystemInformation(IReadOnlyList<SystemInfoLine> lines)
    {
        SystemInfoLines = lines;
        IsSystemInfoVisible = lines.Count > 0;
    }

    /// <summary>
    ///     Clears the letter filter (equivalent to pressing the "All" letter button).
    /// </summary>
    public void ClearLetterFilter()
    {
        SetLetterFilter("");
    }

    /// <summary>
    ///     Feeling Lucky (WPF ShowSystemFeelingLuckyClickAsync parity): resets every view
    ///     filter, forces the Show Games setting back to "ShowAll" (so games without cover
    ///     art can be picked too), then picks ONE random game from the FULL library of the
    ///     currently selected system and replaces the displayed list with it.
    ///     Returns the picked game, or null when the system has no games.
    /// </summary>
    public async Task<GameCardViewModel?> PickRandomGameAsync()
    {
        var systems = string.IsNullOrEmpty(SelectedSystem)
            ? []
            : _allSystems.Where(s => string.Equals(s.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase))
                .ToList();
        if (systems.Count == 0) return null;

        _logger.Debug("Picking a random game from {System}", SelectedSystem);

        // Reset every active filter (letter / search / favorites / RetroAchievements)
        // before the first await: an already-pending debounced search could otherwise
        // complete while ShowGames is being saved and supersede the random pick.
        CancelPendingSearch();
        IsShowingFavorites = false;
        IsShowingRetroAchievements = false;
        LetterFilter = "";
        _suppressSearchReload = true;
        try
        {
            SearchText = "";
        }
        finally
        {
            _suppressSearchReload = false;
        }

        // Force the Show Games filter to ShowAll and persist it (WPF parity)
        if (!string.Equals(_settings.ShowGames, "ShowAll", StringComparison.OrdinalIgnoreCase))
        {
            _settings.ShowGames = "ShowAll";
            await _settings.SaveAsync();
            ShowGamesFilterChanged?.Invoke();
        }

        var load = _viewLoad.Begin(_localization.GetString("LoadingGames", "Loading Games..."),
            ClearGameViewBeforeLoad);
        try
        {
            // Full library scan for the selected system - ignores letter/search/
            // cover-image filters exactly like the WPF RANDOM_SELECTION mode.
            var pool = await Task.Run(() => ScanGames(systems, load.Token), load.Token);

            if (!load.IsCurrent) return null; // superseded by a newer view load

            GameCardViewModel? picked = null;
            if (pool.Count > 0)
            {
                picked = pool[Random.Shared.Next(pool.Count)];
                picked.IsFavorite = _favoritesManager.IsFavorite(picked.FilePath, picked.SystemName);

                var historyLookup = _playHistoryManager.GetHistoryLookup();
                if (historyLookup.TryGetValue((picked.FilePath, picked.SystemName), out var history))
                {
                    picked.PlayCount = history.TimesPlayed;
                    picked.LastPlayed = history.LastPlayDate;
                }
            }

            // Replace the whole visible list with the single picked game (an empty
            // pool renders the inline no-games state, like the WPF app). Route through
            // ShowGames so the system information panel is replaced by the picked card
            // (the panel is opaque and covers the game browser while visible).
            ShowGames(picked is null ? [] : [picked]);

            if (picked != null)
            {
                _logger.Debug("Random game selected: {Game}", picked.DisplayTitle);
                StatusText = string.Format(
                    _localization.GetString("Pickedarandomgame", "Picked a random game: {0}"), picked.DisplayTitle);
            }
            else
            {
                StatusText = _localization.GetString("Nogamesfoundfortherandomselection",
                    "No games found for the random selection.");
            }

            return picked;
        }
        catch (OperationCanceledException) when (load.Token.IsCancellationRequested)
        {
            return null; // superseded by a newer view load
        }
        finally
        {
            load.Complete();
        }
    }

    /// <summary>
    ///     Toggles the MAME sort order between file name and machine description
    ///     (WPF sort-order toggle), then re-sorts the current view.
    /// </summary>
    public void ToggleMameSortOrder()
    {
        var newOrder = string.Equals(_mameSortOrder, "FileName", StringComparison.Ordinal)
            ? "MachineDescription"
            : "FileName";
        SetMameSortOrder(newOrder);
    }

    /// <summary>
    ///     Sets the MAME sort order explicitly (used by the UI reset host) and re-sorts the current view.
    /// </summary>
    public void SetMameSortOrder(string sortOrder)
    {
        _mameSortOrder = sortOrder;
        _currentBaseGames = SortByMameOrder(_currentBaseGames);
        ReapplyLetterFilterAndPagination();
        StatusText = string.Equals(_mameSortOrder, "MachineDescription", StringComparison.Ordinal)
            ? _localization.GetString("Sortedbymachinedescription", "Sorted by machine description")
            : _localization.GetString("Sortedbyfilename", "Sorted by file name");
    }

    /// <summary>
    ///     Sorts the given game list by the current <see cref="_mameSortOrder" />.
    ///     Delegates to <see cref="AvaloniaGameFilterService.SortByMameOrder" />.
    /// </summary>
    private List<GameCardViewModel> SortByMameOrder(List<GameCardViewModel> games)
    {
        return _gameFilter.SortByMameOrder(games, _mameSortOrder);
    }

    /// <summary>
    ///     Increases the thumbnail/card width by one zoom step (saves the preference).
    /// </summary>
    public void ZoomIn()
    {
        AdjustZoomStep(1);
    }

    /// <summary>
    ///     Decreases the thumbnail/card width by one zoom step (saves the preference).
    /// </summary>
    public void ZoomOut()
    {
        AdjustZoomStep(-1);
    }

    private void AdjustZoomStep(int direction)
    {
        // Step from the menu-grid size so the result always matches a Button Size option
        // (WPF HandleZoomInAsync/HandleZoomOutAsync parity; an off-grid current size would
        // otherwise drift away from every menu entry).
        var newSize = SnapThumbnailSize((int)CardWidth + (direction * ZoomStep));
        if (newSize == (int)CardWidth && newSize == _settings.ThumbnailSize) return;

        ApplyButtonSize(newSize);
        StatusText = direction > 0
            ? $"{_localization.GetString("ZoomingIn", "Zooming in...")} {newSize}{_localization.GetString("Px", "px")}"
            : $"{_localization.GetString("ZoomingOut", "Zooming out...")} {newSize}{_localization.GetString("Px", "px")}";
    }

    /// <summary>
    ///     Snaps a requested thumbnail size to the Button Size menu's 50-px option grid and
    ///     clamps it to the 50..800 range. The settings whitelist only accepts the menu
    ///     values, so an off-grid size (e.g. straight from a slider drag) would silently
    ///     reset to the default on the next launch (WPF HandleButtonSizeAsync parity).
    /// </summary>
    public static int SnapThumbnailSize(int requestedSize)
    {
        return Math.Clamp(
            (int)Math.Round(requestedSize / (double)ZoomStep, MidpointRounding.AwayFromZero) * ZoomStep,
            MinThumbnailSize, MaxThumbnailSize);
    }

    /// <summary>
    ///     Applies a button size from any UI path (Button Size menu, card-size slider, zoom
    ///     buttons, Ctrl+wheel): snaps it to the menu grid, updates the card width and
    ///     persists the preference. Returns the applied size so callers can sync the menu
    ///     check mark and the slider handle (WPF HandleButtonSizeAsync parity).
    /// </summary>
    public int ApplyButtonSize(int requestedSize)
    {
        var size = SnapThumbnailSize(requestedSize);
        if (size == (int)CardWidth && size == _settings.ThumbnailSize) return size;

        CardWidth = size;
        _settings.ThumbnailSize = size;
        _ = _settings.SaveAsync();
        _logger.Debug("Button size applied: {Size}", size);
        StatusText = $"{_localization.GetString("AdjustingButtonSize", "Adjusting button size...")} " +
                     $"{size}{_localization.GetString("Px", "px")}";

        return size;
    }

    /// <summary>
    ///     Reloads the current view (search / favorites / selected system / all games)
    ///     after the game file watcher detects changes on disk. Keeps the user where
    ///     they were instead of resetting to the All Games view.
    /// </summary>
    public async Task RefreshCurrentViewAsync()
    {
        _logger.Debug("Refreshing the current view");

        // WPF parity: a watcher reload preserves the current page (the WPF reload path
        // never resets pagination; ApplyPagination clamps the page when the list shrank).
        // The flag is threaded through the call explicitly: a concurrent user navigation
        // starting while this refresh awaits must not consume it.
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            await ExecuteSearchAsync(SearchText, preservePagination: true);
            return;
        }

        if (IsShowingRetroAchievements)
        {
            await RefreshRetroAchievementsViewAsync(preservePagination: true);
            return;
        }

        if (IsShowingFavorites)
        {
            if (_favoritesScopeIsSystem)
                await NavigateToSelectedSystemFavoritesCoreAsync(preservePagination: true);
            else
                await NavigateToFavoritesCoreAsync(preservePagination: true);
            return;
        }

        if (!string.IsNullOrEmpty(SelectedSystem))
        {
            await NavigateToSystemCoreAsync(SelectedSystem, preservePagination: true);
            return;
        }

        await LoadAllGamesAsync(preservePagination: true);
    }

    /// <summary>
    ///     Requests a toast notification (surfaced by the main window). Raised on the
    ///     UI thread so subscribers can touch UI directly.
    /// </summary>
#pragma warning disable MA0046
    public event Action<string, string>? ToastRequested;
#pragma warning restore MA0046

    /// <summary>
    ///     Loads all games asynchronously. Called once after the main window loads.
    ///     Heavy work (file enumeration + cover checks) runs on the thread pool;
    ///     UI-bound properties are updated on the captured UI context.
    /// </summary>
    public async Task InitializeAsync(bool includeGameCounts = true)
    {
        SetLoadingState(true, _localization.GetString("Loadingsystems", "Loading systems..."));
        try
        {
            _logger.Debug("Initializing game library");

            // Reconcile favorites against the current system configuration (mirrors the WPF app):
            // entries whose system no longer exists (renamed without migration, or deleted)
            // are dropped so they never linger in the favorites filter.
            // Only reconcile when systems are actually loaded: an empty list must never be
            // interpreted as "every favorite belongs to a missing system" (which would wipe them).
            var validSystemNames = _allSystems.ConvertAll(static s => s.SystemName);
            if (validSystemNames.Count != 0)
            {
                var removedCount = await _favoritesManager.RemoveFavoritesForMissingSystemsAsync(validSystemNames);
                if (removedCount > 0)
                    _logger.Debug("Removed {Count} favorite(s) for missing systems", removedCount);
            }

            // WPF parity: do not build the full cross-system game list at startup.
            // The window opens on the system-selection screen; per-system scanning
            // happens only when a system (or All Games) is selected by the user.
            // The system list itself comes from the (cached) unified database and is
            // cheap; scanning every ROM folder for the count badges is not. Callers that
            // show the system-selection grid first pass includeGameCounts: false and
            // refresh the counts in the background once the grid is visible.
            var systems = await Task.Run(() => _systemManager.LoadSystems());

            _allSystems = systems;
            if (includeGameCounts)
                SystemGameCounts = await Task.Run(() => ComputeSystemCounts(systems));
            _logger.Information("Game library initialized: {SystemCount} system(s)", systems.Count);
            IsShowingFavorites = false;
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            SelectedSystem = "";
            LetterFilter = "";
            _currentBaseGames = [];
            _currentAllGames = [];
            ShowGames([]);
            StatusText = _localization.GetString("Status.AllGames", "All Games");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to initialize game library");
            StatusText = _localization.GetString("Errorloadinggames", "Error loading games");
        }
        finally
        {
            SetLoadingState(false);
        }
    }

    /// <summary>
    ///     Computes the per-system game counts (a disk scan of every system's folders)
    ///     and stores them for the sidebar badges. Called after the system-selection
    ///     grid is already visible so startup never waits for a full library scan
    ///     (WPF shows the grid first and scans only when a system is opened).
    /// </summary>
    public async Task RefreshSystemCountsAsync()
    {
        if (_allSystems.Count == 0) return;

        var systems = _allSystems;
        try
        {
            SystemGameCounts = await Task.Run(() => ComputeSystemCounts(systems));
            _logger.Debug("System game counts refreshed for {SystemCount} system(s)", systems.Count);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh system game counts");
        }
    }

    [RelayCommand]
    private void ToggleView()
    {
        IsGridView = !IsGridView;
    }

    /// <summary>
    ///     Scans ROM folders for games and returns card ViewModels with cover art resolved
    ///     from each system's image folder. Folder paths are resolved (%BASEFOLDER% / relative) first.
    ///     File enumeration goes through the loading orchestrator, which caches the file
    ///     list per system so repeat navigation does not re-enumerate the disk.
    /// </summary>
    private List<GameCardViewModel> ScanGames(List<SystemManagerConfig> systems,
        CancellationToken cancellationToken = default)
    {
        return _gameCards.BuildGameCards(systems, SelectedSystem, IsMixedView, _mameSortOrder,
            cancellationToken);
    }

    /// <summary>
    ///     Resolves the name used for cover lookup, MAME lookup and the card caption for a
    ///     GroupByFolder entry. Folder entries are recognized from the configured search
    ///     extensions instead of a per-game <see cref="System.IO.Directory.Exists(string)" />
    ///     probe, which is slow on external/network drives with tens of thousands of games.
    /// </summary>
    /// <param name="file">The cached game file or folder entry.</param>
    /// <param name="searchExtensions">The normalized extensions, or null when grouping is off.</param>
    /// <returns>The file name without its extension, or the folder name.</returns>
    internal static string GetGameFileName(string file, HashSet<string>? searchExtensions)
    {
        return GameCardLibraryService.GetGameFileName(file, searchExtensions);
    }

    /// <summary>
    ///     Applies the Filename Preferences setting (Original / CleanUp / NoFilename)
    ///     to a game's display name, mirroring the WPF game button titles.
    /// </summary>
    private string GetDisplayTitle(string fileNameWithoutExtension)
    {
        return _gameCards.GetDisplayTitle(fileNameWithoutExtension);
    }

    /// <summary>
    ///     Invalidates the cached file list for one system (called when the game file
    ///     watcher detects changes on disk, so the next scan picks them up).
    /// </summary>
    /// <param name="systemName">The affected system name.</param>
    public void InvalidateGameFileCacheForSystem(string systemName)
    {
        _loadingOrchestrator.InvalidateSystem(systemName);

        // Cover indexes are validated against the folder timestamp on every lookup, but drop
        // them explicitly too so a watcher-triggered refresh always sees newly added covers.
        _findCoverImage.InvalidateCache();
    }

    /// <summary>
    ///     Invalidates all cached file lists (called when the system configuration
    ///     changes, e.g. after adding a system in Easy Mode).
    /// </summary>
    public void InvalidateAllGameFileCaches()
    {
        _loadingOrchestrator.InvalidateAll();
        _findCoverImage.InvalidateCache();
        CoverImageLoader.ClearCache();
    }

    /// <summary>
    ///     Drops the cached cover-folder indexes (called after a cover download/delete so the
    ///     next scan resolves covers from the current folder contents).
    /// </summary>
    public void InvalidateCoverCache()
    {
        _findCoverImage.InvalidateCache();

        // The folder index alone is not enough: CoverImageLoader caches decoded bitmaps by
        // path, so a cover replaced under the same file name kept rendering the old image
        // until restart. Dropping the decoded cache makes the next load read from disk.
        CoverImageLoader.ClearCache();
    }

    private async Task LoadAllGamesAsync(bool preservePagination = false)
    {
        try
        {
            IsShowingFavorites = false;
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            SelectedSystem = "";
            LetterFilter = "";
            // No system is selected in the mixed view, so the status-bar info button
            // must not open a previous system's configuration summary.
            SystemInfoLines = [];
            _allSystems = _systemManager.LoadSystems();

            var games = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                ct =>
                {
                    // Per-system counts share the file-list cache with the scan below.
                    SystemGameCounts = ComputeSystemCounts(_allSystems, ct);
                    var scanned = ScanGames(_allSystems, ct);
                    ApplyFavoritesAndHistory(scanned);
                    return scanned;
                },
                clearBeforeLoad: !preservePagination);

            if (games is null) return; // superseded by a newer view load

            ShowGames(games, preservePagination);
            StatusText = _localization.GetString("Status.AllGames", "All Games");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load all games");
            StatusText = _localization.GetString("Errorloadinggames", "Error loading games");
        }
    }

    private void ApplyFavoritesAndHistory(List<GameCardViewModel> games)
    {
        _gameCards.ApplyFavoritesAndHistory(games);
    }

    partial void OnGamesChanged(ObservableCollection<GameCardViewModel> value)
    {
        UpdateGameCount(value.Count);
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    ///     Computes per-system game counts via the loading orchestrator (cached file lists).
    ///     Pure computation — safe on any thread.
    /// </summary>
    private Dictionary<string, int> ComputeSystemCounts(List<SystemManagerConfig> systems,
        CancellationToken cancellationToken = default)
    {
        return _loadingOrchestrator.ComputeSystemCounts(systems, cancellationToken);
    }

    private void UpdateGameCount(int? count = null)
    {
        var c = count ?? Games.Count;
        GameCountText = string.Format(CultureInfo.InvariantCulture,
            _localization.GetString("Status.Games", "{0} game(s)"), c);
    }
}
