using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;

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

/// <summary>
///     No-op selected-window screenshot adapter for platforms without Win32 capture.
/// </summary>
internal sealed class UnsupportedSelectedWindowScreenshotService(ILogger logger) : ISelectedWindowScreenshotService
{
    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public Task CaptureAsync(AvaloniaRightClickContext context)
    {
        _ = context;
        // The context-menu entry is hidden outside Windows; this guard keeps any stray caller
        // from creating an empty images folder and showing a misleading "error reported" dialog.
        // Expected platform limitation, so Information (never Warning/Error).
        logger.Information(
            "[TakeScreenshotOfSelectedWindow] Taking a screenshot is only supported on Windows");
        return Task.CompletedTask;
    }
}
