using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Services.SystemSelection;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia;

internal partial class MainWindow
{
    #region System Selection Screen
    // ── System Selection Screen (WPF DisplaySystemSelectionScreenAsync parity) ──

    /// <summary>
    ///     Refreshes everything that depends on system.xml after a configuration change and
    ///     returns to the system selection view. Shared by the Easy Mode, Expert Mode and
    ///     system-selection-grid edit flows.
    /// </summary>
    private async Task RefreshAfterSystemConfigurationChangeAsync()
    {
        _logger.Debug("Refreshing the UI after a system configuration change");
        await RunWithLoadingOverlayAsync(
            _localization.GetString("Loadingsystems", "Loading systems..."),
            async () =>
            {
                await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                // Refresh the view-model's system snapshot + counts: without this, opening a
                // newly added system filters the stale snapshot and shows 0 games.
                await _viewModel.ReloadSystemsAfterConfigurationChangeAsync();
                GlobalSearchSection.RefreshSystemNames();
                RefreshSidebarCounts();
                await ShowSystemSelectionScreenAsync();
            });
    }

    /// <summary>
    ///     Shows the system selection grid and hides all other content panels.
    ///     Mirrors WPF's DisplaySystemSelectionScreenAsync which populates the
    ///     GameFileGrid with clickable system icon buttons.
    /// </summary>
    private async Task ShowSystemSelectionScreenAsync()
    {
        // WPF parity: the system selection screen implies no active system. WPF's
        // UiResetService clears the System ComboBox before displaying this screen
        // (SetSystemComboBoxSelectedItem(null)). Keeping the previous selection here
        // made a system card click a no-op after closing Edit System: setting the
        // ComboBox to the identical item raises no SelectionChanged, so the games
        // were never loaded. A restart worked because UiResetService clears it.
        SystemComboBox.SelectedItem = null;
        _viewModel.SelectedSystem = "";
        // Leaving the game browser for the system-selection screen also clears any active
        // search (silently, without scheduling a debounced reload) so watcher/cover refreshes
        // cannot jump back to a search result while the selection grid is visible.
        ((IUiResetHost)this).SetSearchTextBoxText("");
        // Leaving the game browser for the system-selection screen clears the active
        // game-list filters, so a watcher/cover refresh cannot jump back to Favorites or
        // RetroAchievements while the selection screen is visible.
        _viewModel.IsShowingFavorites = false;
        _viewModel.IsShowingRetroAchievements = false;

        // WPF parity: both the top system-selection bar and the status bar are hidden
        // while the full-screen system selection grid is shown
        // (SystemSelectionOrchestratorService lines 115-116).
        TopSystemSelection.IsVisible = false;
        StatusBarArea.IsVisible = false;
        FavoritesSectionRoot.IsVisible = false;
        PlayHistorySectionRoot.IsVisible = false;
        GlobalSearchSectionRoot.IsVisible = false;
        GameBrowserPanel.IsVisible = false;
        SystemSelectionRoot.IsVisible = true;

        await PopulateSystemSelectionGridAsync();
    }

    /// <summary>
    ///     Populates the system selection grid with clickable system cards
    ///     (icon + name), mirroring WPF PopulateSystemSelectionGridAsync.
    ///     Card creation and background icon decoding are delegated to
    ///     <see cref="SystemSelectionGridBuilder" />.
    /// </summary>
    private Task PopulateSystemSelectionGridAsync()
    {
        SystemSelectionWrapPanel.Children.Clear();
        NoSystemsConfiguredMessage.IsVisible = false;

        var systems = _systemManagerService.LoadSystems()
            .OrderBy(static s => s.SystemName, StringComparer.Ordinal)
            .ToList();

        _logger.Debug("System selection grid loaded {Count} configured system(s)", systems.Count);

        if (systems.Count == 0)
        {
            NoSystemsConfiguredMessage.IsVisible = true;
            return Task.CompletedTask;
        }

        // Rebuild sidebar data so icon paths are resolved
        var populateStopwatch = Stopwatch.StartNew();
        _viewModel.PopulateSidebar(systems);
        _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
        _logger.Debug("Sidebar icon paths resolved in {ElapsedMilliseconds} ms",
            populateStopwatch.ElapsedMilliseconds);

        _systemSelectionGridBuilder.Populate(
            SystemSelectionWrapPanel,
            _viewModel.Sidebar.Systems,
            _settings.ThumbnailSizeForSystem,
            SelectSystemCard,
            systemName => SystemComboBox.SelectedItem = systemName,
            systemName => EditSystemFromGridAsync(systemName),
            systemName => _ = DeleteSystemFromGridAsync(systemName));
        return Task.CompletedTask;
    }

