using Avalonia.Controls;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window displaying application information, version, and credits.
/// </summary>
internal partial class AboutWindow : Window
{
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AboutWindow" /> class.
    /// </summary>
    /// <param name="viewModel">The view model providing about-window logic.</param>
    /// <param name="updateHistoryWindow">The window showing the update history.</param>
    /// <param name="logger">The logger for view diagnostics.</param>
    public AboutWindow(AboutViewModel viewModel, UpdateHistoryWindow updateHistoryWindow, ILogger logger)
    {
        InitializeComponent();

        _logger = logger;
        viewModel.CloseRequested += (_, _) => Close();
        viewModel.OpenUpdateHistoryRequested += async (_, _) =>
        {
            try
            {
                await updateHistoryWindow.ShowDialog(this);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to open update history window");
            }
        };
        viewModel.GetOwnerWindow = () => this;

        DataContext = viewModel;
    }
}