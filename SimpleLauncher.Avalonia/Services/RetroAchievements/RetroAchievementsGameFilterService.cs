using SimpleLauncher.Avalonia.Services.GameCards;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.RetroAchievements;

namespace SimpleLauncher.Avalonia.Services.RetroAchievements;

/// <summary>
///     Result of filtering the library to RetroAchievements-supported games: the matched cards
///     and the total number of scanned cards before filtering.
/// </summary>
/// <param name="Matched">Game cards whose file hash resolves to a known RetroAchievements game.</param>
/// <param name="Total">The total number of game cards built for the requested systems.</param>
internal sealed record RetroAchievementsFilterResult(List<GameCardViewModel> Matched, int Total);

/// <summary>
///     Builds game cards for the requested systems and filters them to games whose file hash
///     exists in the local RetroAchievements hash scan AND resolves to a known RA game (the exact
///     same hash-based matching used by the WPF app).
/// </summary>
internal sealed class RetroAchievementsGameFilterService
{
    private readonly GameCardLibraryService _gameCards;
    private readonly ILogger _logger;
    private readonly RetroAchievementsManager _raManager;
    private readonly IRetroAchievementsHashStore _raHashStore;

    public RetroAchievementsGameFilterService(
        GameCardLibraryService gameCards,
        IRetroAchievementsHashStore raHashStore,
        RetroAchievementsManager raManager,
        ILogger logger)
    {
        _gameCards = gameCards;
        _raHashStore = raHashStore;
        _raManager = raManager;
        _logger = logger;
    }

    /// <summary>
    ///     Filters the given systems' games off the thread pool using the stored per-system
    ///     hash scans. Systems without a scan (or with no matching hashes) contribute no games.
    /// </summary>
    /// <param name="systems">The systems to scan and filter.</param>
    /// <param name="selectedSystem">The selected system name (for scoped fuzzy cover matching).</param>
    /// <param name="isMixedView">Whether the view uses the mixed-system card ratio/matching rules.</param>
    /// <param name="mameSortOrder">The configured MAME sort order ("FileName" or "MachineDescription").</param>
    /// <param name="cancellationToken">Cancels the background scan.</param>
    internal Task<RetroAchievementsFilterResult> FilterGamesAsync(
        IReadOnlyList<SystemManagerConfig> systems,
        string selectedSystem,
        bool isMixedView,
        string mameSortOrder,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var allGames = _gameCards.BuildGameCards(
                systems, selectedSystem, isMixedView, mameSortOrder, cancellationToken);
            _gameCards.ApplyFavoritesAndHistory(allGames);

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

            _logger.Debug("RetroAchievements filter matched {MatchedCount} of {TotalCount} game(s)",
                matched.Count, allGames.Count);
            return new RetroAchievementsFilterResult(matched, allGames.Count);
        }, cancellationToken);
    }
}
