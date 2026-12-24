using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans Steam libraries on Linux and macOS. Uses the same VDF/manifest rules as the
///     Windows scanner (Playnite's <c>FullyInstalled</c> state, soundtrack and stale-install
///     filtering) but reads the native and Flatpak Steam roots instead of the registry.
/// </summary>
internal sealed class ScanSteamUnixGames : IGamePlatformScanner
{
    private readonly ISteamVdfParser _vdfParser;
    private readonly ILogger _logger;

    /// <summary>Initializes the scanner.</summary>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="vdfParser">Steam VDF parser.</param>
    public ScanSteamUnixGames(ILogger logger, ISteamVdfParser vdfParser)
    {
        _logger = logger;
        _vdfParser = vdfParser;
    }

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;

        var seenAppIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in UnixGamePaths.SteamRoots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var defaultLibrary = Path.Combine(root, "steamapps");
            var libraries = new List<string> { defaultLibrary };
            var libraryFolders = Path.Combine(defaultLibrary, "libraryfolders.vdf");
            if (File.Exists(libraryFolders))
            {
                try
                {
                    var vdf = _vdfParser.Parse(libraryFolders, logErrors);
                    libraries.AddRange(ScanSteamGames.GetSteamLibraryFolders(vdf, root));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
                {
                    logErrors.Information(ex, $"Cannot read Steam library folders: {libraryFolders}");
                }
            }

            foreach (var library in libraries.Distinct(StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(library)) continue;

                string[] manifests;
                try
                {
                    manifests = Directory.GetFiles(library, "appmanifest_*.acf");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (var manifest in manifests)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IDictionary<string, object> appData;
                    try
                    {
                        appData = _vdfParser.Parse(manifest, logErrors);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
                    {
                        // Steam rewrites manifests while an update is applied; a partially
                        // written file must not abort the whole store scan.
                        logErrors.Information(ex, $"Cannot parse Steam manifest: {manifest}");
                        continue;
                    }

                    if (!appData.TryGetValue("AppState", out var appState) ||
                        appState is not Dictionary<string, object> state)
                    {
                        continue;
                    }

                    var appId = GetString(state, "appid");
                    var installDir = GetString(state, "installdir");
                    if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(installDir)) continue;
                    if (string.Equals(appId, "228980", StringComparison.Ordinal)) continue;
                    if (!ScanSteamGames.IsFullyInstalled(GetString(state, "StateFlags"))) continue;

                    var gameName = ScanSteamGames.GetManifestName(state);
                    if (string.IsNullOrWhiteSpace(gameName)) continue;
                    if (ignoredGameNames.Contains(gameName)) continue;
                    if (ScanSteamGames.IsNonGameSteamApp(gameName)) continue;
                    if (!ScanSteamGames.TryGetSteamInstallDirectory(library, installDir, out var installPath)) continue;
                    if (!seenAppIds.Add(appId)) continue;

                    gameName = StoreGameName.RemoveTrademarks(gameName);
                    var sanitized = SanitizeGameName(gameName);
                    await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, gameName, $"steam://rungameid/{appId}");

                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, installPath,
                        sanitized, windowsImagesPath, cancellationToken: cancellationToken);
                }
            }
        }

        _logger.Debug("[ScanSteamUnixGames] Steam library scan completed");
    }

    private static string? GetString(Dictionary<string, object> state, string key)
    {
        return state.TryGetValue(key, out var value) ? value as string : null;
    }

    private static string SanitizeGameName(string name)
    {
        return SanitizeInputSystemName.SanitizeFolderName(name);
    }
}
