using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia;
// XAML click/double-tap handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Page Sections (Favorites / Play History / Global Search)

    private async void FavoritesDataGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            await FavoritesSection.LaunchSelectedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FavoritesDataGrid_DoubleTapped");
        }
    }

    /// <summary>Remove button (WPF RemoveFavoriteButton_ClickAsync parity): removes all selected favorites.</summary>
    private async void FavoritesRemoveButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var selected = FavoritesDataGrid.SelectedItems.Cast<FavoriteRowViewModel>().ToList();
            await FavoritesSection.RemoveFavoritesAsync(selected);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FavoritesRemoveButton_Click");
        }
    }

    /// <summary>Right-click on a favorites row: opens the WPF-parity context menu.</summary>
    private void FavoritesDataGrid_RightClick(object? sender, PointerReleasedEventArgs e)
    {
        try
        {
            if (e.InitialPressMouseButton != MouseButton.Right) return;

            if (e.Source is not Visual favoritesVisual
                || FindParent<DataGridRow>(favoritesVisual) is not { DataContext: FavoriteRowViewModel favorite })
            {
                return;
            }

            // WPF stores favorites as a file NAME resolved against the system folders;
            // resolve it for launch/media actions while keeping the stored name for
            // favorites matching.
            var filePath = FavoritesSection.ResolveFavoritePath(favorite) ?? favorite.FilePath;
            var context = _gameContextMenuCoordinator.BuildContext(this,
                filePath, favorite.SystemName,
                fileNameWithExtensionOverride: favorite.StoredFileName,
                onFavoriteRemoved: () => _ = FavoritesSection.LoadFavoritesAsync());

            _contextMenuService.ShowContextMenu(context, FavoritesDataGrid);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FavoritesDataGrid_RightClick");
        }
    }

    /// <summary>Right-click on a play history row: opens the WPF-parity context menu.</summary>
    private void PlayHistoryDataGrid_RightClick(object? sender, PointerReleasedEventArgs e)
    {
        try
        {
            if (e.InitialPressMouseButton != MouseButton.Right) return;

            if (e.Source is not Visual historyVisual
                || FindParent<DataGridRow>(historyVisual) is not { DataContext: PlayHistoryItem item })
            {
                return;
            }

            var context = _gameContextMenuCoordinator.BuildContext(this, item.FileName, item.SystemName);
            _contextMenuService.ShowContextMenu(context, PlayHistoryDataGrid);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method PlayHistoryDataGrid_RightClick");
        }
    }

    /// <summary>Right-click on a global search result row: opens the WPF-parity context menu.</summary>
    private void GlobalSearchResults_RightClick(object? sender, PointerReleasedEventArgs e)
    {
        try
        {
            if (e.InitialPressMouseButton != MouseButton.Right) return;

            if (e.Source is not Visual searchVisual
                || FindParent<DataGridRow>(searchVisual) is not { DataContext: SearchResult result })
            {
                return;
            }

            var context = _gameContextMenuCoordinator.BuildContext(this, result.FilePath, result.SystemName);
            _contextMenuService.ShowContextMenu(context, GlobalSearchResultsDataGrid);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method GlobalSearchResults_RightClick");
        }
    }

    private async Task HandleFavoritesKeyDownAsync(KeyEventArgs e)
    {
        try
        {
            switch (e.Key)
            {
                case Key.Delete:
                    e.Handled = true;
                    var selected = FavoritesDataGrid.SelectedItems.Cast<FavoriteRowViewModel>().ToList();
                    await FavoritesSection.RemoveFavoritesAsync(selected);
                    break;
                case Key.Enter:
                    e.Handled = true;
                    await FavoritesSection.LaunchSelectedCommand.ExecuteAsync(null);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FavoritesDataGrid_KeyDown");
        }
    }

    private async void PlayHistoryDataGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            await PlayHistorySection.LaunchSelectedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method PlayHistoryDataGrid_DoubleTapped");
        }
    }

    private async Task HandlePlayHistoryKeyDownAsync(KeyEventArgs e)
    {
        try
        {
            switch (e.Key)
            {
                case Key.Delete:
                    e.Handled = true;
                    await PlayHistorySection.RemoveSelectedCommand.ExecuteAsync(null);
                    break;
                case Key.Enter:
                    e.Handled = true;
                    await PlayHistorySection.LaunchSelectedCommand.ExecuteAsync(null);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method PlayHistoryDataGrid_KeyDown");
        }
    }

    private async void GlobalSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await RunGlobalSearchAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method GlobalSearchButton_Click");
        }
    }

    private async void GlobalSearchTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        try
        {
            if (e.Key != Key.Enter) return;

            e.Handled = true;
            await RunGlobalSearchAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method GlobalSearchTextBox_KeyDown");
        }
    }

    /// <summary>
    ///     Runs the global search with the loading overlay visible (WPF parity: the
    ///     search enumerates every configured system's folders).
    /// </summary>
    private Task RunGlobalSearchAsync()
    {
        return RunWithLoadingOverlayAsync(
            _localization.GetString("Searchingpleasewait", "Searching, please wait..."),
            () => GlobalSearchSection.SearchCommand.ExecuteAsync(null));
    }

    private async void GlobalSearchResults_DoubleTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            await GlobalSearchSection.LaunchSelectedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method GlobalSearchResults_DoubleTapped");
        }
    }

    #endregion
}
