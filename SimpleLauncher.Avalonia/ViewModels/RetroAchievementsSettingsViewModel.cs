using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     ViewModel for the RetroAchievements settings window.
/// </summary>
internal partial class RetroAchievementsSettingsViewModel : ObservableObject
{
    private readonly IRetroAchievementsEmulatorConfiguratorService _configurator;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly RetroAchievementsService _raService;
    private readonly SettingsManagerService _settings;
    [ObservableProperty] public partial string ApiKey { get; set; }

    [ObservableProperty] public partial string Password { get; set; }

    [ObservableProperty] public partial string Username { get; set; }

    /// <summary>Initializes a new instance of the <see cref="RetroAchievementsSettingsViewModel" />.</summary>
    /// <param name="settings">The settings manager service.</param>
    /// <param name="logErrors">The logger instance.</param>
    /// <param name="messageBox">The message box service.</param>
    /// <param name="raService">The RetroAchievements service.</param>
    /// <param name="configurator">The emulator configurator service for RetroAchievements integration.</param>
    public RetroAchievementsSettingsViewModel(SettingsManagerService settings, ILogger logErrors,
        IMessageBoxLibraryService messageBox, RetroAchievementsService raService,
        IRetroAchievementsEmulatorConfiguratorService configurator)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logErrors;
        _messageBox = messageBox;
        _raService = raService;
        _configurator = configurator;
        Username = _settings.RaUsername;
        ApiKey = _settings.RaApiKey;
        Password = _settings.RaPassword;
    }

    /// <summary>Event raised to request the emulator executable path from the view.</summary>
    public Func<Task<string?>>? RequestExePath { get; set; }

    /// <summary>
    ///     Whether the Emulator Integration section is shown. The configurator writes the
    ///     Windows config locations of each emulator, so the section is Windows-only (LB-08).
    /// </summary>
    public bool IsEmulatorIntegrationVisible { get; } = OperatingSystem.IsWindows();

    /// <summary>Delegate that opens a URL in the browser; wired by the view so unit tests never launch a browser.</summary>
    public Action<string>? OpenInBrowser { get; set; }

    /// <summary>Event raised when settings have been saved successfully.</summary>
    public event EventHandler SaveCompleted = null!;

    /// <summary>Event raised when the window should be closed without saving.</summary>
    public event EventHandler CloseRequested = null!;

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            ClearSessionTokenWhenCredentialsChanged();
            _settings.RaUsername = Username.Trim();
            _settings.RaApiKey = ApiKey;
            _settings.RaPassword = Password;
            await _settings.SaveAsync();

            OpenInBrowser?.Invoke("https://retroachievements.org/controlpanel.php");

            SaveCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error saving RetroAchievements settings");
            await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ConfigureEmulatorAsync(string emulatorName)
    {
        try
        {
            var username = Username.Trim();
            var password = Password;

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("EnterUsernamePassword", "MissingInformation"));
                return;
            }

            SaveCurrentSettings();

            var token = _settings.RaToken;
            if (!string.Equals(emulatorName, "RetroArch", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(token) || string.IsNullOrWhiteSpace(_settings.RaApiKey))
                {
                    token = await _raService.GetSessionTokenAsync(username, password);

                    if (!string.IsNullOrEmpty(token))
                    {
                        _settings.RaToken = token;
                        await _settings.SaveAsync();
                    }
                    else
                    {
                        await _messageBox.ShowAsync(UserDialogRequest.Error("FailedtologintoRetroAchievements", "LoginFailed"));
                        return;
                    }
                }
            }

            if (RequestExePath is not { } request) return;

            var exePath = await request();
            if (string.IsNullOrEmpty(exePath)) return;

            var success = false;
            try
            {
                switch (emulatorName)
                {
                    case "RetroArch": success = _configurator.ConfigureRetroArch(exePath, username, password); break;
                    case "PCSX2": success = _configurator.ConfigurePcsx2(exePath, username, token); break;
                    case "DuckStation": success = _configurator.ConfigureDuckStation(exePath, username, token); break;
                    case "PPSSPP": success = _configurator.ConfigurePpspp(exePath, username, token); break;
                    case "Dolphin": success = _configurator.ConfigureDolphin(exePath, username, token); break;
                    case "Flycast": success = _configurator.ConfigureFlycast(exePath, username, token); break;
                    case "BizHawk": success = _configurator.ConfigureBizHawk(exePath, username, token); break;
                }

                if (success)
                    await _messageBox.ShowAsync(UserDialogRequest.Info("Emulatorconfiguredsuccessfullyfor", "Success"));
                else
                    await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtoconfiguretheemulator", "ConfigurationFailed"));
            }
            catch (Exception ex)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhileconfiguringtheemulator", "Error"));
                _logger.Error(ex, $"Failed to configure {emulatorName}.");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in ConfigureEmulator method");
        }
    }

    private void SaveCurrentSettings()
    {
        ClearSessionTokenWhenCredentialsChanged();
        _settings.RaUsername = Username.Trim();
        _settings.RaApiKey = ApiKey;
        _settings.RaPassword = Password;
        _ = _settings.SaveAsync();
    }

    /// <summary>
    ///     Clears the stored RetroAchievements session token when the credentials changed, so
    ///     the previous account's token is never written into an emulator configuration.
    /// </summary>
    private void ClearSessionTokenWhenCredentialsChanged()
    {
        if (!string.Equals(_settings.RaUsername, Username.Trim(), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_settings.RaApiKey, ApiKey, StringComparison.Ordinal))
        {
            _settings.RaToken = "";
        }
    }
}
