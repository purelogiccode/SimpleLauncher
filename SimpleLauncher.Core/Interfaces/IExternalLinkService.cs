namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Opens validated external URLs and filesystem folders through the host platform's
///     shell/file-manager adapter. Implementations return <see langword="false" /> for invalid
///     inputs or launch failures instead of throwing so callers can surface localized feedback.
/// </summary>
public interface IExternalLinkService
{
    /// <summary>
    ///     Opens an absolute HTTP(S) URL with the host's default browser.
    /// </summary>
    /// <param name="url">The URL to open; non-HTTP(S) or relative values are rejected.</param>
    /// <returns><see langword="true" /> when the URL was launched; otherwise <see langword="false" />.</returns>
    Task<bool> TryOpenUrlAsync(string? url);

    /// <summary>
    ///     Opens an existing folder with the host's file manager.
    /// </summary>
    /// <param name="folderPath">The folder path to open.</param>
    /// <returns><see langword="true" /> when the folder was opened; otherwise <see langword="false" />.</returns>
    Task<bool> TryOpenFolderAsync(string? folderPath);
}
