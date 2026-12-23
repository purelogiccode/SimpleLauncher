using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.CheckPaths;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window for configuring RetroAchievements credentials and settings.
/// </summary>
internal partial class RetroAchievementsSettingsWindow : Window
{
    private readonly EventHandler _closeRequestedHandler;
    private readonly IFilePickerService _filePicker;
    private readonly ILogger _logger;
    private readonly EventHandler _saveCompletedHandler;
    private readonly RetroAchievementsSettingsViewModel _viewModel;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RetroAchievementsSettingsWindow" /> class.
    /// </summary>
    /// <param name="viewModel">The view model providing settings logic.</param>
    /// <param name="filePicker">The file picker used to choose an emulator executable.</param>
    /// <param name="logger">The logger for view diagnostics.</param>
    public RetroAchievementsSettingsWindow(RetroAchievementsSettingsViewModel viewModel,
        IFilePickerService filePicker, ILogger logger)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _filePicker = filePicker;
        _logger = logger;

        _saveCompletedHandler = (_, _) => Close();

        _closeRequestedHandler = (_, _) => Close();

        _viewModel.SaveCompleted += _saveCompletedHandler;
        _viewModel.CloseRequested += _closeRequestedHandler;
        _viewModel.RequestExePath += OnRequestExePathAsync;
        _viewModel.OpenInBrowser = OpenControlPanel;

        Closing += (_, _) =>
        {
            _viewModel.SaveCompleted -= _saveCompletedHandler;
            _viewModel.CloseRequested -= _closeRequestedHandler;
            _viewModel.RequestExePath -= OnRequestExePathAsync;
        };

        ApiKeyPasswordBox.TextChanged += (_, _) => _viewModel.ApiKey = ApiKeyPasswordBox.Text ?? "";
        RaPasswordPasswordBox.TextChanged += (_, _) => _viewModel.Password = RaPasswordPasswordBox.Text ?? "";

        Opened += (_, _) =>
        {
            ApiKeyPasswordBox.Text = _viewModel.ApiKey;
            RaPasswordPasswordBox.Text = _viewModel.Password;
        };

        DataContext = _viewModel;
    }

    private async Task<string?> OnRequestExePathAsync()
    {
        return await _filePicker.OpenFileAsync("Select Emulator Executable", ExecutableFileFilter.ForEmulator());
    }

    private void OpenControlPanel_Click(object? sender, RoutedEventArgs e)
    {
        OpenControlPanel("https://retroachievements.org/controlpanel.php");
    }

    private void OpenControlPanel(string url)
    {
        _ = OpenControlPanelAsync(url);
    }

    private async Task OpenControlPanelAsync(string url)
    {
        try
        {
            // AV-15: validate the http(s) scheme and open via the cross-platform
            // launcher instead of assuming Windows shell-execute.
            if (!await ExternalLinkHelper.TryOpenUrlAsync(url, GetTopLevel(this)))
                _logger.Debug("Failed to open RetroAchievements control panel: invalid or unreachable URL");
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to open RetroAchievements control panel");
        }
    }
}