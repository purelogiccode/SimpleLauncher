using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     OpenEmu-themed window for the EasyMode "Add System" workflow. The content lives in the
///     reusable <see cref="Views.EasyModeView" /> (also embedded by the first-run wizard);
///     this shell owns the ViewModel lifetime and the window chrome.
/// </summary>
internal partial class EasyModeWindow : Window, IDisposable
{
    private readonly ILogger _logger;
    private readonly EasyModeViewModel _viewModel;
    private bool _disposed;

    public EasyModeWindow(EasyModeViewModel viewModel, IFilePickerService filePicker, ILogger logger)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _logger = logger;
        EasyModeViewControl.FilePicker = filePicker;
        EasyModeViewControl.Logger = logger;

        // Set up the close callback so the ViewModel can request window close after successful add
        _viewModel.RequestClose = () => Dispatcher.UIThread.InvokeAsync(Close);
    }

    public void Dispose()
    {
        if (_disposed) return;

        _viewModel.RequestClose = null;
        _viewModel.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private async void Window_Opened(object? sender, EventArgs e)
    {
        try
        {
            _logger.Debug("EasyModeWindow opened; loading EasyMode systems");
            await _viewModel.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "EasyModeWindow load failed");
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _logger.Debug("EasyModeWindow closed");
        Dispose();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        _logger.Debug("EasyModeWindow close button clicked by the user");
        Close();
    }
}
