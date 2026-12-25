using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia;

// XAML handlers in this partial file are wired by the Avalonia XAML compiler; analysis of
// the partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region IPaginationHost

    /// <inheritdoc />
    public void SetPrevPageButtonEnabled(bool enabled)
    {
        PrevPageButton.IsEnabled = enabled;
    }

    /// <inheritdoc />
    public void SetNextPageButtonEnabled(bool enabled)
    {
        NextPageButton.IsEnabled = enabled;
    }

    /// <inheritdoc />
    public void ScrollToTop()
    {
        if (GameGridView.Items.Count > 0) GameGridView.ScrollIntoView(GameGridView.Items[0]!);

        if (_viewModel.Games.Count > 0) GameDataGrid.ScrollIntoView(_viewModel.Games[0], null);
    }

    /// <inheritdoc />
    public void UpdateTotalFilesLabel(string? text)
    {
        PaginationPanel.IsVisible = !string.IsNullOrEmpty(text);
        PaginationLabel.Text = text;
    }

    /// <inheritdoc />
    public void AddNoFilesMessage()
    {
        PaginationLabel.Text = "";
        StatusRight.Text = _localization.GetString("Empty.Title", "No Games Found");

        // The timer is one-shot: restart it so this message auto-clears after the
        // configured timeout instead of staying on screen until the next one.
        _startupInitializationService.RestartStatusBarTimer();
    }

    /// <summary>
    ///     Clears the status text (wired to the status-bar timeout timer of the startup
    ///     initialization service).
    /// </summary>
    public void ResetStatusText()
    {
        _viewModel.StatusText = "";
        StatusRight.Text = "";
    }

    private void PrevPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Navigating to the previous page");
            _viewModel.GoToPreviousPage();
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error navigating to the previous page");
        }
    }

    private void NextPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Navigating to the next page");
            _viewModel.GoToNextPage();
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error navigating to the next page");
        }
    }

    #endregion


    #region View Toggle — DataGrid parity (WPF 6 columns: Favorite / FileName / MachineDescription / FolderPath / TimesPlayed / PlayTime)

    private string _lastSortColumn = "";
    private bool _sortAscending = true;

    private void GameDataGrid_Sorting(object? sender, DataGridColumnEventArgs e)
    {
        // Intercept DataGrid's built-in sort and apply it to the underlying Games collection
        // so pagination / status counts remain correct (WPF parity).
        var column = e.Column;
        var sortMember = column.SortMemberPath;
        if (string.IsNullOrEmpty(sortMember))
        {
            // Map header translate fallback
            sortMember = column.Header?.ToString() ?? "";
        }

        // Map WPF header keys to sort fields
        var columnName = sortMember switch
        {
            "IsFavorite" => "Favorite",
            "FileName" => "FileName",
            "MachineDescription" => "MachineDescription",
            "FolderPath" => "FolderPath",
            "TimesPlayed" => "TimesPlayed",
            "PlayTime" => "PlayTime",
            _ => sortMember
        };

        // Prevent DataGrid's default view-sort (we sort the source)
        e.Handled = true;

        // Toggle direction
        SortGamesByColumn(columnName);
    }

    private void SortGamesByColumn(string columnName)
    {
        // Sort the backing (full) list, never the paginated Games slice: sorting the
        // slice only reordered the current page and was reverted by paging/filters.
        var collection = _viewModel.CurrentBaseGames;
        if (string.Equals(_lastSortColumn, columnName, StringComparison.OrdinalIgnoreCase))
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortAscending = true;
            _lastSortColumn = columnName;
        }

        _logger.Debug("Sorting games by {Column} ({Direction})", columnName,
            _sortAscending ? "ascending" : "descending");

        var sorted = columnName switch
        {
            "Favorite" => _sortAscending
                ? collection.OrderBy(g => g.IsFavorite)
                : collection.OrderByDescending(g => g.IsFavorite),
            "FileName" => _sortAscending
                ? collection.OrderBy(g => g.FileName, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FileName, StringComparer.OrdinalIgnoreCase),
            "MachineDescription" => _sortAscending
                ? collection.OrderBy(
                    g => string.IsNullOrEmpty(g.MachineDescription) ? g.FileName : g.MachineDescription,
                    StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(
                    g => string.IsNullOrEmpty(g.MachineDescription) ? g.FileName : g.MachineDescription,
                    StringComparer.OrdinalIgnoreCase),
            "FolderPath" => _sortAscending
                ? collection.OrderBy(g => g.FolderPath, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FolderPath, StringComparer.OrdinalIgnoreCase),
            "TimesPlayed" or "Times Played" => _sortAscending
                ? collection.OrderBy(g => g.PlayCount)
                : collection.OrderByDescending(g => g.PlayCount),
            "PlayTime" or "Play Time" => _sortAscending
                ? collection.OrderBy(g => ParsePlayTimeSeconds(g.PlayTime))
                : collection.OrderByDescending(g => ParsePlayTimeSeconds(g.PlayTime)),
            "Name" => _sortAscending
                ? collection.OrderBy(g => g.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.DisplayTitle, StringComparer.OrdinalIgnoreCase),
            "System" => _sortAscending
                ? collection.OrderBy(g => g.SystemName, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.SystemName, StringComparer.OrdinalIgnoreCase),
            "Path" => _sortAscending
                ? collection.OrderBy(g => g.FilePath, StringComparer.OrdinalIgnoreCase)
                : collection.OrderByDescending(g => g.FilePath, StringComparer.OrdinalIgnoreCase),
            _ => collection.OrderBy(g => g.FileName, StringComparer.OrdinalIgnoreCase)
        };

        _viewModel.ApplySortedCurrentView(sorted.ToList());
    }

    /// <summary>
    ///     Parses the display play-time format ("1h 2m 3s" / "4m 5s") into seconds so the
    ///     Play Time list column sorts numerically instead of lexicographically.
    /// </summary>
    private static double ParsePlayTimeSeconds(string? playTime)
    {
        if (string.IsNullOrWhiteSpace(playTime)) return 0;

        double seconds = 0;
        foreach (var part in playTime.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length < 2) continue;
            var unit = char.ToLowerInvariant(part[^1]);
            if (!double.TryParse(part[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                continue;

            seconds += unit switch
            {
                'h' => value * 3600,
                'm' => value * 60,
                's' => value,
                _ => 0
            };
        }

        return seconds;
    }

    private void GameDataGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (GameDataGrid.SelectedItem is GameCardViewModel game)
        {
            _logger.Debug("Game list double-click: launching {Game}", game.FilePath);
            _viewModel.PlayGameCommand.Execute(game);
        }
    }

    private void GameDataGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            // The CoverImage control decodes on the thread pool; never block the UI thread
            // here while the user arrows through a long list.
            ListViewPreviewImage.SourcePath =
                GameDataGrid.SelectedItem is GameCardViewModel game ? game.CoverPath : null;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to update list view preview");
            ListViewPreviewImage.SourcePath = null;
        }
    }

    private void GameDataGrid_RightClick(object? sender, PointerReleasedEventArgs e)
    {
        // Only handle right button
        if (!e.InitialPressMouseButton.HasFlag(MouseButton.Right)) return;

        var point = e.GetPosition(GameDataGrid);
        // Walk up to the row
        var row = GameDataGrid.InputHitTest(point) is Visual hit ? FindParent<DataGridRow>(hit) : null;
        if (row?.DataContext is not GameCardViewModel game) return;

        // Ensure row is selected
        GameDataGrid.SelectedItem = game;
        _gameContextMenuCoordinator.ShowGameContextMenu(this, game, GameDataGrid, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
        e.Handled = true;
    }

    private void GameGridView_RightClick(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        var props = e.GetCurrentPoint(GameGridView).Properties;
        if (!props.IsRightButtonPressed) return;

        var point = e.GetPosition(GameGridView);
        var item = GameGridView.InputHitTest(point) is Visual hit ? FindParent<ListBoxItem>(hit) : null;
        if (item?.DataContext is not GameCardViewModel game) return;

        GameGridView.SelectedItem = game;
        _gameContextMenuCoordinator.ShowGameContextMenu(this, game, GameGridView, (title, message) => ShowToast(title, message), RefreshAfterSystemConfigurationChangeAsync);
        e.Handled = true;
    }

    #endregion
}
