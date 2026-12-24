using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;
internal partial class MainViewModel
{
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
}
