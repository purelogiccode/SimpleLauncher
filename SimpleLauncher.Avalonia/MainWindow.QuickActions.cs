using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia;
// XAML click/double-tap handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Quick Actions (Home / Random / Sort / Letter Bar)

    private async void HomeButton_Click()
    {
        try
        {
            _logger.Debug("Home button pressed; resetting the UI");
            await _uiResetService.ResetUiAsync();
            ScrollToTop();
            _playSound.PlayNotificationSound();
            UpdateLetterBarSelection("");
            ShowToast(_localization.GetString("Restart", "Restart"),
                _localization.GetString("Toast.Restarted", "Returned to the main game list."));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in HomeButton_Click");
        }
    }

    private async void RandomGameButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            // WPF parity: Feeling Lucky operates on the currently selected system
            if (string.IsNullOrEmpty(_viewModel.SelectedSystem))
            {
                ShowToast(_localization.GetString("FeelingLucky", "Feeling Lucky"),
                    _localization.GetString("Toast.SelectSystemFirst", "Please select a system first."));
                return;
            }

            _playSound.PlayNotificationSound();

            // Clear the visible search box/VM silently before any await: setting the text
            // normally schedules the debounced search, which could complete during
            // PickRandomGameAsync and supersede the random pick with a full-system reload.
            ((IUiResetHost)this).SetSearchTextBoxText("");
            UpdateLetterBarSelection("");

            var randomGame = await _viewModel.PickRandomGameAsync();
            if (randomGame is null)
            {
                ShowToast(_localization.GetString("FeelingLucky", "Feeling Lucky"),
                    _localization.GetString("Toast.NoGameFound", "No games found to pick from."));
                return;
            }

            // ListView mode auto-selects the picked game (WPF DataGrid row-0 parity);
            // GridView intentionally leaves nothing selected, like the WPF app.
            if (!_viewModel.IsGridView)
            {
                GameDataGrid.SelectedItem = randomGame;
                GameDataGrid.ScrollIntoView(randomGame, null);
            }

            ShowToast(_localization.GetString("FeelingLucky", "Feeling Lucky"),
                _localization.GetString("Toast.FeelingLucky", "Picked a random game."));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in RandomGameButton_Click");
            var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
            await messageBox.ShowAsync(UserDialogRequest.Error("Therewasanerror", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    /// <summary>Star button (WPF SelectedSystemFavoriteButton parity): favorites of the selected system.</summary>
    private void SelectedSystemFavoriteButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Showing favorite games for the selected system");
            _playSound.PlayNotificationSound();

            if (string.IsNullOrEmpty(_viewModel.SelectedSystem))
            {
                _viewModel.NavigateToFavoritesCommand.Execute(null);
                return;
            }

            _viewModel.NavigateToSelectedSystemFavoritesCommand.Execute(null);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method SelectedSystemFavoriteButton_Click");
        }
    }

    private void MameSortOrderButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _playSound.PlayNotificationSound();
            _viewModel.ToggleMameSortOrder();
            _logger.Debug("MAME sort order toggled to {SortOrder}", _viewModel.MameSortOrder);
            UpdateMameSortOrderButtonToolTip();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in MameSortOrderButton_Click");
        }
    }

    private void UpdateMameSortOrderButtonToolTip()
    {
        try
        {
            var tooltip = string.Equals(_viewModel.MameSortOrder, "MachineDescription", StringComparison.Ordinal)
                ? _localization.GetString("SortorderMachineDescription", "Sort order: Machine Description")
                : _localization.GetString("SortorderFileName", "Sort order: File Name");
            ToolTip.SetTip(MameSortOrderButton, tooltip);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to update the MAME sort order button tooltip");
        }
    }

    private void PopulateLetterFilterBar()
    {
        try
        {
            LetterFilterBar.Children.Clear();
            AddLetterButton("All", "");
            AddLetterButton("#", "#");
            foreach (var c in Enumerable.Range('A', 26).Select(static x => (char)x))
                AddLetterButton(c.ToString(), c.ToString());
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to populate the letter filter bar");
        }
    }

    private void AddLetterButton(string label, string letter)
    {
        var button = new Button
        {
            Content = label,
            Padding = new Thickness(7, 2),
            MinWidth = 28,
            Tag = letter
        };
        button.Classes.Add("toolbar-icon");
        button.Click += (_, _) => LetterFilterButton_Click(letter, button);
        button.KeyDown += OnLetterFilterButtonKeyDown;
        LetterFilterBar.Children.Add(button);
    }

    /// <summary>
    ///     Arrow-key navigation inside the letter filter bar (WPF FilterMenu parity):
    ///     Left/Right move between letters, Home/End jump to the ends.
    /// </summary>
    private void OnLetterFilterButtonKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Button button) return;

        var index = LetterFilterBar.Children.IndexOf(button);
        if (index < 0) return;

        var targetIndex = e.Key switch
        {
            Key.Left => index - 1,
            Key.Right => index + 1,
            Key.Home => 0,
            Key.End => LetterFilterBar.Children.Count - 1,
            _ => index
        };

        if (targetIndex == index || targetIndex < 0 || targetIndex >= LetterFilterBar.Children.Count) return;

        if (LetterFilterBar.Children[targetIndex] is Button target) target.Focus();
        e.Handled = true;
    }

    private async void LetterFilterButton_Click(string letter, Button _)
    {
        try
        {
            _logger.Debug("Letter filter selected: '{Letter}'", letter);
            _playSound.PlayNotificationSound();
            UpdateLetterBarSelection(letter);

            // WPF parity: the letter buttons load the complete library of the current
            // context (exiting a RetroAchievements/Favorites/Search view) and clear the
            // search box. The VM value is cleared first so the TextChanged handler below
            // does not restart a search for the emptied box.
            _viewModel.ClearSearchTextSilently();
            SearchBox.Text = "";
            await _viewModel.ApplyLetterFilterAsync(letter);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in LetterFilterButton_Click");
        }
    }

    /// <summary>
    ///     Toggles the selected system's configuration summary over the game browser.
    ///     Games load automatically on selection, so the summary is opt-in here; a game
    ///     load (letter filter, search, favorites) hides it again.
    /// </summary>
    private void SystemInfoButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.IsSystemInfoVisible)
        {
            _viewModel.IsSystemInfoVisible = false;
            return;
        }

        if (_viewModel.SystemInfoLines.Count == 0) return;

        _viewModel.ShowSystemInformation(_viewModel.SystemInfoLines);
    }

    private void UpdateLetterBarSelection(string letter)
    {
        foreach (var child in LetterFilterBar.Children)
        {
            if (child is not Button button) continue;

            var isActive = string.Equals(button.Tag as string ?? "", letter, StringComparison.Ordinal);
            button.Classes.Set("active", isActive);
        }
    }

    private void OnPointerWheelChangedForZoom(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            switch (e.Delta.Y)
            {
                case > 0:
                    _logger.Debug("Ctrl+MouseWheel: zooming in");
                    _ = HandleZoomSafeAsync(1);
                    e.Handled = true;
                    break;
                case < 0:
                    _logger.Debug("Ctrl+MouseWheel: zooming out");
                    _ = HandleZoomSafeAsync(-1);
                    e.Handled = true;
                    break;
            }
        }
    }

    /// <summary>
    ///     Fire-and-forget wrapper for the Ctrl+wheel handler (a delegate assignment must
    ///     stay non-async, MA0147); every exception is logged inside.
    /// </summary>
    private async Task HandleZoomSafeAsync(int direction)
    {
        try
        {
            await HandleZoomAsync(direction);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method HandleZoomSafeAsync");
        }
    }

    /// <summary>
    ///     System icon size steps mirror the settings whitelist (50/100/150).
    /// </summary>
    private const int SystemIconZoomStep = 50;

    private const int MinSystemIconSize = 50;
    private const int MaxSystemIconSize = 150;

    /// <summary>
    ///     WPF HandleZoomInAsync/HandleZoomOutAsync parity: while the system selection
    ///     screen is shown, zoom changes the system icon size (ThumbnailSizeForSystem)
    ///     instead of the game card size; everywhere else it changes the game card size.
    /// </summary>
    private async Task HandleZoomAsync(int direction)
    {
        if (SystemSelectionRoot.IsVisible)
        {
            var newSize = Math.Clamp(_settings.ThumbnailSizeForSystem + (direction * SystemIconZoomStep),
                MinSystemIconSize, MaxSystemIconSize);
            if (newSize == _settings.ThumbnailSizeForSystem) return;

            _settings.ThumbnailSizeForSystem = newSize;
            await _settings.SaveAsync();

            _viewModel.StatusText = direction > 0
                ? $"{_localization.GetString("ZoomingIn", "Zooming in...")} {newSize}{_localization.GetString("Px", "px")}"
                : $"{_localization.GetString("ZoomingOut", "Zooming out...")} {newSize}{_localization.GetString("Px", "px")}";

            await PopulateSystemSelectionGridAsync();
            return;
        }

        if (direction > 0) _viewModel.ZoomIn();
        else _viewModel.ZoomOut();
        SyncButtonSizeUi();
    }

    #endregion
}
