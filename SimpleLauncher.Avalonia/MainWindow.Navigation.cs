using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia;

// XAML handlers in this partial file are wired by the Avalonia XAML compiler; analysis of
// the partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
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
