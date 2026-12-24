using SimpleLauncher.Avalonia.Interfaces;

namespace SimpleLauncher.Avalonia.Services.TakeScreenshot;

/// <summary>
///     No-op global hotkey adapter for platforms without a system-wide F8 hotkey.
/// </summary>
internal sealed class UnsupportedGlobalHotkeyService : IGlobalHotkeyService
{
    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsRegistered => false;

    /// <inheritdoc />
    public Func<Task>? F8Pressed { get; set; }

    /// <inheritdoc />
    public void Initialize()
    {
        // Global hotkeys are only implemented on Windows; nothing to register.
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Nothing to release.
    }
}

/// <summary>
///     No-op screenshot adapter for platforms without active-window capture.
/// </summary>
internal sealed class UnsupportedActiveWindowScreenshotService : IActiveWindowScreenshotService
{
    /// <inheritdoc />
    public Task CaptureActiveWindowAsync()
    {
        return Task.CompletedTask;
    }
}
