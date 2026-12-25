using SimpleLauncher.Avalonia.Models;

namespace SimpleLauncher.Avalonia.Interfaces;

/// <summary>
///     Platform adapter for the context-menu "Take Screenshot" workflow: launches the
///     selected game, waits for its window to appear, lets the user pick the window,
///     captures it into the system's image folder, and refreshes the game list.
/// </summary>
internal interface ISelectedWindowScreenshotService
{
    /// <summary>
    ///     Gets whether selected-window screenshots are supported on this platform.
    /// </summary>
    bool IsSupported { get; }

    /// <summary>
    ///     Runs the selected-window screenshot flow for the game in <paramref name="context" />.
    /// </summary>
    /// <param name="context">The context menu context for the selected game.</param>
    Task CaptureAsync(AvaloniaRightClickContext context);
}
