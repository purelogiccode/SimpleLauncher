using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;
internal partial class MainViewModel
{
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
            ClearSearchTextSilently();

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

            // If no valid hash scan result exists yet (missing, produced by older hash
            // logic, or stale inputs), ask the user to scan the game path first.
            // Fingerprinting and JSON deserialization run on a worker thread to keep the
            // UI responsive for large libraries. The superseding operation token lets
            // navigation cancel this work instead of leaving it competing with the new view.
            using var checkOperation = _viewLoad.BeginSupersedingOperation();
            var scanTarget = new RaHashScanTarget
            {
                SystemName = system.SystemName,
                SystemFolders = system.SystemFolders,
                FileFormatsToSearch = system.FileFormatsToSearch,
                FileFormatsToLaunch = system.FileFormatsToLaunch,
                DisableRecursiveSearch = system.DisableRecursiveSearch,
                GroupByFolder = system.GroupByFolder
            };
            bool isScanUpToDate;
            try
            {
                isScanUpToDate = await Task.Run(
                    () => _raHashScanner.IsScanUpToDateAsync(scanTarget, checkOperation.Token),
                    checkOperation.Token);
            }
            catch (OperationCanceledException) when (checkOperation.Token.IsCancellationRequested)
            {
                return;
            }

            if (!checkOperation.IsCurrent) return;

            if (!isScanUpToDate)
            {
                if (!_raHashScanner.IsSystemScannable(system.SystemName))
                {
                    ShowToast(_localization.GetString("RetroAchievements", "RetroAchievements"),
                        $"{system.SystemName} {_localization.GetString("RaHashSystemNotSupported", "is not supported for RetroAchievements hashing.")}");
                    return;
                }

                var result = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("WeNeedToScanYourGamePath", "RetroAchievements"));
                if (!checkOperation.IsCurrent) return;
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
        using var operation = _viewLoad.BeginSupersedingOperation();
        // One system → use its per-system box-art ratio; several systems → the uniform
        // mixed-view ratio (matches the virtualizing panel's ItemSize).
        IsMixedView = systems.Count != 1 || string.IsNullOrEmpty(SelectedSystem);
        if (!preservePagination) ClearGameViewBeforeLoad();
        RetroAchievementsFilterResult filterResult;
        try
        {
            filterResult = await _raGameFilter.FilterGamesAsync(
                systems, SelectedSystem, IsMixedView, _mameSortOrder, operation.Token);
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            return;
        }

        var matched = filterResult.Matched;
        var total = filterResult.Total;

        if (!operation.IsCurrent) return; // superseded by a newer view load

        IsShowingFavorites = false;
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
        _windowContext.Dispatcher.Post(() =>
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
}
