using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans CrossOver bottles on macOS for Windows games. Sources, in order: Steam installed
///     inside a bottle (its own <c>.acf</c> manifests), CrossOver's <c>cxmenu.conf</c> entries
///     and a conservative <c>drive_c/GAMES</c> folder fallback.
/// </summary>
internal sealed class ScanCrossOverGames : IGamePlatformScanner
{
    private const string CrossOverWinePath =
        "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine";

    private static readonly string[] BottledSteamPaths =
    [
        "drive_c/Program Files (x86)/Steam/steamapps",
        "drive_c/Program Files/Steam/steamapps"
    ];

    private static readonly HashSet<string> KnownLauncherTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "epic games launcher", "gog galaxy", "origin", "ea desktop", "battle.net",
        "ubisoft connect", "uplay", "rockstar games launcher"
    };

    private static readonly HashSet<string> KnownLauncherExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam.exe", "steamwebhelper.exe", "epicgameslauncher.exe", "galaxyclient.exe",
        "galaxyclientservice.exe", "origin.exe", "eadesktop.exe", "battle.net.exe", "upc.exe",
        "ubisoftconnect.exe", "rockstargameslauncher.exe", "launcherpatcher.exe"
    };

    private static readonly string[] NonGameSteamFragments =
        ["steamworks common redistributables", "steam linux runtime", "proton "];

    private readonly ISteamVdfParser _vdfParser;
    private readonly ILogger _logger;

    /// <summary>Initializes the scanner.</summary>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="vdfParser">Steam VDF parser for bottled Steam manifests.</param>
    public ScanCrossOverGames(ILogger logger, ISteamVdfParser vdfParser)
    {
        _logger = logger;
        _vdfParser = vdfParser;
    }

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames)
    {
        if (!OperatingSystem.IsMacOS() || !File.Exists(CrossOverWinePath)) return;

        var bottlesRoot = Path.Combine(UnixGamePaths.Home, "Library", "Application Support", "CrossOver",
            "Bottles");
        if (!Directory.Exists(bottlesRoot)) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bottle in Directory.GetDirectories(bottlesRoot))
        {
            var bottleName = Path.GetFileName(bottle);

            foreach (var entry in ScanBottledSteam(bottle, bottleName))
            {
                if (!seen.Add(Normalize(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames);
            }

            foreach (var entry in ParseCxMenu(bottle, bottleName))
            {
                if (!seen.Add(Normalize(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames);
            }

            foreach (var entry in ScanGamesFolder(bottle, bottleName))
            {
                if (!seen.Add(Normalize(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames);
            }
        }

        _logger.Debug("[ScanCrossOverGames] CrossOver bottle scan completed");
    }

    private async Task AddGameAsync(GameScannerService gameScannerService, ILogger logErrors, CrossOverGame game,
        string windowsRomsPath, string windowsImagesPath, ISet<string> ignoredGameNames)
    {
        var title = StoreGameName.RemoveTrademarks(game.Title);
        if (string.IsNullOrWhiteSpace(title) || ignoredGameNames.Contains(title)) return;

        var command = new List<string> { CrossOverWinePath, "--bottle", game.BottleName, game.Executable };
        if (!string.IsNullOrWhiteSpace(game.SteamAppId))
        {
            command.Add("-applaunch");
            command.Add(game.SteamAppId);
        }

        await StoreShortcutWriter.WriteShellAsync(windowsRomsPath, title, null, command);

        var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
        var installDirectory = !string.IsNullOrWhiteSpace(game.InstallDirectory) &&
                               Directory.Exists(game.InstallDirectory)
            ? game.InstallDirectory
            : Path.GetDirectoryName(game.Executable) ?? UnixGamePaths.Home;
        await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installDirectory, sanitized,
            windowsImagesPath);
    }

    private List<CrossOverGame> ScanBottledSteam(string bottle, string bottleName)
    {
        var games = new List<CrossOverGame>();
        foreach (var relative in BottledSteamPaths)
        {
            var steamApps = Path.Combine(bottle, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(steamApps)) continue;

            var steamExe = Path.Combine(Path.GetDirectoryName(steamApps)!, "steam.exe");
            if (!File.Exists(steamExe)) continue;

            string[] manifests;
            try
            {
                manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var manifest in manifests)
            {
                var data = _vdfParser.Parse(manifest, null);
                if (!data.TryGetValue("AppState", out var appState) ||
                    appState is not Dictionary<string, object> state)
                {
                    continue;
                }

                var appId = GetString(state, "appid");
                var installDir = GetString(state, "installdir");
                var name = ScanSteamGames.GetManifestName(state);
                if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(installDir) ||
                    string.IsNullOrWhiteSpace(name)) continue;
                if (string.Equals(appId, "228980", StringComparison.Ordinal)) continue;
                if (!ScanSteamGames.IsFullyInstalled(GetString(state, "StateFlags"))) continue;
                if (NonGameSteamFragments.Any(fragment =>
                        name.Contains(fragment, StringComparison.OrdinalIgnoreCase))) continue;
                if (IsKnownLauncher(name, string.Empty)) continue;
                if (!ScanSteamGames.TryGetSteamInstallDirectory(steamApps, installDir, out var installPath))
                    continue;

                // Bottled Steam games must go through the client, not their exe directly.
                games.Add(new CrossOverGame(name, bottleName, installPath, steamExe, appId));
            }
        }

        return games;
    }

    private static List<CrossOverGame> ParseCxMenu(string bottle, string bottleName)
    {
        var games = new List<CrossOverGame>();
        var config = Path.Combine(bottle, "cxmenu.conf");
        if (!File.Exists(config)) return games;

        string? title = null;
        string? path = null;

        void Flush()
        {
            var currentTitle = title;
            var currentPath = path;
            title = null;
            path = null;

            if (string.IsNullOrWhiteSpace(currentTitle) || string.IsNullOrWhiteSpace(currentPath)) return;
            var windowsPath = currentPath.Replace("C:\\", "drive_c/").Replace('\\', '/').TrimStart('/');
            var executable = Path.Combine(bottle, windowsPath);
            if (!File.Exists(executable)) return;
            if (IsKnownLauncher(currentTitle, executable)) return;

            games.Add(new CrossOverGame(currentTitle, bottleName,
                Path.GetDirectoryName(executable) ?? bottle, executable, null));
        }

        foreach (var line in File.ReadLines(config))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                Flush();
                var section = trimmed[1..^1];
                if (!section.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;

                var slash = section.LastIndexOf('/');
                if (slash < 0) continue;
                var name = section[(slash + 1)..^4]
                    .Replace("^3A", ":", StringComparison.Ordinal)
                    .Replace("^5E", "^", StringComparison.Ordinal)
                    .Replace("^2B", "+", StringComparison.Ordinal)
                    .Replace('+', ' ');
                var lower = name.ToLowerInvariant();
                if (lower.Contains("uninstall", StringComparison.Ordinal) ||
                    lower.EndsWith("-win64-shipping", StringComparison.Ordinal) ||
                    lower.EndsWith("-win64", StringComparison.Ordinal) ||
                    lower.EndsWith("-shipping", StringComparison.Ordinal))
                {
                    continue;
                }

                title = name;
            }
            else if (title is not null && trimmed.StartsWith("\"Path\"", StringComparison.Ordinal))
            {
                var equals = trimmed.IndexOf(" = \"", StringComparison.Ordinal);
                if (equals < 0) continue;
                path = trimmed[(equals + 4)..].TrimEnd('"');
            }
        }

        Flush();
        return games;
    }

    private static List<CrossOverGame> ScanGamesFolder(string bottle, string bottleName)
    {
        var games = new List<CrossOverGame>();
        var gamesDirectory = Path.Combine(bottle, "drive_c", "GAMES");
        if (!Directory.Exists(gamesDirectory)) return games;

        string[] folders;
        try
        {
            folders = Directory.GetDirectories(gamesDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return games;
        }

        foreach (var folder in folders)
        {
            var title = TitleFromFolder(Path.GetFileName(folder));
            var executable = FindBestExecutable(folder, title);
            if (executable is null) continue;
            games.Add(new CrossOverGame(title, bottleName, folder, executable, null));
        }

        return games;
    }

    private static string? FindBestExecutable(string directory, string title)
    {
        try
        {
            var candidates = Directory.EnumerateFiles(directory, "*.exe", SearchOption.AllDirectories)
                .Take(5000)
                .Where(path => !IsJunkExecutable(path))
                .Select(path => new { Path = path, Size = TryGetSize(path) })
                .ToList();
            if (candidates.Count == 0) return null;

            var rootLevel = candidates.Where(candidate =>
                string.Equals(Path.GetDirectoryName(candidate.Path), directory,
                    StringComparison.OrdinalIgnoreCase)).ToList();
            var pool = rootLevel.Count > 0 ? rootLevel : candidates;

            var shipping = pool.FirstOrDefault(candidate =>
                Path.GetFileName(candidate.Path).Contains("shipping", StringComparison.OrdinalIgnoreCase));
            if (shipping is not null) return shipping.Path;

            var normalizedTitle = Normalize(title);
            if (normalizedTitle.Length >= 4)
            {
                var named = pool.FirstOrDefault(candidate =>
                {
                    var name = Normalize(Path.GetFileNameWithoutExtension(candidate.Path));
                    return name.Length >= 3 &&
                           (name.Contains(normalizedTitle, StringComparison.Ordinal) ||
                            normalizedTitle.Contains(name, StringComparison.Ordinal));
                });
                if (named is not null) return named.Path;
            }

            return pool.MaxBy(candidate => candidate.Size)?.Path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long TryGetSize(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static bool IsJunkExecutable(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        string[] junk =
        [
            "unins", "redist", "vcredist", "vc_redist", "setup", "dxsetup", "directx", "crashpad",
            "crashreport", "dotnet", "oalinst", "easyanticheat", "eac", "prereq", "ue4prereq",
            "ue5prereq", "notification_helper", "uninstall", "config", "launcher_installer"
        ];
        return junk.Any(fragment => name.Contains(fragment, StringComparison.Ordinal));
    }

    private static string TitleFromFolder(string name)
    {
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) result.Append(' ');
            result.Append(name[i]);
        }

        return result.ToString();
    }

    private static bool IsKnownLauncher(string title, string exePath)
    {
        return KnownLauncherTitles.Contains(title) ||
               (!string.IsNullOrWhiteSpace(exePath) &&
                KnownLauncherExeNames.Contains(Path.GetFileName(exePath)));
    }

    private static string? GetString(Dictionary<string, object> dictionary, string key)
    {
        return dictionary.TryGetValue(key, out var value) ? value as string : null;
    }

    internal static string Normalize(string value)
    {
        return new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    /// <summary>A Windows game discovered inside a CrossOver bottle.</summary>
    internal readonly record struct CrossOverGame(string Title, string BottleName, string InstallDirectory,
        string Executable, string? SteamAppId);
}
