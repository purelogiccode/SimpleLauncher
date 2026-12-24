using System.Text.Json;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans macOS GOG installs. GOG for Mac drops plain <c>.app</c> bundles into
///     /Applications and marks them with <c>Contents/Resources/goggame-*.info</c>; the JSON
///     supplies the real display name and the stable GOG catalog id.
/// </summary>
internal sealed class ScanMacGogGames : IGamePlatformScanner
{
    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS()) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in UnixGamePaths.MacApplicationRoots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] apps;
            try
            {
                apps = Directory.GetDirectories(root, "*.app", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var app in apps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var infoPath = FindGogInfo(app);
                if (infoPath is null) continue;

                try
                {
                    var json = await File.ReadAllTextAsync(infoPath, cancellationToken);
                    using var document = JsonDocument.Parse(json);
                    var gameId = GetString(document.RootElement, "gameId");
                    var name = GetString(document.RootElement, "name");
                    if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(name)) continue;
                    if (ignoredGameNames.Contains(name) || !seen.Add(gameId)) continue;

                    var title = StoreGameName.RemoveTrademarks(name);
                    await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title,
                        StoreShortcutWriter.FileUrl(app));

                    var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, app, sanitized,
                        windowsImagesPath, cancellationToken: cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    logErrors.Information(ex, $"Cannot read GOG macOS manifest: {infoPath}");
                }
            }
        }
    }

    /// <summary>Returns true when the bundle carries a GOG <c>goggame-*.info</c> marker.</summary>
    internal static bool HasGogMarker(string appPath)
    {
        return FindGogInfo(appPath) is not null;
    }

    private static string? FindGogInfo(string appPath)
    {
        var resources = Path.Combine(appPath, "Contents", "Resources");
        try
        {
            return Directory.Exists(resources)
                ? Directory.GetFiles(resources, "goggame-*.info", SearchOption.TopDirectoryOnly).FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }
}
