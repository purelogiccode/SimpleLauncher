using CommunityToolkit.Mvvm.Input;

namespace SimpleLauncher.Avalonia.ViewModels;
internal partial class MainViewModel
{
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
            ClearSearchTextSilently();
            SelectedSystem = systemName;
            IsMixedView = string.IsNullOrEmpty(systemName);
            IsShowingFavorites = false;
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
                ct =>
                {
                    var scanned = ScanGames(systems, ct);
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
            ClearSearchTextSilently();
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
                ct =>
                {
                    var allGames = ScanGames(_allSystems, ct);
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
            ClearSearchTextSilently();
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
                ct =>
                {
                    var allGames = ScanGames(systems, ct);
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
            ClearSearchTextSilently();
            IsShowingFavorites = false;
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            LetterFilter = "";

            var recent = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                ct =>
                {
                    var historyLookup = _playHistoryManager.GetHistoryLookup();
                    var allGames = ScanGames(_allSystems, ct);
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
            ClearSearchTextSilently();
            IsShowingFavorites = false;
            IsShowingRetroAchievements = false;
            IsMixedView = true;
            LetterFilter = "";

            var recent = await RunViewLoadAsync(
                _localization.GetString("LoadingGames", "Loading Games..."),
                ct =>
                {
                    var allGames = ScanGames(_allSystems, ct);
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
}
