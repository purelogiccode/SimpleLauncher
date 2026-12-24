using System.Diagnostics;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Core.Services.PlatformServices;

/// <summary>
///     Minimal <see cref="IExternalLinkService" /> fallback using the operating system shell.
///     The Avalonia host registers its window-aware launcher adapter instead; this fallback keeps
///     Core services safe when constructed directly in tests.
/// </summary>
internal sealed class SystemExternalLinkService : IExternalLinkService
{
    /// <inheritdoc />
    public Task<bool> TryOpenUrlAsync(string? url)
    {
        if (!IsSafeHttpUrl(url)) return Task.FromResult(false);
        return Task.FromResult(TryShellOpen(url!.Trim()));
    }

    /// <inheritdoc />
    public Task<bool> TryOpenFolderAsync(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return Task.FromResult(false);
        return Task.FromResult(TryShellOpen(folderPath));
    }

    private static bool IsSafeHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
               (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryShellOpen(string pathOrUrl)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = pathOrUrl,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
