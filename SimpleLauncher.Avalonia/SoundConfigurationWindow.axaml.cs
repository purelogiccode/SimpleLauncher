using Avalonia.Controls;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window for configuring sound and notification settings.
/// </summary>
internal partial class SoundConfigurationWindow : Window
{
    private readonly EventHandler _saveCompletedHandler;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SoundConfigurationWindow" /> class.
    /// </summary>
    /// <param name="viewModel">The view model providing sound configuration logic.</param>
    public SoundConfigurationWindow(SoundConfigurationViewModel viewModel)
    {
        InitializeComponent();

        _saveCompletedHandler = (_, _) => Close();

        viewModel.SaveCompleted += _saveCompletedHandler;
        viewModel.CloseRequested += OnCloseRequested;

        Closing += (_, _) =>
        {
            viewModel.SaveCompleted -= _saveCompletedHandler;
            viewModel.CloseRequested -= OnCloseRequested;
        };

        DataContext = viewModel;
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }
}