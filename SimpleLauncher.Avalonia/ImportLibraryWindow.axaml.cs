using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.FrontendImport;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.FrontendImport;
using ILogger = Serilog.ILogger;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Lets the user preview and import a LaunchBox, ES-DE or Playnite library. The
///     window closes with <c>true</c> when an import completed so the main window can
///     refresh its systems and game lists.
/// </summary>
internal partial class ImportLibraryWindow : Window
{
    private readonly IFilePickerService _filePicker;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly FrontendImportService _service;
    private bool _busy;
    private FrontendImportPreview? _preview;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ImportLibraryWindow" /> class.
    /// </summary>
    public ImportLibraryWindow(FrontendImportService service, IFilePickerService filePicker,
        IMessageBoxLibraryService messageBox, LocalizationService localization, ILogger logger)
    {
        InitializeComponent();
        _service = service;
        _filePicker = filePicker;
        _messageBox = messageBox;
        _localization = localization;
        _logger = logger;

        SourceComboBox.SelectionChanged += SourceComboBox_SelectionChanged;
        CopyCoversCheckBox.IsCheckedChanged += (_, _) => ResetPreview();
        ImportFavoritesCheckBox.IsCheckedChanged += (_, _) => ResetPreview();
        ImportHistoryCheckBox.IsCheckedChanged += (_, _) => ResetPreview();
        Closing += ImportLibraryWindow_Closing;
        SourceComboBox_SelectionChanged(this, null!);
    }

