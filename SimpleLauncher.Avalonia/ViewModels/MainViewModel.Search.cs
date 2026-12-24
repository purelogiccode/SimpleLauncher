using System.Globalization;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.SearchOrchestrator;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;
internal partial class MainViewModel
{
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
    ///     Cancels a pending debounced search (if any) so a queued reload cannot
    ///     overwrite the random-pick result.
    /// </summary>
    private void CancelPendingSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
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
                    await _messageBox.ShowAsync(UserDialogRequest.Warning("Pleaseselectasystembeforesearching", "Warning"));
            }
            else
            {
                StatusText = _localization.GetString("Enterasearchquery", "Enter a search query.");
                if (_messageBox != null)
                    await _messageBox.ShowAsync(UserDialogRequest.Warning("Pleaseenterasearchquery", "Warning"));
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
            ct =>
            {
                var allGames = ScanGames(systems, ct);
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
}
