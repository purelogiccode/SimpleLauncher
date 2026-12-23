using Avalonia.Controls;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window displaying real-time update installation log messages.
/// </summary>
internal partial class UpdateLogWindow : Window
{
    private readonly ILogger _logger;
    private readonly UpdateLogViewModel _viewModel;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdateLogWindow" /> class.
    /// </summary>
    /// <param name="viewModel">The view model providing update log logic.</param>
    /// <param name="logger">The logger used to mirror update log lines to the application log.</param>
    public UpdateLogWindow(UpdateLogViewModel viewModel, ILogger logger)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _logger = logger;
        DataContext = _viewModel;
    }

    /// <summary>
    ///     Appends a log message to the update log display.
    ///     Awaitable (AV-25) so burst callers preserve ordering and observe
    ///     failures; messages for a closed window are dropped silently.
    /// </summary>
    /// <param name="message">The message to append.</param>
    public async Task LogAsync(string message)
    {
        _logger.Information("Update: {Message}", message);

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    if (IsLoaded) _viewModel.AppendLog(message);
                }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
                {
                    // Window closed mid-log - drop the message.
                }
            }).GetTask();
        }
        catch (Exception ex)
        {
            // Dispatcher shut down - drop the message.
            _logger.Debug(ex, "Could not post an update log message to the UI");
        }
    }
}