    /// <summary>
    ///     Keeps the window open while a preview/import is running; closing mid-import left the
    ///     background write running and then tried to show its result on a closed window.
    /// </summary>
    private void ImportLibraryWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_busy) e.Cancel = true;
    }

    private void SourceComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        RomRootRow.IsVisible = SelectedSource == FrontendImportSource.EsDe;
        ResetPreview();
    }

    private void PathBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        ResetPreview();
    }

    private FrontendImportSource SelectedSource => SourceComboBox.SelectedIndex switch
    {
        1 => FrontendImportSource.EsDe,
        2 => FrontendImportSource.Playnite,
        _ => FrontendImportSource.LaunchBox
    };

    private void ResetPreview()
    {
        if (SystemsList is null || ImportButton is null || StatusTextBlock is null) return;

        _preview = null;
        SystemsList.ItemsSource = null;
        ImportButton.IsEnabled = false;
        if (!_busy) StatusTextBlock.Text = "";
    }

    private async void BrowseDataFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _filePicker.OpenFolderAsync(L("ImportLibrary.SelectFolder",
                "Select the frontend data folder"));
            if (!string.IsNullOrWhiteSpace(folder)) DataPathBox.Text = folder;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to open the frontend data folder picker");
        }
    }

    private async void BrowseRomRoot_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _filePicker.OpenFolderAsync(L("ImportLibrary.SelectRomFolder",
                "Select the ES-DE ROM folder"));
            if (!string.IsNullOrWhiteSpace(folder)) RomRootBox.Text = folder;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to open the ES-DE ROM folder picker");
        }
    }

    private async void PreviewButton_ClickAsync(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;

        try
        {
            SetBusy(true, L("ImportLibrary.Preview", "Preview"));
            var options = BuildOptions();
            if (string.IsNullOrWhiteSpace(options.DataPath))
            {
                StatusTextBlock.Text = L("ImportLibrary.SelectFolder", "Select the frontend data folder");
                return;
            }

            _preview = await _service.PreviewAsync(options);
            SystemsList.ItemsSource = _preview.Systems
                .Select(system => $"{system.SystemName} — {system.GameCount} {L("Games", "Games")}")
                .ToList();

            var summary = string.Format(CultureInfo.CurrentCulture,
                L("ImportLibrary.Summary", "{0} systems, {1} games"),
                _preview.Systems.Count, _preview.TotalGames);
            if (_preview.Warnings.Count > 0)
                summary += $" ({_preview.Warnings.Count} {L("ImportLibrary.Warnings", "warnings")})";
            StatusTextBlock.Text = _preview.TotalGames == 0
                ? L("ImportLibrary.NoGames", "No games were found.")
                : summary;
            ImportButton.IsEnabled = _preview.TotalGames > 0;
        }
        catch (Exception ex)
        {
            LogImportFailure(ex, "Failed to preview the imported frontend library");
            _preview = null;
            ImportButton.IsEnabled = false;
            await _messageBox.ShowAsync(UserDialogRequest.Compose(ex.Message,
                L("Import.Error", "Import Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ImportButton_ClickAsync(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_preview is null || _preview.TotalGames == 0)
        {
            PreviewButton_ClickAsync(sender, e);
            return;
        }

        try
        {
            SetBusy(true, L("ImportLibrary.Import", "Import"));
            var options = BuildOptions();
            var progress = new Progress<FrontendImportProgress>(update =>
                StatusTextBlock.Text = update.Total > 0
                    ? $"{update.Message} ({update.Current}/{update.Total})"
                    : update.Message);
            var result = await Task.Run(() => _service.ImportAsync(_preview, options, progress));

            var body = string.Format(CultureInfo.CurrentCulture,
                L("ImportLibrary.CompleteBody",
                    "Added {0} systems and updated {1}. Imported {2} games, {3} covers, {4} favorites and {5} history entries."),
                result.SystemsCreated, result.SystemsUpdated, result.GamesSeen, result.CoversCopied,
                result.FavoritesImported, result.HistoryImported);
            if (result.Warnings.Count > 0)
                body += $"\n\n{L("ImportLibrary.Warnings", "Warnings")}:\n" +
                        string.Join("\n", result.Warnings.Take(8));

            await _messageBox.ShowAsync(UserDialogRequest.Compose(body, L("Import.Complete", "Import Complete")));
            // Clear the busy guard before closing: Closing cancels programmatic Close(true)
            // while _busy is true, which previously left the dialog open after a successful import.
            SetBusy(false);
            Close(true);
        }
        catch (Exception ex)
        {
            LogImportFailure(ex, "Failed to import the frontend library");
            await _messageBox.ShowAsync(UserDialogRequest.Compose(ex.Message, L("Import.Error", "Import Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    ///     Logs an import failure. A missing LaunchBox, ES-DE or Playnite folder/database is a
    ///     user-input problem (the wrong folder was selected), so it is logged at Information and
    ///     never reported as an application bug.
    /// </summary>
    private void LogImportFailure(Exception exception, string message)
    {
        if (FrontendImportService.IsUserInputError(exception))
            _logger.Information(exception, message);
        else
            _logger.Error(exception, message);
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private FrontendImportOptions BuildOptions()
    {
        return new FrontendImportOptions
        {
            Source = SelectedSource,
            DataPath = DataPathBox.Text?.Trim() ?? "",
            RomRoot = string.IsNullOrWhiteSpace(RomRootBox.Text) ? null : RomRootBox.Text.Trim(),
            CopyCovers = CopyCoversCheckBox.IsChecked == true,
            ImportFavorites = ImportFavoritesCheckBox.IsChecked == true,
            ImportPlayHistory = ImportHistoryCheckBox.IsChecked == true
        };
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        SourceComboBox.IsEnabled = !busy;
        DataPathBox.IsEnabled = !busy;
        RomRootBox.IsEnabled = !busy;
        BrowseDataFolderButton.IsEnabled = !busy;
        BrowseRomRootButton.IsEnabled = !busy;
        CopyCoversCheckBox.IsEnabled = !busy;
        ImportFavoritesCheckBox.IsEnabled = !busy;
        ImportHistoryCheckBox.IsEnabled = !busy;
        PreviewButton.IsEnabled = !busy;
        ImportButton.IsEnabled = !busy && _preview is { TotalGames: > 0 };
        CloseButton.IsEnabled = !busy;
        if (!string.IsNullOrWhiteSpace(message)) StatusTextBlock.Text = message;
    }

    private string L(string key, string fallback)
    {
        return _localization.GetString(key, fallback);
    }
}
