using Avalonia.Controls;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Services.AvaloniaServices;

/// <summary>
///     Avalonia adapter for external URLs and folder links. Uses the active window's
///     <see cref="TopLevel.Launcher" /> through <see cref="ExternalLinkHelper" /> so links are
///     validated and opened cross-platform with the shell fallback.
/// </summary>
internal sealed class AvaloniaExternalLinkService : IExternalLinkService
{
    private readonly IWindowContext _windowContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaExternalLinkService" /> class.
    /// </summary>
    /// <param name="windowContext">The main-window context used to obtain the launcher.</param>
    public AvaloniaExternalLinkService(IWindowContext windowContext)
    {
        _windowContext = windowContext;
    }

    /// <inheritdoc />
    public Task<bool> TryOpenUrlAsync(string? url)
    {
        return ExternalLinkHelper.TryOpenUrlAsync(url, GetTopLevel());
    }

    /// <inheritdoc />
    public Task<bool> TryOpenFolderAsync(string? folderPath)
    {
        return ExternalLinkHelper.TryOpenFolderAsync(folderPath, GetTopLevel());
    }

    private TopLevel? GetTopLevel()
    {
        try
        {
            return _windowContext.PlatformWindow as TopLevel;
        }
        catch (InvalidOperationException)
        {
            // Startup/headless paths can report errors before a window exists; ExternalLinkHelper
            // falls back to shell execution when no TopLevel launcher is available.
            return null;
        }
    }
}
