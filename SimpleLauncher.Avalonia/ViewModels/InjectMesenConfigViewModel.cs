using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Avalonia.InjectConfigWindows;
using SimpleLauncher.Avalonia.Services.InjectEmulatorConfig;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.InjectEmulatorConfig;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     ViewModel for the Mesen emulator configuration injection window.
/// </summary>
internal partial class InjectMesenConfigViewModel : ObservableObject
{
    private readonly EmulatorPathResolver _emulatorPathResolver;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly SettingsManagerService _settings;
    [ObservableProperty] public partial string AspectRatio { get; set; } = null!;

    [ObservableProperty] public partial bool Bilinear { get; set; }

    private string _emulatorPath = null!;
    [ObservableProperty] public partial bool EnableAudio { get; set; }

    [ObservableProperty] public partial bool Fullscreen { get; set; }

    [ObservableProperty] public partial int MasterVolume { get; set; }

    [ObservableProperty] public partial bool PauseInBackground { get; set; }

    [ObservableProperty] public partial bool Rewind { get; set; }

    [ObservableProperty] public partial int RunAhead { get; set; }

    [ObservableProperty] public partial bool ShowBeforeLaunch { get; set; }

    [ObservableProperty] public partial string VideoFilter { get; set; } = null!;

    [ObservableProperty] public partial bool Vsync { get; set; }

    /// <summary>Initializes a new instance of the <see cref="InjectMesenConfigViewModel" />.</summary>
    /// <param name="settings">The settings manager service.</param>
    /// <param name="messageBox">The message box service.</param>
    /// <param name="emulatorPathResolver">The emulator path resolver service.</param>
    /// <param name="logger">The logger instance.</param>
    public InjectMesenConfigViewModel(SettingsManagerService settings, IMessageBoxLibraryService messageBox,
        EmulatorPathResolver emulatorPathResolver, ILogger logger)
    {
        _settings = settings;
        _logger = logger;
        _messageBox = messageBox;
        _emulatorPathResolver = emulatorPathResolver;
    }

    /// <summary>
    ///     Available aspect ratio options for Mesen.
    /// </summary>
    public IList<string> AspectRatioOptions { get; } = ["NoStretching", "4:3", "16:9", "Auto"];

    /// <summary>
    ///     Available video filter options for Mesen.
    /// </summary>
    public IList<string> VideoFilterOptions { get; } = ["None", "NTSC", "CRT", "LCD"];

    /// <summary>
    ///     Gets whether the configuration is being injected from launcher mode.
    /// </summary>
    public bool IsLauncherMode { get; private set; }

    /// <summary>
    ///     Gets whether the emulator should be launched after configuration injection.
    /// </summary>
    public bool ShouldRun { get; private set; }

    /// <summary>
    ///     Requests the user to provide the emulator executable path.
    /// </summary>
    public Func<Task<string?>>? RequestEmulatorPath { get; set; }

    /// <summary>
    ///     Gets the owner window for dialog display.
    /// </summary>
    public Func<Window>? GetOwnerWindow { get; set; }

    /// <summary>
    ///     Initializes the ViewModel with the emulator path and launcher mode.
    /// </summary>
    /// <param name="emulatorPath">The file path to the Mesen emulator executable.</param>
    /// <param name="isLauncherMode">Whether the configuration is being injected from launcher mode.</param>
    public void Initialize(string? emulatorPath, bool isLauncherMode)
    {
        _emulatorPath = emulatorPath!;
        IsLauncherMode = isLauncherMode;
        LoadSettings();
    }

    /// <summary>
    ///     Raised when the window should be closed.
    /// </summary>
    public event EventHandler CloseRequested = null!;

    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void LoadSettings()
    {
        Fullscreen = _settings.Mesen.Fullscreen;
        Vsync = _settings.Mesen.Vsync;
        AspectRatio = _settings.Mesen.AspectRatio;
        Bilinear = _settings.Mesen.Bilinear;
        VideoFilter = _settings.Mesen.VideoFilter;
        EnableAudio = _settings.Mesen.EnableAudio;
        MasterVolume = _settings.Mesen.MasterVolume;
        Rewind = _settings.Mesen.Rewind;
        RunAhead = _settings.Mesen.RunAhead;
        PauseInBackground = _settings.Mesen.PauseInBackground;
        ShowBeforeLaunch = _settings.Mesen.ShowSettingsBeforeLaunch;
    }

    private void SaveSettings()
    {
        _settings.Mesen.Fullscreen = Fullscreen;
        _settings.Mesen.Vsync = Vsync;
        _settings.Mesen.AspectRatio = AspectRatio;
        _settings.Mesen.Bilinear = Bilinear;
        _settings.Mesen.VideoFilter = VideoFilter;
        _settings.Mesen.EnableAudio = EnableAudio;
        _settings.Mesen.MasterVolume = MasterVolume;
        _settings.Mesen.Rewind = Rewind;
        _settings.Mesen.RunAhead = RunAhead;
        _settings.Mesen.PauseInBackground = PauseInBackground;
        _settings.Mesen.ShowSettingsBeforeLaunch = ShowBeforeLaunch;
        _ = _settings.SaveAsync();
    }

    private async Task<string?> EnsureEmulatorPathAsync()
    {
        if (!string.IsNullOrEmpty(_emulatorPath) && File.Exists(_emulatorPath)) return _emulatorPath;

        var resolved = _emulatorPathResolver.TryFindEmulatorPath("Mesen", _logger);
        if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
        {
            _emulatorPath = resolved;
            return _emulatorPath;
        }

        await _messageBox.ShowAsync(UserDialogRequest.Error("Mesenemulatornotfound", "EmulatorNotFound"));

        if (RequestEmulatorPath is not { } request) return null;

        var result = await request();
        if (string.IsNullOrEmpty(result)) return null;

        _emulatorPath = result;
        return _emulatorPath;
    }

    private async Task<bool> InjectConfigAsync()
    {
        var path = await EnsureEmulatorPathAsync();
        if (string.IsNullOrEmpty(path))
            throw new OperationCanceledException("User cancelled emulator path selection.");

        try
        {
            MesenConfigurationService.InjectSettings(path, _settings, _logger);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Error(ex, $"Mesen configuration injection failed for path: {path}");
            return false;
        }
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        SaveSettings();
        try
        {
            if (await InjectConfigAsync())
            {
                ShouldRun = true;
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtoinjectconfiguration", "Error"));
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            var emulatorName = InjectionErrorHandler.GetEmulatorName(_emulatorPath, typeof(InjectMesenConfigWindow));
            var window = GetOwnerWindow?.Invoke();
            InjectionErrorHandler.HandleRunButtonFailure(_logger, ex, emulatorName, _emulatorPath, window,
                _messageBox);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        SaveSettings();
        try
        {
            if (await InjectConfigAsync())
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info("MesenConfigurationSavedSuccessfully", "Success"));
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtoinjectconfiguration", "Error"));
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            var emulatorName = InjectionErrorHandler.GetEmulatorName(_emulatorPath, typeof(InjectMesenConfigWindow));
            var window = GetOwnerWindow?.Invoke();
            InjectionErrorHandler.HandleSaveButtonFailure(_logger, ex, emulatorName, _emulatorPath, window,
                _messageBox);
        }
    }
}
