using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia;
// XAML click/double-tap handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Game Card Interaction

    /// <summary>Single left click on a game card: launches the game (and keeps it selected).</summary>
    private void GameCard_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: GameCardViewModel game } card)
        {
            var listBoxItem = FindParent<ListBoxItem>(card);
            if (listBoxItem is not null) listBoxItem.IsSelected = true;

            _viewModel.PlayGameCommand.Execute(game);
        }
    }

    /// <summary>Right-button press on a game card: opens the context menu.</summary>
    private void GameCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: GameCardViewModel game } card)
        {
            var properties = e.GetCurrentPoint(card).Properties;

            if (properties.IsRightButtonPressed)
            {
                _gameContextMenuCoordinator.ShowGameContextMenu(this, game, card, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
                e.Handled = true; // prevent the popup from closing on the subsequent mouse-up
            }
        }
    }

    /// <summary>
    ///     Kebab "More Options" button on a card (WPF GameButtonFactory parity): opens the
    ///     same context menu as a right-click without launching the game.
    /// </summary>
    private void GameCardMoreOptions_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true; // do not launch the game
        if (sender is not Control { DataContext: GameCardViewModel game } card) return;

        _playSound.PlayNotificationSound();
        _gameContextMenuCoordinator.ShowGameContextMenu(this, game, card, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
    }

    /// <summary>Card overlay button: opens the RetroAchievements window (WPF trophy overlay parity).</summary>
    private void OverlayRetroAchievementButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true; // do not launch the game
        if (sender is not Control { DataContext: GameCardViewModel game }) return;

        _playSound.PlayNotificationSound();
        var context = _gameContextMenuCoordinator.BuildContext(this, game.FilePath, game.SystemName, game);
        _contextMenuService.OpenRetroAchievementsWindow(context);
    }

    /// <summary>Card overlay button: opens the video search link (WPF video overlay parity).</summary>
    private void OverlayVideoButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true; // do not launch the game
        if (sender is not Control { DataContext: GameCardViewModel game }) return;

        _playSound.PlayNotificationSound();
        var context = _gameContextMenuCoordinator.BuildContext(this, game.FilePath, game.SystemName, game);
        _viewModel.StatusText = _localization.GetString("OpeningVideoLink", "Opening video link...");
        _contextMenuService.OpenVideoLink(context);
    }

    /// <summary>Card overlay button: opens the info search link (WPF info overlay parity).</summary>
    private void OverlayInfoButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true; // do not launch the game
        if (sender is not Control { DataContext: GameCardViewModel game }) return;

        _playSound.PlayNotificationSound();
        var context = _gameContextMenuCoordinator.BuildContext(this, game.FilePath, game.SystemName, game);
        _viewModel.StatusText = _localization.GetString("OpeningInfoLink", "Opening info link...");
        _contextMenuService.OpenInfoLink(context);
    }

    /// <summary>
    ///     Opens the context menu for the currently selected game (gamepad B button).
    ///     Returns false when there is no selection, so the navigation service can fall back
    ///     to Escape (for example to close a dialog).
    /// </summary>
    private bool OpenGamepadContextMenuForSelection()
    {
        try
        {
            var gridView = _viewModel.IsGridView;
            var game = gridView
                ? GameGridView.SelectedItem as GameCardViewModel
                : GameDataGrid.SelectedItem as GameCardViewModel;
            if (game is null) return false;

            var target = gridView
                ? GameGridView.ContainerFromItem(game) ?? GameGridView
                : GameDataGrid;
            _gameContextMenuCoordinator.ShowGameContextMenu(this, game, target, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method OpenGamepadContextMenuForSelection");
            return false;
        }
    }

    private static T? FindParent<T>(Visual child) where T : Visual
    {
        return child.FindAncestorOfType<T>();
    }

    #endregion
}
