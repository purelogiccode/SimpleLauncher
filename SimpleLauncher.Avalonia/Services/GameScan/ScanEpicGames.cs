using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Epic Games Store games and creates shortcuts for them.
/// </summary>
internal class ScanEpicGames : IGamePlatformScanner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    ///     Scans the Epic Games launcher manifests and creates shortcuts for installed games.
    /// </summary>
    /// <param name="gameScannerService">The scanner service providing shared helpers.</param>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="windowsRomsPath">The directory where game shortcuts are created.</param>
    /// <param name="windowsImagesPath">The directory where game images are stored.</param>
    /// <param name="ignoredGameNames">The set of game names to skip.</param>
    /// <param name="cancellationToken">A token that cancels the scan between store entries and downloads.</param>
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var allUsersPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic");
            var manifestsPath = Path.Combine(allUsersPath, "EpicGamesLauncher", "Data", "Manifests");

            // Playnite treats manifests as the source of truth: they carry the display name,
            // launch executable, catalog namespace/item id and the DLC/plugin categories.
            // LauncherInstalled.dat is only used to repair a stale manifest location.
            var installedApps = await ReadLauncherInstalledAsync(allUsersPath, logErrors, cancellationToken);
            var manifests = await ReadManifestsAsync(manifestsPath, logErrors, cancellationToken);
            var processedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var manifest in manifests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (string.IsNullOrEmpty(manifest.AppName) || !IsGameManifest(manifest)) continue;

                    var installLocation = manifest.InstallLocation;
                    if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation))
                    {
                        // The manifest location can be stale after a manual move; the launcher
                        // list usually keeps the correct one.
                        if (installedApps.TryGetValue(manifest.AppName, out var installedApp))
                            installLocation = installedApp.InstallLocation;
                    }

                    if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation)) continue;
                    if (!processedApps.Add(manifest.AppName)) continue;

                    var displayName = string.IsNullOrWhiteSpace(manifest.DisplayName)
                        ? Path.GetFileName(installLocation.TrimEnd(Path.DirectorySeparatorChar))
                        : manifest.DisplayName;
                    displayName = StoreGameName.RemoveTrademarks(displayName);
                    if (string.IsNullOrEmpty(displayName) || ignoredGameNames.Contains(displayName)) continue;

                    await CreateEpicShortcutAsync(gameScannerService, logErrors, displayName, manifest.AppName,
                        installLocation, manifest.LaunchExecutable, manifest.CatalogNamespace, manifest.CatalogItemId,
                        windowsRomsPath, windowsImagesPath, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A locked destination shortcut/cover is an expected environment condition;
                    // keep scanning the remaining games instead of aborting the storefront.
                    logErrors.Information(ex, "Could not create Epic shortcut for manifest '{Manifest}'",
                        manifest.AppName);
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, "Error processing Epic manifest '{Manifest}'", manifest.AppName);
                }
            }

            // Fallback for launchers that have LauncherInstalled.dat but no manifests
            // (for example after a partial client reinstall). Apply the same name filters
            // and require the install folder to exist.
            if (manifests.Count == 0)
            {
                foreach (var app in installedApps.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (string.IsNullOrEmpty(app.AppName) ||
                            app.AppName.StartsWith("UE_", StringComparison.Ordinal) ||
                            app.AppName.StartsWith("Falcon", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (string.IsNullOrWhiteSpace(app.InstallLocation) || !Directory.Exists(app.InstallLocation))
                            continue;

                        var displayName =
                            StoreGameName.RemoveTrademarks(Path.GetFileName(app.InstallLocation.TrimEnd(
                                Path.DirectorySeparatorChar)));
                        if (string.IsNullOrEmpty(displayName) || ignoredGameNames.Contains(displayName)) continue;

                        await CreateEpicShortcutAsync(gameScannerService, logErrors, displayName, app.AppName,
                            app.InstallLocation, null, null, null, windowsRomsPath, windowsImagesPath,
                            cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logErrors.Information(ex,
                            "Could not create Epic shortcut for launcher entry '{App}'", app.AppName);
                    }
                    catch (Exception ex)
                    {
                        logErrors.Error(ex, "Error processing Epic launcher entry '{App}'", app.AppName);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for Epic games");
        }
    }

    /// <summary>
    ///     Applies Playnite's installed-manifest filters: DLC, UE plugins/engines and
    ///     non-application entries are not games.
    /// </summary>
    internal static bool IsGameManifest(EpicManifest manifest)
    {
        // A paused/queued download leaves a manifest behind, but the game is not
        // installed yet. Playnite only imports complete installs.
        if (manifest.IsIncompleteInstall) return false;

        if (manifest.AppCategories is { Count: > 0 })
        {
            if (manifest.AppCategories.Contains("addons", StringComparer.OrdinalIgnoreCase) &&
                !manifest.AppCategories.Contains("addons/launchable", StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            if (manifest.AppCategories.Any(static category =>
                    category != null &&
                    (category.Equals("plugins", StringComparison.OrdinalIgnoreCase) ||
                     category.Equals("plugins/engine", StringComparison.OrdinalIgnoreCase) ||
                     category.Equals("digitalextras", StringComparison.OrdinalIgnoreCase))))
            {
                return false;
            }
        }

        if (manifest.CompatibleApps?.Any(static app => app.StartsWith("UE_", StringComparison.Ordinal)) == true)
            return false;

        if (manifest.TechnicalType?.Contains("plugins/engine", StringComparison.OrdinalIgnoreCase) == true)
            return false;

        // A separate MainGameAppName marks a DLC/managed add-on.
        if (!string.IsNullOrEmpty(manifest.MainGameAppName) &&
            !string.Equals(manifest.AppName, manifest.MainGameAppName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Builds the Epic launcher URL. The catalog namespace and item id are required by
    ///     newer Epic titles; the app-name-only URL remains as a fallback for entries that
    ///     only come from LauncherInstalled.dat.
    /// </summary>
    internal static string BuildLaunchUrl(string appName, string? catalogNamespace, string? catalogItemId)
    {
        return !string.IsNullOrWhiteSpace(catalogNamespace) && !string.IsNullOrWhiteSpace(catalogItemId)
            ? $"com.epicgames.launcher://apps/{catalogNamespace}%3A{catalogItemId}%3A{appName}?action=launch&silent=true"
            : $"com.epicgames.launcher://apps/{appName}?action=launch&silent=true";
    }

    private static async Task<Dictionary<string, EpicInstalledApp>> ReadLauncherInstalledAsync(string allUsersPath,
        ILogger logErrors, CancellationToken cancellationToken)
    {
        var apps = new Dictionary<string, EpicInstalledApp>(StringComparer.OrdinalIgnoreCase);
        var installedDatPath = Path.Combine(allUsersPath, "UnrealEngineLauncher", "LauncherInstalled.dat");
        if (!File.Exists(installedDatPath)) return apps;

        try
        {
            var jsonString = await File.ReadAllTextAsync(installedDatPath, cancellationToken);
            var installedApps = JsonSerializer.Deserialize<EpicInstalledAppList>(jsonString, JsonOptions);
            if (installedApps?.InstallationList == null) return apps;

            foreach (var app in installedApps.InstallationList.Where(static app => !string.IsNullOrEmpty(app.AppName)))
                apps[app.AppName] = app;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A malformed or locked launcher list is an expected external condition; the
            // manifest scan below still works.
            logErrors.Information(ex, "Error reading Epic LauncherInstalled.dat. Falling back to manifests");
        }

        return apps;
    }

    private static async Task<List<EpicManifest>> ReadManifestsAsync(string manifestsPath, ILogger logErrors,
        CancellationToken cancellationToken)
    {
        var manifests = new List<EpicManifest>();
        if (!Directory.Exists(manifestsPath)) return manifests;

        string[] manifestFiles;
        try
        {
            manifestFiles = Directory.GetFiles(manifestsPath, "*.item");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logErrors.Information(ex, $"Cannot enumerate Epic manifests: {manifestsPath}");
            return manifests;
        }

        foreach (var manifestFile in manifestFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var content = await File.ReadAllTextAsync(manifestFile, cancellationToken);
                var manifest = JsonSerializer.Deserialize<EpicManifest>(content, JsonOptions);
                if (manifest != null) manifests.Add(manifest);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Playnite logs invalid manifests as an error; a hand-edited/incomplete
                // manifest is an expected user condition and must stay out of bug reports.
                logErrors.Information(ex, $"Failed to parse Epic manifest: {manifestFile}");
            }
        }

        return manifests;
    }

    private static async Task CreateEpicShortcutAsync(GameScannerService gameScannerService, ILogger logErrors,
        string displayName, string appName, string installLocation, string? launchExecutable,
        string? catalogNamespace, string? catalogItemId, string windowsRomsPath, string windowsImagesPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(displayName);
        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

        var shortcutContent =
            $"[InternetShortcut]\nURL={BuildLaunchUrl(appName, catalogNamespace, catalogItemId)}";
        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

        string? fullExePath = null;
        if (!string.IsNullOrEmpty(launchExecutable))
            fullExePath = Path.Combine(installLocation, launchExecutable);

        await gameScannerService.FindAndSaveGameImageAsync(logErrors, displayName, installLocation,
            sanitizedGameName, windowsImagesPath, fullExePath, cancellationToken);
    }

    /// <summary>
    ///     The subset of an Epic <c>.item</c> manifest used for installed-game discovery.
    /// </summary>
    internal sealed class EpicManifest
    {
        public string? AppName { get; set; }
        public string? DisplayName { get; set; }
        public string? InstallLocation { get; set; }
        public string? LaunchExecutable { get; set; }
        public string? CatalogNamespace { get; set; }
        public string? CatalogItemId { get; set; }
        public string? TechnicalType { get; set; }
        public string? MainGameAppName { get; set; }

        [JsonPropertyName("bIsIncompleteInstall")]
        public bool IsIncompleteInstall { get; set; }
        public List<string>? AppCategories { get; set; }
        public List<string>? CompatibleApps { get; set; }
    }
}
