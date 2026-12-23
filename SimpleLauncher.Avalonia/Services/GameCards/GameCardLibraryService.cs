using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Services.GameCards;

/// <summary>
///     Builds game card view models from the cached system file lists and hydrates them with
///     display titles, covers, RetroAchievements support, favorites, and play history.
///     Extracted from <see cref="MainViewModel" /> so scanning/title/state rules can be tested
///     independently from the window's navigation and UI state.
/// </summary>
internal sealed class GameCardLibraryService
{
    private readonly IFindCoverImageService _findCoverImage;
    private readonly FavoritesManager _favoritesManager;
    private readonly AvaloniaGameFilterService _gameFilter;
    private readonly AvaloniaGameFileLoadingOrchestrator _loadingOrchestrator;
    private readonly ILogger _logger;
    private readonly IMameDataService _mameData;
    private readonly PlayHistoryManager _playHistoryManager;
    private readonly IRetroAchievementsSystemMatcher? _raSystemMatcher;
    private readonly SettingsManagerService _settings;

    public GameCardLibraryService(
        AvaloniaGameFileLoadingOrchestrator loadingOrchestrator,
        FavoritesManager favoritesManager,
        PlayHistoryManager playHistoryManager,
        IFindCoverImageService findCoverImage,
        IMameDataService mameData,
        IRetroAchievementsSystemMatcher? raSystemMatcher,
        SettingsManagerService settings,
        AvaloniaGameFilterService gameFilter,
        ILogger logger)
    {
        _loadingOrchestrator = loadingOrchestrator;
        _favoritesManager = favoritesManager;
        _playHistoryManager = playHistoryManager;
        _findCoverImage = findCoverImage;
        _mameData = mameData;
        _raSystemMatcher = raSystemMatcher;
        _settings = settings;
        _gameFilter = gameFilter;
        _logger = logger;
    }

    /// <summary>
    ///     Scans the cached file lists of the given systems and returns game cards with cover
    ///     art, machine descriptions, overlay settings, and the configured MAME sort order.
    /// </summary>
    internal List<GameCardViewModel> BuildGameCards(
        IReadOnlyList<SystemManagerConfig> systems,
        string selectedSystem,
        bool isMixedView,
        string mameSortOrder,
        CancellationToken cancellationToken = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var games = new List<GameCardViewModel>();

        foreach (var system in systems)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Fuzzy matching is scoped to the selected system. All Games, global Favorites
            // and other mixed views only use exact/annotation-stripped lookups; fuzzy
            // matching across every configured system made large libraries look stuck.
            var allowFuzzyMatching = !isMixedView &&
                                     string.Equals(system.SystemName, selectedSystem,
                                         StringComparison.OrdinalIgnoreCase);

            var files = _loadingOrchestrator.GetGameFiles(system, cancellationToken);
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
            Parallel.For(0, files.Count, new ParallelOptions { CancellationToken = cancellationToken }, i =>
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
                    // to default.png, which may itself be missing -> placeholder instead)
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

        cancellationToken.ThrowIfCancellationRequested();

        // WPF parity (GameFileLoadingOrchestratorService.SortByMameDescription): the
        // file list is sorted before the cards are rendered. Without this, the grid
        // showed the raw directory-enumeration order and the "All" letter button
        // appeared unsorted even with the configured FileName/MachineDescription order.
        var sorted = _gameFilter.SortByMameOrder(games, mameSortOrder);
        _logger.Debug("Built {GameCount} game card(s) for {SystemCount} system(s) in {ElapsedMs} ms",
            sorted.Count, systems.Count, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        return sorted;
    }

    /// <summary>
    ///     Re-applies favorite and play-history state to the given cards and then applies the
    ///     configured Show Games filter in place.
    /// </summary>
    internal void ApplyFavoritesAndHistory(List<GameCardViewModel> games)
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

    /// <summary>
    ///     Applies the Filename Preferences setting (Original / CleanUp / NoFilename)
    ///     to a game's display name, mirroring the WPF game button titles.
    /// </summary>
    internal string GetDisplayTitle(string fileNameWithoutExtension)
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
    internal static string CleanUpTitle(string name)
    {
        var timeout = TimeSpan.FromSeconds(1);
        var cleaned = Regex.Replace(name, @"\s*[\[\(][^\]\)]*[\]\)]", "", RegexOptions.None, timeout);
        cleaned = cleaned.Replace('_', ' ').Replace('.', ' ');
        cleaned = Regex.Replace(cleaned, @"\s+", " ", RegexOptions.None, timeout).Trim();
        return cleaned;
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
}
