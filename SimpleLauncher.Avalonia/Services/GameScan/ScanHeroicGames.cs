using System.Text.Json;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans Heroic Games Launcher libraries on Linux (native and Flatpak) for Epic, GOG and
///     Amazon games. The installed-game JSON files are the same records OpenBoxGL reads.
/// </summary>
internal sealed class ScanHeroicGames : IGamePlatformScanner
{
    private static readonly (string Runner, string RelativePath)[] Manifests =
    [
        ("legendary", "legendaryConfig/legendary/installed.json"),
        ("gog", "gog_store/installed.json"),
        ("nile", "nile_config/installed.json")
    ];

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manifestPaths = new List<(string Runner, string Path)>();

        foreach (var root in UnixGamePaths.HeroicConfigRoots())
            manifestPaths.AddRange(Manifests.Select(manifest => (manifest.Runner, Path.Combine(root, manifest.RelativePath))));

        // Standalone legendary installs are used when Heroic is not present.
        manifestPaths.Add(("legendary", Path.Combine(UnixGamePaths.Home, ".config", "legendary", "installed.json")));
        manifestPaths.Add(("legendary", Path.Combine(UnixGamePaths.Home, ".var", "app",
            "com.heroicgameslauncher.hgl", "config", "legendary", "installed.json")));

        foreach (var (runner, path) in manifestPaths.DistinctBy(static manifest => manifest.Path,
                     StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path)) continue;

            string json;
            try
            {
                json = await File.ReadAllTextAsync(path, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logErrors.Information(ex, $"Cannot read Heroic manifest: {path}");
                continue;
            }

            foreach (var game in ParseInstalledGames(json, runner))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(game.Title) || ignoredGameNames.Contains(game.Title)) continue;
                if (!seen.Add($"{game.Runner}:{game.AppId}")) continue;

                var title = StoreGameName.RemoveTrademarks(game.Title);
                var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
                var launchUrl = $"heroic://launch/{game.Runner}/{Uri.EscapeDataString(game.AppId)}";
                await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title, launchUrl);

                var installPath = string.IsNullOrWhiteSpace(game.InstallPath)
                    ? UnixGamePaths.Home
                    : game.InstallPath;
                await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installPath, sanitized,
                    windowsImagesPath, cancellationToken: cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Parses one Heroic/legendary installed-game JSON file. The files are either a JSON array
    ///     of records or an object whose values are records; DLC records are skipped.
    /// </summary>
    internal static List<HeroicGame> ParseInstalledGames(string json, string runner)
    {
        var games = new List<HeroicGame>();
        if (string.IsNullOrWhiteSpace(json)) return games;

        try
        {
            using var document = JsonDocument.Parse(json);
            List<JsonElement> entries = document.RootElement.ValueKind switch
            {
                JsonValueKind.Array => document.RootElement.EnumerateArray().ToList(),
                JsonValueKind.Object => document.RootElement.EnumerateObject()
                    .Select(static property => property.Value)
                    .Where(static value => value.ValueKind == JsonValueKind.Object)
                    .ToList(),
                _ => []
            };

            foreach (var entry in entries)
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                if (GetBool(entry, "is_dlc") || GetBool(entry, "isDlc")) continue;

                var appId = GetString(entry, "app_name", "appName", "product_id", "id");
                var title = GetString(entry, "title", "app_title", "name");
                if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(title)) continue;

                games.Add(new HeroicGame(
                    runner,
                    appId,
                    title,
                    GetString(entry, "install_path", "installPath", "path") ?? string.Empty));
            }
        }
        catch (JsonException)
        {
            return games;
        }

        return games;
    }

    private static string? GetString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }

        return null;
    }

    private static bool GetBool(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>One installed game discovered in a Heroic or legendary manifest.</summary>
    internal readonly record struct HeroicGame(string Runner, string AppId, string Title, string InstallPath);
}
