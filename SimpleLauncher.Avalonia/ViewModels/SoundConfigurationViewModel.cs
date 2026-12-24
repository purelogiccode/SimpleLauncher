using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.FileCopy;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     ViewModel for the sound configuration window.
/// </summary>
internal partial class SoundConfigurationViewModel : ObservableObject
{
    private const string DefaultNotificationSound = "click.mp3";
    private static readonly string AudioFolderPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audio");
    private readonly IFilePickerService _filePicker;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly PlaySoundEffects _playSoundEffects;
    private readonly SettingsManagerService _settings;

    [ObservableProperty] public partial bool EnableNotificationSound { get; set; }

    [ObservableProperty] public partial bool IsSoundControlsEnabled { get; set; }

    [ObservableProperty] public partial string NotificationSoundFile { get; set; }

    /// <summary>Initializes a new instance of the <see cref="SoundConfigurationViewModel" /> class.</summary>
    /// <param name="settings">The settings manager for reading and saving sound configuration.</param>
    /// <param name="playSoundEffects">The sound effects service for playing notification sounds.</param>
    /// <param name="logErrors">The logger for recording errors.</param>
    /// <param name="messageBox">The message box service for displaying dialogs.</param>
    /// <param name="resourceProvider">The resource provider for localized strings.</param>
    /// <param name="filePicker">The file picker used to choose a notification sound.</param>
    public SoundConfigurationViewModel(SettingsManagerService settings, PlaySoundEffects playSoundEffects,
        ILogger logErrors, IMessageBoxLibraryService messageBox, IResourceProvider resourceProvider,
        IFilePickerService filePicker)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _playSoundEffects = playSoundEffects ?? throw new ArgumentNullException(nameof(playSoundEffects));
        _logger = logErrors ?? throw new ArgumentNullException(nameof(logErrors));
        _messageBox = messageBox;
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _ = resourceProvider;
        EnableNotificationSound = _settings.EnableNotificationSound;
        NotificationSoundFile = _settings.CustomNotificationSoundFile;
        IsSoundControlsEnabled = EnableNotificationSound;
    }

    /// <summary>Event raised when settings have been saved.</summary>
    public event EventHandler SaveCompleted = null!;

    /// <summary>Event raised when the window should be closed.</summary>
    public event EventHandler CloseRequested = null!;

    partial void OnEnableNotificationSoundChanged(bool value)
    {
        IsSoundControlsEnabled = value;
    }

    [RelayCommand]
    private async Task ChooseSoundFileAsync()
    {
        var sourceFilePath = await _filePicker.OpenFileAsync("Select Notification Sound File",
            "MP3 files (*.mp3)|*.mp3|All files (*.*)|*.*");
        if (string.IsNullOrEmpty(sourceFilePath)) return;

        try
        {
            var chosenFileName = Path.GetFileName(sourceFilePath);
            var destinationFilePath = Path.Combine(AudioFolderPath, chosenFileName);

            if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(destinationFilePath),
                    StringComparison.OrdinalIgnoreCase))
            {
                SafeFileCopy.CopyOverwrite(sourceFilePath, destinationFilePath);
            }

            NotificationSoundFile = chosenFileName;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error choosing or copying sound file");
            await _messageBox.ShowAsync(UserDialogRequest.Warning(UserDialogText.Localized("errorSettingSoundFile"), UserDialogText.Localized("Warning")));
        }
    }

    [RelayCommand]
    private Task PlayCurrentSoundAsync()
    {
        switch (EnableNotificationSound)
        {
            case true when !string.IsNullOrWhiteSpace(NotificationSoundFile):
                _playSoundEffects.PlayConfiguredSound(NotificationSoundFile);
                break;
            case false:
                return _messageBox.ShowAsync(UserDialogRequest.Info("NotificationSoundIsDisable", "Info"));
            default:
                return _messageBox.ShowAsync(UserDialogRequest.Warning("NoSoundFileSelectedWarning", "Warning"));
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void ResetToDefault()
    {
        EnableNotificationSound = true;
        NotificationSoundFile = DefaultNotificationSound;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        _settings.EnableNotificationSound = EnableNotificationSound;
        _settings.CustomNotificationSoundFile = NotificationSoundFile;
        await _settings.SaveAsync();

        await _messageBox.ShowAsync(UserDialogRequest.Info("SettingsSavedSuccessfully", "Info"));

        SaveCompleted?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
