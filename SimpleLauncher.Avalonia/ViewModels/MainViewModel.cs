using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.LoadingOverlay;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SearchOrchestrator;
using SimpleLauncher.Avalonia.Services.SystemManager;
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
    private readonly LauncherService _launcher;
    private readonly Lock _launchGate = new();
    private readonly HashSet<string> _launchingGames = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal);
    private readonly AvaloniaGameFileLoadingOrchestrator _loadingOrchestrator;
    private readonly AvaloniaLoadingOverlayService _loadingOverlay;
    private readonly LocalizationService _localization;
    private readonly IMameDataService _mameData;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly IPaginationService _pagination;
    private readonly PlayHistoryManager _playHistoryManager;
    private readonly IRetroAchievementsHashScanner _raHashScanner;
    private readonly IRetroAchievementsHashStore _raHashStore;
    private readonly RetroAchievementsManager _raManager;
    private readonly IRetroAchievementsSystemMatcher? _raSystemMatcher;
    private readonly SettingsManagerService _settings;
    private readonly ISystemImageResolverService? _systemImageResolver;
    private readonly SystemManagerService _systemManager;
    private readonly IWindowContext _windowContext;
    private List<SystemManagerConfig> _allSystems;

    // Incremented by every view load (navigation / search / reload / random pick). An
    // async load whose generation changed while it was scanning was superseded by a
    // newer request and must not overwrite the current view.
    private int _viewGeneration;

    // True when the Favorites view was opened for the selected system (not the global
    // Favorites view). RefreshCurrentViewAsync uses it to keep the same scope.
    private bool _favoritesScopeIsSystem;

    // View loads own at most one loading-overlay reference. When a newer view load
    // supersedes an older scan, the older count is released immediately instead of
    // waiting for the (uncancellable) scan to finish - otherwise the overlay can stay
    // on screen after the newer view has already rendered.
    private readonly Lock _viewLoadOverlayLock = new();
    private int _viewLoadOverlayCount;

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
        IMessageBoxLibraryService messageBox,
        IMameDataService mameData,
        AvaloniaGameFilterService gameFilter,
        AvaloniaLoadingOverlayService loadingOverlay,
        LocalizationService localization,
        ILogger logger,
        IWindowContext windowContext,
        ISystemImageResolverService? systemImageResolver = null,
        IRetroAchievementsSystemMatcher? raSystemMatcher = null,
        SystemArtRatioService? artRatioService = null)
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
        _raHashStore = raHashStore;
        _raManager = raManager;
        _raSystemMatcher = raSystemMatcher;
        _messageBox = messageBox;
        _mameData = mameData;
        _gameFilter = gameFilter;
        _loadingOverlay = loadingOverlay;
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
    ///     the disk scan, not just the UI update). Returns null when a newer view load
    ///     superseded this one while it was scanning - callers must not apply the result.
    /// </summary>
    /// <param name="loadingMessage">The message shown on the loading overlay.</param>
    /// <param name="load">The background work producing the view data.</param>
    /// <param name="clearBeforeLoad">
    ///     True for user-initiated view changes: the old grid is emptied immediately so
    ///     it cannot show through the translucent overlay. False for the file-watcher
    ///     refresh, which updates the current view in place.
    /// </param>
    private async Task<T?> RunViewLoadAsync<T>(string loadingMessage, Func<T> load,
        bool clearBeforeLoad = true) where T : class
    {
        var generation = ++_viewGeneration;
        if (clearBeforeLoad) ClearGameViewBeforeLoad();

        lock (_viewLoadOverlayLock)
        {
            // A superseded scan cannot be cancelled (Task.Run is already enumerating the
            // filesystem), so release its overlay reference now. The newer load then owns
            // the single current reference.
            ReleaseSupersededViewLoadOverlayLocked();
            _viewLoadOverlayCount = 1;
            SetLoadingState(true, loadingMessage);
        }

        try
        {
            var result = await Task.Run(load);
            return generation == _viewGeneration ? result : null;
        }
        finally
        {
            lock (_viewLoadOverlayLock)
            {
                // Only the current view load owns the overlay reference; superseded
                // loads were already released by the newer load's start.
                if (generation == _viewGeneration)
                {
                    _viewLoadOverlayCount = 0;
                    SetLoadingState(false);
                }
            }
        }
    }

    /// <summary>
    ///     Releases the overlay reference owned by a superseded view load. Random selection and
    ///     the RetroAchievements filter also advance the view generation; without this they
    ///     could strand the previous scan's reference and leave the overlay visible.
    /// </summary>
    private void ReleaseSupersededViewLoadOverlay()
    {
        lock (_viewLoadOverlayLock)
        {
            ReleaseSupersededViewLoadOverlayLocked();
        }
    }

    private void ReleaseSupersededViewLoadOverlayLocked()
    {
        var superseded = _viewLoadOverlayCount;
        _viewLoadOverlayCount = 0;
        for (var index = 0; index < superseded; index++) SetLoadingState(false);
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
                () =>
                {
                    var scanned = ScanGames(systems);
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
    ///     Clears the search query without triggering a search reload (the letter buttons
    ///     replace the search view with the full library of the current context).
    /// </summary>
    public void ClearSearchTextSilently()
    {
        // Cancel even when the text is already empty: a debounce can still be pending from
        // an earlier keystroke and would otherwise run the search a few milliseconds later.
        CancelPendingSearch();

        if (string.IsNullOrEmpty(SearchText)) return;

        _suppressSearchReload = true;
        try
        {
            SearchText = "";
        }
        finally
        {
            _suppressSearchReload = false;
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

        // Force the Show Games filter to ShowAll and persist it (WPF parity)
        if (!string.Equals(_settings.ShowGames, "ShowAll", StringComparison.OrdinalIgnoreCase))
        {
            _settings.ShowGames = "ShowAll";
            await _settings.SaveAsync();
            ShowGamesFilterChanged?.Invoke();
        }

        // Reset every active filter (letter / search / favorites / RetroAchievements)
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

        var generation = ++_viewGeneration;
        ClearGameViewBeforeLoad();
        lock (_viewLoadOverlayLock)
        {
            ReleaseSupersededViewLoadOverlayLocked();
            _viewLoadOverlayCount = 1;
            SetLoadingState(true, _localization.GetString("LoadingGames", "Loading Games..."));
        }
        try
        {
            // Full library scan for the selected system - ignores letter/search/
            // cover-image filters exactly like the WPF RANDOM_SELECTION mode
            var pool = await Task.Run(() => ScanGames(systems));

            if (generation != _viewGeneration) return null; // superseded by a newer view load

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
        finally
        {
            lock (_viewLoadOverlayLock)
            {
                // Only the current random pick owns the overlay reference; a newer view load
                // already released a superseded pick when it started.
                if (generation == _viewGeneration)
                {
                    _viewLoadOverlayCount = 0;
                    SetLoadingState(false);
                }
            }
        }
    }

    /// <summary>
    ///     Cancels a pending debounced search (if any) so a queued reload cannot
    ///     overwrite the random-pick result.
    /// </summary>
    private void CancelPendingSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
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

    // ---- RetroAchievements Filter ----

    /// <summary>
    ///     Filters the game list to show only games that have RetroAchievements support
    ///     (same hash-based flow as the WPF app): when no hash scan exists for the selected
    ///     system, the user is prompted to run one in the background first. With no system
    ///     selected, every system is filtered using its stored hash scan.
    /// </summary>
    [RelayCommand]
    private async Task ShowGamesWithRetroAchievementsAsync()
    {
        try
        {
            _logger.Debug("Filtering games with RetroAchievements");

            // Prevent parallel hash calculations (they would spawn many CLI processes at once)
            if (_raHashScanner.IsScanning)
            {
                ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                    _localization.GetString("RaHashCalculationInProgress",
                        "A RetroAchievements hash calculation is already in progress. Please wait for it to finish before trying again."));
                return;
            }

            // No system selected: best-effort filter across all systems using the
            // stored hash scans (systems without a scan simply contribute nothing).
            if (string.IsNullOrEmpty(SelectedSystem))
            {
                await ShowRetroAchievementsGamesAsync(_allSystems);
                return;
            }

            var system = _systemManager.GetSystem(SelectedSystem);
            if (system == null) return;

            // If no valid hash scan result exists yet (missing or produced by older
            // hash logic), ask the user to scan the game path first.
            // IsScanUpToDate performs synchronous file I/O + JSON deserialization, so it
            // runs on a worker thread to keep the UI responsive for large libraries.
            var isScanUpToDate = await Task.Run(() => _raHashScanner.IsScanUpToDate(system.SystemName));
            if (!isScanUpToDate)
            {
                if (!_raHashScanner.IsSystemScannable(system.SystemName))
                {
                    ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                        $"{system.SystemName} {_localization.GetString("RaHashSystemNotSupported", "is not supported for RetroAchievements hashing.")}");
                    return;
                }

                var result = await _messageBox.ScanGamePathForRetroAchievementsMessageBoxAsync();
                if (result != MessageBoxResult.Yes)
                {
                    // User cancelled: do not filter the list of games
                    return;
                }

                // Non-blocking notification: the app stays fully responsive while
                // the hash calculation runs in the background
                _ = _raHashScanner.ScanSystemAsync(
                    system.SystemName,
                    system.SystemFolders,
                    system.FileFormatsToSearch,
                    system.FileFormatsToLaunch,
                    system.DisableRecursiveSearch,
                    system.GroupByFolder,
                    OnHashScanCompleted);

                ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                    _localization.GetString("RaHashScanInBackgroundMessage",
                        "The hash calculation will happen in the background. You can click the filter button again later to see if the hashing is complete."));
                return;
            }

            await ShowRetroAchievementsGamesAsync([system]);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error showing games with RetroAchievements");
            StatusText = _localization.GetString("Errorfilteringgames", "Error filtering games");
        }
    }

    /// <summary>
    ///     Re-applies the RetroAchievements filter to the current view without prompting
    ///     for a scan (called after the game file watcher detects changes on disk).
    /// </summary>
    private async Task RefreshRetroAchievementsViewAsync(bool preservePagination = false)
    {
        try
        {
            var systems = string.IsNullOrEmpty(SelectedSystem)
                ? _allSystems
                : _allSystems
                    .Where(s => string.Equals(s.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            await ShowRetroAchievementsGamesAsync(systems, preservePagination);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error refreshing the RetroAchievements filter");
        }
    }

    /// <summary>
    ///     Filters the given systems' games to those whose file hash exists in the local
    ///     RetroAchievements hash scan AND resolves to a known RA game (the exact same
    ///     hash-based matching used by the WPF app).
    /// </summary>
    private async Task ShowRetroAchievementsGamesAsync(List<SystemManagerConfig> systems,
        bool preservePagination = false)
    {
        var generation = ++_viewGeneration;
        ReleaseSupersededViewLoadOverlay();
        // One system → use its per-system box-art ratio; several systems → the uniform
        // mixed-view ratio (matches the virtualizing panel's ItemSize).
        IsMixedView = systems.Count != 1 || string.IsNullOrEmpty(SelectedSystem);
        if (!preservePagination) ClearGameViewBeforeLoad();
        var (matched, total) = await Task.Run(() =>
        {
            var allGames = ScanGames(systems);
            ApplyFavoritesAndHistory(allGames);

            // Hash-based matching: only games whose file hash exists in the local
            // RetroAchievements hash scan AND resolves to a known RA game are kept.
            var systemHashesCache = new Dictionary<string, RaSystemHashes?>(StringComparer.OrdinalIgnoreCase);
            var matched = allGames.Where(game =>
            {
                if (!systemHashesCache.TryGetValue(game.SystemName, out var systemHashes))
                {
                    systemHashes = _raHashStore.LoadSystemHashes(game.SystemName);
                    systemHashesCache[game.SystemName] = systemHashes;
                }

                if (systemHashes == null || systemHashes.Hashes.Count == 0) return false;

                return systemHashes.Hashes.TryGetValue(game.FilePath, out var hash) &&
                       !string.IsNullOrEmpty(hash) &&
                       _raManager.GetGameInfoByHash(hash) != null;
            }).ToList();

            return (matched, allGames.Count);
        });

        if (generation != _viewGeneration) return; // superseded by a newer view load

        _logger.Debug("RetroAchievements filter matched {MatchedCount} of {TotalCount} game(s)", matched.Count, total);

        IsShowingRetroAchievements = true;
        LetterFilter = "";
        ShowGames(matched, preservePagination);
        var raMatchTemplate =
            _localization.GetString("OfgameswithRetroAchievements", "{0} of {1} games with RetroAchievements");
        StatusText = string.Format(CultureInfo.InvariantCulture, raMatchTemplate, matched.Count, total);
    }

    /// <summary>
    ///     Shows a completion toast after a system hash scan finishes. Runs on a
    ///     background thread, so the toast is marshaled to the UI thread.
    /// </summary>
    private void OnHashScanCompleted(string systemName)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _logger.Information("RetroAchievements hash calculation completed for {System}", systemName);
            var raCompleteTemplate = _localization.GetString("RaHashCalculationComplete",
                "RetroAchievements hash calculation is complete for {0}.");
            ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                string.Format(raCompleteTemplate, systemName));
        });
    }

    /// <summary>
    ///     Rescans the game folders of the selected system and recalculates its
    ///     RetroAchievements hashes in the background (unchanged files are skipped
    ///     by the scanner).
    /// </summary>
    public Task RescanRetroAchievementsForSelectedSystemAsync()
    {
        try
        {
            try
            {
                _logger.Debug("Rescanning RetroAchievements hashes for the selected system");

                if (string.IsNullOrEmpty(SelectedSystem))
                {
                    ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                        _localization.GetString("RaHashNoSystemSelected",
                            "Please select a system before rescanning RetroAchievements hashes."));
                    return Task.CompletedTask;
                }

                if (_raHashScanner.IsScanning)
                {
                    ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                        _localization.GetString("RaHashCalculationInProgress",
                            "A RetroAchievements hash calculation is already in progress. Please wait for it to finish before trying again."));
                    return Task.CompletedTask;
                }

                var system = _systemManager.GetSystem(SelectedSystem);
                if (system == null) return Task.CompletedTask;

                if (!_raHashScanner.IsSystemScannable(system.SystemName))
                {
                    ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                        $"{system.SystemName} {_localization.GetString("RaHashSystemNotSupported", "is not supported for RetroAchievements hashing.")}");
                    return Task.CompletedTask;
                }

                StatusText = _localization.GetString("CalculatingRetroAchievementsHashes",
                    "Calculating RetroAchievements hashes...");

                _ = _raHashScanner.ScanSystemAsync(
                    system.SystemName,
                    system.SystemFolders,
                    system.FileFormatsToSearch,
                    system.FileFormatsToLaunch,
                    system.DisableRecursiveSearch,
                    system.GroupByFolder,
                    OnHashScanCompleted,
                    force: true);

                // Non-blocking notification: the app stays fully responsive while
                // the hash calculation runs in the background
                ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                    _localization.GetString("RaHashScanInBackgroundMessage",
                        "The hash calculation will happen in the background. You can click the filter button again later to see if the hashing is complete."));
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error rescanning RetroAchievements for the selected system");
            }

            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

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

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearchReload) return;

        _ = DebounceSearchAsync(value);
    }

    private async Task DebounceSearchAsync(string query)
    {
        try
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            try
            {
                await Task.Delay(180, token);
                if (token.IsCancellationRequested) return;

                if (string.IsNullOrWhiteSpace(query))
                {
                    // Clearing the box returns to the current context. Do not call
                    // LoadAllGamesAsync here when a system is selected: it clears
                    // SelectedSystem, and the next search would then fail validation
                    // with "select a system before searching".
                    if (!string.IsNullOrEmpty(SelectedSystem))
                        await NavigateToSystemCoreAsync(SelectedSystem, preservePagination: false);
                    else
                        await LoadAllGamesAsync();
                }
                else
                {
                    await ExecuteSearchAsync(query);
                }
            }
            catch (TaskCanceledException)
            {
                _logger.Debug("Search debounce cancelled by newer input");
            }
        }
        catch (Exception ex)
        {
            // async Task: exceptions never escape to the process — they are
            // observed by the awaiting fire-and-forget discard
            _logger.Error(ex, "Search debounce error");
        }
    }

    private async Task ExecuteSearchAsync(string query, bool preservePagination = false)
    {
        _logger.Debug("Executing search for query '{Query}'", query);

        // WPF SearchOrchestrator parity: require a selected system AND a non-blank
        // query, and clear prior search results so stale results never persist.
        var validation = AvaloniaSearchOrchestratorService.ValidateAndPrepare(query, SelectedSystem);
        if (!validation.IsValid)
        {
            _logger.Debug("Search validation failed for query '{Query}' (system selected: {HasSystem})", query,
                !string.IsNullOrEmpty(SelectedSystem));

            // WPF parity: only show the warning. The current system/view stays on screen;
            // clearing Games here left the user with an empty grid until a manual reload.

            // Show the appropriate warning dialog (WPF parity)
            if (string.IsNullOrEmpty(SelectedSystem))
            {
                StatusText = _localization.GetString("Selectasystembeforesearching",
                    "Select a system before searching.");
                if (_messageBox != null)
                    await _messageBox.SelectSystemBeforeSearchMessageBoxAsync();
            }
            else
            {
                StatusText = _localization.GetString("Enterasearchquery", "Enter a search query.");
                if (_messageBox != null)
                    await _messageBox.EnterSearchQueryMessageBoxAsync();
            }

            return;
        }

        IsShowingRetroAchievements = false;
        IsMixedView = false; // search is validated to run against the selected system
        LetterFilter = "";

        // WPF parity: the main search applies to the selected system, not to every
        // configured system. Prefer the live system-manager configuration so a system
        // edited after the navigation snapshot is searched with its current folders.
        var systems = new List<SystemManagerConfig>();
        var currentSystem = _systemManager.GetSystem(SelectedSystem);
        if (currentSystem is not null)
        {
            systems.Add(currentSystem);
        }
        else
        {
            systems.AddRange(_allSystems.Where(s =>
                string.Equals(s.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase)));
        }

        var results = await RunViewLoadAsync(
            _localization.GetString("Searchingpleasewait", "Searching, please wait..."),
            () =>
            {
                var allGames = ScanGames(systems);
                var filtered = AvaloniaGameFilterService.FilterBySearchQuery(allGames, validation.ValidatedQuery);
                ApplyFavoritesAndHistory(filtered);
                return filtered;
            },
            clearBeforeLoad: !preservePagination);

        if (results is null) return; // superseded by a newer view load

        ShowGames(results, preservePagination);
        var searchResultsTemplate = _localization.GetString("Status.SearchResults", "{0} result(s) for \"{1}\"");
        StatusText = string.Format(CultureInfo.InvariantCulture, searchResultsTemplate, results.Count,
            validation.ValidatedQuery);
    }

    /// <summary>
    ///     Executes a search immediately (the Search button and Enter key), bypassing the
    ///     text-change debounce. Assigning <see cref="SearchText" /> alone does not fire a
    ///     reload when the query is unchanged, which made the button a no-op after a
    ///     debounce cancellation.
    /// </summary>
    public async Task SearchAsync(string? query)
    {
        var value = query ?? "";
        CancelPendingSearch();

        // Set the VM value without scheduling the debounced search we are about to run.
        _suppressSearchReload = true;
        try
        {
            SearchText = value;
        }
        finally
        {
            _suppressSearchReload = false;
        }

        await ExecuteSearchAsync(value);
    }

    [RelayCommand]
    private Task NavigateToSystemAsync(string systemName)
    {
        return NavigateToSystemCoreAsync(systemName, preservePagination: false);
    }

    private async Task NavigateToSystemCoreAsync(string systemName, bool preservePagination)
    {
        try
        {
            _logger.Debug("Navigating to system {System}", systemName);
            SelectedSystem = systemName;
            IsMixedView = string.IsNullOrEmpty(systemName);
            IsShowingRetroAchievements = false;
            // A watcher/cover refresh keeps the active letter filter and page; only a
            // user-initiated navigation starts from the full unfiltered list.
            if (!preservePagination) LetterFilter = "";

            var systems = string.IsNullOrEmpty(systemName)
                ? _allSystems
                : _allSystems.Where(s => string.Equals(s.SystemName, systemName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

            // Always prefer the configuration from the system manager: the snapshot may
            // still predate an edit that is being applied asynchronously (the user can
            // click a system card while the post-edit reload is still scanning). Using
            // the stale snapshot would enumerate the system's old folders and cache
            // them under the same system name.
            if (!string.IsNullOrEmpty(systemName))
            {
                var current = _systemManager.GetSystem(systemName);
                if (current is not null) systems = [current];
            }

            var games = await RunViewLoadAsync(
                _localization.GetString("LoadingSystem", "Loading system..."),
                () =>
                {
                    var scanned = ScanGames(systems);
                    ApplyFavoritesAndHistory(scanned);
                    return scanned;
                },
                clearBeforeLoad: !preservePagination);

            if (games is null) return; // superseded by a newer view load

            ShowGames(games, preservePagination);
            StatusText = string.IsNullOrEmpty(systemName)
                ? _localization.GetString("Status.AllGames", "All Games")
                : systemName;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to system {System}", systemName);
            StatusText = _localization.GetString("Errorloadinggames", "Error loading games");
        }
    }

    [RelayCommand]
    private async Task NavigateToAllGamesAsync()
    {
        try
        {
            _logger.Debug("Navigating to All Games");
            await LoadAllGamesAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to All Games");
            StatusText = _localization.GetString("Errorloadinggames", "Error loading games");
        }
    }

    [RelayCommand]
    private Task NavigateToFavoritesAsync()
    {
        return NavigateToFavoritesCoreAsync(preservePagination: false);
    }

    private async Task NavigateToFavoritesCoreAsync(bool preservePagination)
    {
        try
        {
            _logger.Debug("Navigating to Favorites");
            IsShowingFavorites = true;
            IsShowingRetroAchievements = false;
            _favoritesScopeIsSystem = false;
            // Global favorites span every system: use the mixed-view ratio so the card height
            // matches the virtualizing panel's uniform item size.
            IsMixedView = true;
            LetterFilter = "";

            // Force the Show Games filter to ShowAll and persist it (WPF parity)
            // Favorites might not have covers, so we need to show all games
            if (!string.Equals(_settings.ShowGames, "ShowAll", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShowGames = "ShowAll";
                _ = _settings.SaveAsync();
                ShowGamesFilterChanged?.Invoke();
            }

            var favorites = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                () =>
                {
                    var allGames = ScanGames(_allSystems);
                    ApplyFavoritesAndHistory(allGames);
                    return allGames.Where(g => g.IsFavorite).ToList();
                },
                clearBeforeLoad: !preservePagination);

            if (favorites is null) return; // superseded by a newer view load

            ShowGames(favorites, preservePagination);
            StatusText = _localization.GetString("Status.Favorites", "Favorites");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to Favorites");
            StatusText = _localization.GetString("Errorloadingfavorites", "Error loading favorites");
        }
    }

    /// <summary>
    ///     WPF SelectedSystemFavoriteButton parity: shows only the favorites
    ///     for the currently selected system (all systems when none is selected).
    /// </summary>
    [RelayCommand]
    private Task NavigateToSelectedSystemFavoritesAsync()
    {
        return NavigateToSelectedSystemFavoritesCoreAsync(preservePagination: false);
    }

    private async Task NavigateToSelectedSystemFavoritesCoreAsync(bool preservePagination)
    {
        try
        {
            _logger.Debug("Navigating to Favorites of the selected system");
            IsShowingFavorites = true;
            IsShowingRetroAchievements = false;
            IsMixedView = string.IsNullOrEmpty(SelectedSystem);
            _favoritesScopeIsSystem = !string.IsNullOrEmpty(SelectedSystem);
            LetterFilter = "";

            // Force the Show Games filter to ShowAll and persist it (WPF parity)
            // Favorites might not have covers, so we need to show all games
            if (!string.Equals(_settings.ShowGames, "ShowAll", StringComparison.OrdinalIgnoreCase))
            {
                _settings.ShowGames = "ShowAll";
                _ = _settings.SaveAsync();
                ShowGamesFilterChanged?.Invoke();
            }

            var systems = string.IsNullOrEmpty(SelectedSystem)
                ? _allSystems
                : _allSystems
                    .Where(s => string.Equals(s.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase))
                    .ToList();

            var favorites = await RunViewLoadAsync(
                _localization.GetString("LoadingFavoriteGamesForSystem", "Loading favorite games for system..."),
                () =>
                {
                    var allGames = ScanGames(systems);
                    ApplyFavoritesAndHistory(allGames);
                    return allGames.Where(g => g.IsFavorite).ToList();
                },
                clearBeforeLoad: !preservePagination);

            if (favorites is null) return; // superseded by a newer view load

            ShowGames(favorites, preservePagination);

            StatusText = string.IsNullOrEmpty(SelectedSystem)
                ? _localization.GetString("Status.Favorites", "Favorites")
                : $"{_localization.GetString("Status.Favorites", "Favorites")} - {SelectedSystem}";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to Favorites of the selected system");
            StatusText = _localization.GetString("Errorloadingfavorites", "Error loading favorites");
        }
    }

    [RelayCommand]
    private async Task NavigateToRecentlyPlayedAsync()
    {
        try
        {
            _logger.Debug("Navigating to Recently Played");
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            LetterFilter = "";

            var recent = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                () =>
                {
                    var historyLookup = _playHistoryManager.GetHistoryLookup();
                    var allGames = ScanGames(_allSystems);
                    ApplyFavoritesAndHistory(allGames);

                    return allGames
                        .Where(g => historyLookup.ContainsKey((g.FilePath, g.SystemName)))
                        .OrderByDescending(g => historyLookup[(g.FilePath, g.SystemName)].LastPlayDate,
                            StringComparer.OrdinalIgnoreCase)
                        .Take(20)
                        .ToList();
                });

            if (recent is null) return; // superseded by a newer view load

            ShowGames(recent);
            StatusText = _localization.GetString("Status.RecentlyPlayed", "Recently Played");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to Recently Played");
            StatusText = _localization.GetString("Errorloadingrecentlyplayed", "Error loading recently played");
        }
    }

    [RelayCommand]
    private async Task NavigateToRecentlyAddedAsync()
    {
        try
        {
            _logger.Debug("Navigating to Recently Added");
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            LetterFilter = "";

            var recent = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                () =>
                {
                    var allGames = ScanGames(_allSystems);
                    ApplyFavoritesAndHistory(allGames);

                    // Sort by file creation/modification date (newest first)
                    return allGames
                        .Where(g => File.Exists(g.FilePath))
                        .OrderByDescending(g =>
                        {
                            try
                            {
                                return new FileInfo(g.FilePath).LastWriteTime;
                            }
                            catch (Exception ex)
                            {
                                _logger.Debug(ex, "Failed to read LastWriteTime for {Path}", g.FilePath);
                                return DateTime.MinValue;
                            }
                        })
                        .Take(50)
                        .ToList();
                });

            if (recent is null) return; // superseded by a newer view load

            ShowGames(recent);
            StatusText = _localization.GetString("Status.RecentlyAdded", "Recently Added");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to navigate to Recently Added");
            StatusText = _localization.GetString("Errorloadingrecentlyadded", "Error loading recently added");
        }
    }

    [RelayCommand]
    private void ToggleView()
    {
        IsGridView = !IsGridView;
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(GameCardViewModel? game)
    {
        if (game is null) return;

        var isNowFavorite = await _favoritesManager.ToggleAsync(game.FilePath, game.SystemName);
        game.IsFavorite = isNowFavorite;
        _logger.Information("Favorite {Action}: {Game}", isNowFavorite ? "added" : "removed", game.DisplayTitle);

        StatusText = isNowFavorite
            ? string.Format(_localization.GetString("Favorites.Added", "Added to favorites: {0}"),
                game.DisplayTitle)
            : string.Format(_localization.GetString("Favorites.Removed", "Removed from favorites: {0}"),
                game.DisplayTitle);
    }

    [RelayCommand]
    private async Task PlayGameAsync(GameCardViewModel? game)
    {
        if (game is null) return;

        _logger.Debug("Playing game {Game}", game.FilePath);

        // Play history is recorded once by LauncherService and pushed into the card by
        // OnGamePlayed -> RefreshFavoritesAndHistory. Incrementing PlayCount here again
        // showed one extra play until the next reload.
        await LaunchGameAtPathAsync(game.FilePath, game.SystemName);
    }

    /// <summary>
    ///     Launches a game by file path and system name (shared by the game grid and the
    ///     Favorites / Play History / Global Search sections). Records play history and
    ///     usage stats; returns the measured play time so callers can update their rows.
    ///     A second request for the SAME game while it is still launching/running is
    ///     ignored: the grid launches on a single click, so a user double-click used to
    ///     start two emulator processes and record two plays (observed on Linux Mint).
    /// </summary>
    public async Task<TimeSpan> LaunchGameAtPathAsync(string filePath, string systemName)
    {
        lock (_launchGate)
        {
            if (!_launchingGames.Add(filePath))
            {
                _logger.Debug("Ignoring duplicate launch request for {Game}", filePath);
                return TimeSpan.Zero;
            }
        }

        try
        {
            return await LaunchGameAtPathCoreAsync(filePath, systemName);
        }
        finally
        {
            lock (_launchGate) _launchingGames.Remove(filePath);
        }
    }

    private async Task<TimeSpan> LaunchGameAtPathCoreAsync(string filePath, string systemName)
    {
        var system = _systemManager.GetSystem(systemName);
        var emulator = system?.Emulators.FirstOrDefault(e =>
                           string.Equals(e.EmulatorName, SelectedEmulatorName, StringComparison.OrdinalIgnoreCase))
                       ?? system?.Emulators.FirstOrDefault();
        var windowContext = _windowContext;

        if (system is null || emulator is null)
        {
            _logger.Information("Cannot launch {Game}: no emulator configured for system '{System}'", filePath,
                systemName);
            StatusText = string.Format(
                _localization.GetString("Cannotlaunchnoemulatorconfiguredfor",
                    "Cannot launch: no emulator configured for {0}"), systemName);
            return TimeSpan.Zero;
        }

        SetLoadingState(true, string.Format(CultureInfo.InvariantCulture,
            _localization.GetString("Launch.Launching", "Launching: {0}..."),
            Path.GetFileNameWithoutExtension(filePath)));
        StatusText = string.Format(CultureInfo.InvariantCulture,
            _localization.GetString("Launch.Launching", "Launching: {0}..."),
            Path.GetFileNameWithoutExtension(filePath));

        try
        {
            await _launcher.HandleButtonClickAsync(
                filePath,
                emulator.EmulatorName,
                system.SystemName,
                system,
                emulator,
                emulator.EmulatorParameters,
                windowContext,
                this);

            // Play history and usage stats are already recorded once by
            // LauncherService.HandleButtonClickAsync -> UpdateStatsAndPlayCountAsync.
            // Recording them again here would double-count launches.

            StatusText = string.Format(CultureInfo.InvariantCulture,
                _localization.GetString("Status.Played", "Played: {0}"),
                Path.GetFileNameWithoutExtension(filePath));
            return _launcher.LastPlayTime;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to launch game {Game}", filePath);
            StatusText = string.Format(
                _localization.GetString("Launcherror", "Launch error: {0}"), ex.Message);
            return TimeSpan.Zero;
        }
        finally
        {
            SetLoadingState(false);
        }
    }

    /// <summary>
    ///     Re-applies favorites and play-history state to the currently displayed games
    ///     (called after the Favorites / Play History sections mutate their data).
    /// </summary>
    public void RefreshFavoritesAndHistory()
    {
        _logger.Debug("Refreshing favorites and play history");
        ApplyFavoritesAndHistory(_currentAllGames);
        ReapplyPagination();
    }

    /// <summary>
    ///     Refreshes the play count/history state after a game session ends and updates the
    ///     selected system's play-time display (WPF parity: the status bar used to stay at
    ///     the stale value until the user re-selected the system).
    /// </summary>
    private void OnGamePlayed(object? sender, GamePlayedEventArgs e)
    {
        RefreshFavoritesAndHistory();

        if (!IsPlayTimeVisible ||
            !string.Equals(e.SystemName, SelectedSystem, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var systemPlayTime = _settings.SystemPlayTimes.FirstOrDefault(s =>
            string.Equals(s.SystemName, e.SystemName, StringComparison.OrdinalIgnoreCase));
        PlayTime = systemPlayTime?.FormattedPlayTime ?? "00:00:00";
    }

    /// <summary>
    ///     Removes a game from the currently displayed list without touching the file on
    ///     disk (the library is filesystem-derived, so the game reappears on the next
    ///     scan/navigation). Used by the Game Detail window's Remove button.
    /// </summary>
    public void RemoveGameFromCurrentList(GameCardViewModel game)
    {
        if (game is null) return;

        _currentBaseGames.Remove(game);
        _currentAllGames.Remove(game);
        Games.Remove(game);
        _logger.Debug("Removed game from the current list: {Game}", game.FilePath);
        StatusText = string.Format(
            _localization.GetString("Removedfromview", "Removed from view: {0}"), game.DisplayTitle);
        UpdateGameCount();
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    ///     Scans ROM folders for games and returns card ViewModels with cover art resolved
    ///     from each system's image folder. Folder paths are resolved (%BASEFOLDER% / relative) first.
    ///     File enumeration goes through the loading orchestrator, which caches the file
    ///     list per system so repeat navigation does not re-enumerate the disk.
    /// </summary>
    private List<GameCardViewModel> ScanGames(List<SystemManagerConfig> systems)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var games = new List<GameCardViewModel>();

        foreach (var system in systems)
        {
            // Fuzzy matching is scoped to the selected system. All Games, global Favorites
            // and other mixed views only use exact/annotation-stripped lookups; fuzzy
            // matching across every configured system made large libraries look stuck.
            var allowFuzzyMatching = !IsMixedView &&
                                     string.Equals(system.SystemName, SelectedSystem,
                                         StringComparison.OrdinalIgnoreCase);

            var files = _loadingOrchestrator.GetGameFiles(system);
            if (files.Count == 0) continue;

            // GroupByFolder entries are either ROM files (a configured extension) or a
            // collapsed subfolder path. Classify them from the extension instead of
            // calling Directory.Exists per entry: on slow external/network drives that
            // probe cost seconds per thousand games (Arcade has 40k+ MAME zips).
            var searchExtensions = system.GroupByFolder
                ? AvaloniaGameFileLoadingOrchestrator.GetSearchExtensions(system)
                : null;

            // Resolve the RA support flags once per system: the matcher populates a log-once
            // cache and must not be hit concurrently from the parallel card build.
            var isRaSupported = _raSystemMatcher?.IsSystemSupportedForHashing(system.SystemName)
                                ?? GameCardViewModel.IsSystemRaSupported(system.SystemName);
            var showRaOverlay = _settings.OverlayRetroAchievementButton && isRaSupported;

            // Cover lookup and card construction are independent per file. On systems with
            // tens of thousands of entries (MAME/Arcade) fuzzy matching dominated the scan;
            // build the cards in parallel and write into a preallocated array so the input
            // order (and therefore the WPF-parity sort below) is preserved.
            var cards = new GameCardViewModel[files.Count];
            Parallel.For(0, files.Count, i =>
            {
                var file = files[i];

                // Group Files by Folder emits a directory: use the folder name for cover
                // lookup, MAME lookup and the card caption (WPF folder-card parity).
                var fileNameWithoutExt = GetGameFileName(file, searchExtensions);

                var coverPath = _findCoverImage.FindCoverImagePath(
                    fileNameWithoutExt,
                    system.SystemName,
                    system.SystemImageFolder,
                    allowFuzzyMatching);

                var machineDescription = _mameData.Lookup.TryGetValue(fileNameWithoutExt, out var desc) ? desc : "";
                var folderPath = Path.GetDirectoryName(file) ?? "";

                cards[i] = new GameCardViewModel
                {
                    DisplayTitle = GetDisplayTitle(fileNameWithoutExt),
                    FileName = fileNameWithoutExt,
                    FilePath = file,
                    FolderPath = folderPath,
                    MachineDescription = machineDescription,
                    ShowMachineDescription = _settings.DisplayMachineName &&
                                             !string.IsNullOrWhiteSpace(machineDescription),
                    SystemName = system.SystemName,
                    CoverPath = coverPath,
                    // Show art only when the file actually exists (the service falls back
                    // to default.png, which may itself be missing → placeholder instead)
                    HasCover = File.Exists(coverPath),
                    IsRaSupported = isRaSupported,
                    // Overlay buttons follow the Options menu settings (WPF parity: RA also
                    // requires a supported system, video/info are setting-only).
                    ShowRetroAchievementOverlay = showRaOverlay,
                    ShowVideoOverlay = _settings.OverlayOpenVideoButton,
                    ShowInfoOverlay = _settings.OverlayOpenInfoButton
                };
            });

            games.AddRange(cards);
        }

        // WPF parity (GameFileLoadingOrchestratorService.SortByMameDescription): the
        // file list is sorted before the cards are rendered. Without this, the grid
        // showed the raw directory-enumeration order and the "All" letter button
        // appeared unsorted even with the configured FileName/MachineDescription order.
        var sorted = _gameFilter.SortByMameOrder(games, _mameSortOrder);
        _logger.Debug("Built {GameCount} game card(s) for {SystemCount} system(s) in {ElapsedMs} ms",
            sorted.Count, systems.Count, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        return sorted;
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
        var isFolderEntry = searchExtensions is not null &&
                            !searchExtensions.Contains(Path.GetExtension(file));
        return isFolderEntry ? Path.GetFileName(file) : Path.GetFileNameWithoutExtension(file);
    }

    /// <summary>
    ///     Applies the Filename Preferences setting (Original / CleanUp / NoFilename)
    ///     to a game's display name, mirroring the WPF game button titles.
    /// </summary>
    private string GetDisplayTitle(string fileNameWithoutExtension)
    {
        return _settings.FilenameDisplayMode switch
        {
            "CleanUp" => CleanUpTitle(fileNameWithoutExtension),
            "NoFilename" => "",
            _ => fileNameWithoutExtension
        };
    }

    /// <summary>
    ///     Cleans a filename for display: strips bracketed/parenthesized annotations
    ///     (e.g. "[USA]", "(Rev 1)"), replaces separators with spaces, collapses whitespace.
    /// </summary>
    private static string CleanUpTitle(string name)
    {
        var timeout = TimeSpan.FromSeconds(1);
        var cleaned = Regex.Replace(name, @"\s*[\[\(][^\]\)]*[\]\)]", "", RegexOptions.None, timeout);
        cleaned = cleaned.Replace('_', ' ').Replace('.', ' ');
        cleaned = Regex.Replace(cleaned, @"\s+", " ", RegexOptions.None, timeout).Trim();
        return cleaned;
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
                () =>
                {
                    // Per-system counts share the file-list cache with the scan below.
                    SystemGameCounts = ComputeSystemCounts(_allSystems);
                    var scanned = ScanGames(_allSystems);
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
        var historyLookup = _playHistoryManager.GetHistoryLookup();

        foreach (var game in games)
        {
            game.IsFavorite = _favoritesManager.IsFavorite(game.FilePath, game.SystemName);

            if (historyLookup.TryGetValue((game.FilePath, game.SystemName), out var history))
            {
                game.PlayCount = history.TimesPlayed;
                game.TimesPlayed = history.TimesPlayed.ToString(CultureInfo.InvariantCulture);
                var ts = TimeSpan.FromSeconds(history.TotalPlayTime);
                game.PlayTime = ts.TotalHours >= 1
                    ? $"{(int)ts.TotalHours}h {ts.Minutes}m {ts.Seconds}s"
                    : $"{ts.Minutes}m {ts.Seconds}s";
                game.LastPlayed = history.LastPlayDate;
            }
            else
            {
                game.TimesPlayed = "0";
                game.PlayTime = "0m 0s";
            }
        }

        // Apply Show Games filter via the service
        var filtered = _gameFilter.FilterByShowGamesSetting(games);
        if (filtered.Count != games.Count)
        {
            games.Clear();
            games.AddRange(filtered);
        }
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
    private Dictionary<string, int> ComputeSystemCounts(List<SystemManagerConfig> systems)
    {
        return _loadingOrchestrator.ComputeSystemCounts(systems);
    }

    private void UpdateGameCount(int? count = null)
    {
        var c = count ?? Games.Count;
        GameCountText = string.Format(CultureInfo.InvariantCulture,
            _localization.GetString("Status.Games", "{0} game(s)"), c);
    }
}