    /// <summary>
    ///     System card click - sets the System ComboBox to the clicked system,
    ///     which fires the orchestrator pipeline that loads games and returns
    ///     to the game browser.
    /// </summary>
    private void SelectSystemCard(string systemName)
    {
        if (string.IsNullOrEmpty(systemName)) return;

        _playSound.PlayNotificationSound();
        _logger.Debug("System card clicked: selecting {System}", systemName);
        SystemComboBox.SelectedItem = systemName;
    }

    /// <summary>
    ///     Opens Edit System for the specified system, then refreshes the grid.
    /// </summary>
    private async void EditSystemFromGridAsync(string systemName)
    {
        try
        {
            _playSound.PlayNotificationSound();
            _logger.Information("Opening Edit System window for {System}", systemName);
            var factory = _serviceProvider.GetRequiredService<Func<string?, EditSystemWindow>>();
            var editWindow = factory(systemName);
            await editWindow.ShowDialog(this);
            if (editWindow.ConfigurationChanged)
                await RefreshAfterSystemConfigurationChangeAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error editing system from grid");
        }
    }

    /// <summary>
    ///     Deletes a system after confirmation, then refreshes the grid.
    /// </summary>
    private async Task DeleteSystemFromGridAsync(string systemName)
    {
        var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
        MessageBoxResult result;
        try
        {
            result = await messageBox.ShowDialogAsync(
                UserDialogRequest.Question("Areyousureyouwanttodeletethis", "Confirmation"));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error confirming deletion of system {System}", systemName);
            return;
        }

        if (result != MessageBoxResult.Yes) return;

        try
        {
            _logger.Information("Deleting system {System}", systemName);
            _playSound.PlayNotificationSound();

            await RunWithLoadingOverlayAsync(
                _localization.GetString("Loadingsystems", "Loading systems..."),
                async () =>
                {
                    var writer = _serviceProvider.GetRequiredService<ISystemConfigurationWriterService>();
                    await writer.DeleteSystemAsync(systemName);

                    await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                    // The view model keeps its own system snapshot (_allSystems): without
                    // refreshing it the deleted system's folders are still scanned by the
                    // cross-system views and its games remain visible/launchable.
                    await _viewModel.ReloadSystemsAfterConfigurationChangeAsync();
                    GlobalSearchSection.RefreshSystemNames();
                    RefreshSidebarCounts();
                    await ShowSystemSelectionScreenAsync();
                });
        }
        catch (Exception ex)
        {
            var appDataStore = _serviceProvider.GetService<IAppDataStore>();
            if (appDataStore?.IsExpectedEnvironmentFailure(ex) == true)
                _logger.Information(ex, "Could not delete system {System}", systemName);
            else
                _logger.Error(ex, "Error deleting system from grid");

            await messageBox.ShowAsync(UserDialogRequest.Error(
                UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"),
                    UserDialogText.Literal(systemName)),
                UserDialogText.Localized("Error")));
            return;
        }

        try
        {
            // The delete already succeeded; a failure showing the confirmation must not be
            // reported as a failed deletion.
            await messageBox.ShowAsync(UserDialogRequest.Info(
                UserDialogText.Concat(UserDialogText.Localized("System"),
                    UserDialogText.Literal(" '" + systemName + "' "),
                    UserDialogText.Localized("hasbeendeleted")),
                UserDialogText.Localized("Info")));
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "Could not show the system-deleted confirmation for {System}", systemName);
        }
    }
    #endregion
}