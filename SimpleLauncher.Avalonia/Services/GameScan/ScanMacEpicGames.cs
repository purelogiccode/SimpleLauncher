using System.Text.Json;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans Epic Games Launcher manifests on macOS. The launcher stores the same
///     <c>.item</c> manifests as on Windows, but under <c>~/Library/Application Support</c>.
/// </summary>
internal sealed class ScanMacEpicGames : IGamePlatformScanner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS()) return;

        var manifestsDirectory = Path.Combine(UnixGamePaths.Home, "Library", "Application Support", "Epic",
            "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifestsDirectory)) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] files;
        try
        {
            files = Directory.GetFiles(manifestsDirectory, "*.item");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanEpicGames.EpicManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ScanEpicGames.EpicManifest>(
                    await File.ReadAllTextAsync(file, cancellationToken), JsonOptions);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                logErrors.Information(ex, $"Cannot read Epic macOS manifest: {file}");
                continue;
            }

            if (manifest is null || manifest.IsIncompleteInstall || string.IsNullOrWhiteSpace(manifest.AppName))
                continue;
            if (!ScanEpicGames.IsGameManifest(manifest)) continue;

            var installLocation = manifest.InstallLocation;
            if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation)) continue;
            if (!seen.Add(manifest.AppName)) continue;

            var title = StoreGameName.RemoveTrademarks(string.IsNullOrWhiteSpace(manifest.DisplayName)
                ? Path.GetFileName(installLocation.TrimEnd(Path.DirectorySeparatorChar))
                : manifest.DisplayName);
            if (string.IsNullOrWhiteSpace(title) || ignoredGameNames.Contains(title)) continue;

            var launchUrl = BuildLaunchUrl(manifest, installLocation);
            if (launchUrl is null) continue;

            await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title, launchUrl);
            var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
            await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installLocation, sanitized,
                windowsImagesPath, cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    ///     Prefers launching the game's own <c>.app</c> bundle (no Epic client dependency);
    ///     otherwise uses the Epic launcher protocol.
    /// </summary>
    internal static string? BuildLaunchUrl(ScanEpicGames.EpicManifest manifest, string installLocation)
    {
        if (!string.IsNullOrWhiteSpace(manifest.LaunchExecutable))
        {
            var appIndex = manifest.LaunchExecutable.IndexOf(".app", StringComparison.OrdinalIgnoreCase);
            if (appIndex >= 0)
            {
                var relative = manifest.LaunchExecutable[..(appIndex + 4)].TrimStart('/');
                var appPath = Path.Combine(installLocation, relative);
                if (Directory.Exists(appPath)) return StoreShortcutWriter.FileUrl(appPath);
            }
        }

        if (string.IsNullOrWhiteSpace(manifest.AppName)) return null;
        return !string.IsNullOrWhiteSpace(manifest.CatalogItemId)
            ? $"com.epicgames.launcher://apps/{manifest.CatalogItemId}%3A{manifest.AppName}?action=launch&silent=true"
            : $"com.epicgames.launcher://apps/{manifest.AppName}?action=launch&silent=true";
    }
}
