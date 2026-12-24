namespace SimpleLauncher.Avalonia.Interfaces;

/// <summary>
///     Platform adapter for capturing a screenshot of the active window.
/// </summary>
public interface IActiveWindowScreenshotService
{
    /// <summary>
    ///     Captures the foreground window and saves it as a PNG screenshot.
    /// </summary>
    Task CaptureActiveWindowAsync();
}
