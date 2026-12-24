using System.Buffers.Binary;
using System.Text;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans CrossOver bottles on macOS for Windows games. Sources, in order: Steam installed
///     inside a bottle (its own <c>.acf</c> manifests), Start Menu <c>.lnk</c> shortcuts,
///     CrossOver's <c>cxmenu.conf</c> entries and a conservative <c>drive_c/GAMES</c> folder
///     fallback. The shortcut scanners mirror Marquee's primary strategies; the folder scan is
///     only a last resort for games that never registered a shortcut.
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
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS() || !File.Exists(CrossOverWinePath)) return;

        var bottlesRoot = Path.Combine(UnixGamePaths.Home, "Library", "Application Support", "CrossOver",
            "Bottles");
        if (!Directory.Exists(bottlesRoot)) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bottle in Directory.GetDirectories(bottlesRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bottleName = Path.GetFileName(bottle);

            foreach (var entry in ScanBottledSteam(bottle, bottleName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(NormalizeTitle(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames, cancellationToken);
            }

            foreach (var entry in ScanStartMenuShortcuts(bottle, bottleName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(NormalizeTitle(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames, cancellationToken);
            }

            foreach (var entry in ParseCxMenu(bottle, bottleName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(NormalizeTitle(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames, cancellationToken);
            }

            foreach (var entry in ScanGamesFolder(bottle, bottleName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(NormalizeTitle(entry.Title))) continue;
                await AddGameAsync(gameScannerService, logErrors, entry, windowsRomsPath, windowsImagesPath,
                    ignoredGameNames, cancellationToken);
            }
        }

        _logger.Debug("[ScanCrossOverGames] CrossOver bottle scan completed");
    }

    private async Task AddGameAsync(GameScannerService gameScannerService, ILogger logErrors, CrossOverGame game,
        string windowsRomsPath, string windowsImagesPath, ISet<string> ignoredGameNames,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

        // CrossOver ships a 256×256 PNG per Start Menu shortcut; prefer it over a generic
        // API search or an icon extracted from the Windows executable.
        var destinationImage = Path.Combine(windowsImagesPath, $"{sanitized}.png");
        if (!File.Exists(destinationImage) && game.IconPath is { } iconPath && File.Exists(iconPath))
        {
            try
            {
                File.Copy(iconPath, destinationImage);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logErrors.Information(ex, $"Cannot copy CrossOver icon: {iconPath}");
            }
        }

        if (!File.Exists(destinationImage))
        {
            await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installDirectory, sanitized,
                windowsImagesPath, cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    ///     Scans the bottle's Start Menu <c>.lnk</c> files. CrossOver creates these for every
    ///     installed game, and they are the most reliable source of a real launch target;
    ///     <c>cxmenu.conf</c> only covers entries CrossOver exported to macOS.
    /// </summary>
    private static List<CrossOverGame> ScanStartMenuShortcuts(string bottle, string bottleName)
    {
        var games = new List<CrossOverGame>();
        var programsDirectory = Path.Combine(bottle, "drive_c", "ProgramData", "Microsoft", "Windows",
            "Start Menu", "Programs");
        if (!Directory.Exists(programsDirectory)) return games;

        string[] shortcuts;
        try
        {
            shortcuts = Directory.GetFiles(programsDirectory, "*.lnk", SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return games;
        }

        var iconsDirectory = Path.Combine(bottle, "windata", "cxmenu", "icons", "hicolor", "256x256", "apps");
        foreach (var shortcut in shortcuts)
        {
            var title = Path.GetFileNameWithoutExtension(shortcut);
            if (IsJunkShortcutName(title)) continue;

            string? executable;
            try
            {
                executable = TryReadShortcutTarget(File.ReadAllBytes(shortcut), bottle, shortcut);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            {
                // Some shortcuts (and IDList-only shell links) expose only the target
                // directory. Resolve the most game-like executable inside it, the same
                // heuristic the drive_c/GAMES fallback uses. A stale file path is not
                // retargeted to a different executable.
                if (!string.IsNullOrWhiteSpace(executable) && Directory.Exists(executable))
                    executable = FindBestExecutable(executable, title);
            }

            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) continue;
            if (IsKnownLauncher(title, executable)) continue;

            games.Add(new CrossOverGame(title, bottleName,
                Path.GetDirectoryName(executable) ?? bottle, executable, null,
                FindBundledIcon(iconsDirectory, title)));
        }

        return games;
    }

    private static bool IsJunkShortcutName(string title)
    {
        var lower = title.ToLowerInvariant();
        return lower is "crossover" or "accessibility" or "startup" or "administrative tools"
               || lower.Contains("uninstall", StringComparison.Ordinal)
               || lower.StartsWith("readme", StringComparison.Ordinal)
               || lower.StartsWith("website", StringComparison.Ordinal)
               || lower.EndsWith("-win64-shipping", StringComparison.Ordinal)
               || lower.EndsWith("-win64", StringComparison.Ordinal)
               || lower.EndsWith("-shipping", StringComparison.Ordinal);
    }

    /// <summary>
    ///     Extracts the target path from a Windows <c>.lnk</c> file. Shell links store the
    ///     target in the <c>LinkInfo</c> structure (ANSI or UTF-16, with a separate common
    ///     suffix) and, when the shell omitted <c>LinkInfo</c>, in the length-prefixed
    ///     <c>RelativePath</c> string data. Only <c>C:</c> targets are mapped into the bottle
    ///     (the same limitation Marquee accepts, since CrossOver games live on the virtual C:
    ///     drive).
    /// </summary>
    internal static string? TryReadShortcutTarget(byte[] shortcutBytes, string bottle)
    {
        return TryReadShortcutTarget(shortcutBytes, bottle, null);
    }

    /// <summary>
    ///     Extracts the target path from a Windows <c>.lnk</c> file, optionally resolving a
    ///     relative target against the shortcut's own folder.
    /// </summary>
    internal static string? TryReadShortcutTarget(byte[] shortcutBytes, string bottle, string? shortcutPath)
    {
        var linkInfoTarget = ReadLinkInfoTarget(shortcutBytes);
        if (linkInfoTarget is not null) return MapWindowsPathToBottle(linkInfoTarget, bottle);

        var stringDataTarget = ReadStringDataTarget(shortcutBytes, shortcutPath, bottle);
        if (stringDataTarget is not null) return stringDataTarget;

        return MapWindowsPathToBottle(FindNullTerminatedUnicodeDrivePath(shortcutBytes), bottle);
    }

    private static string? ReadLinkInfoTarget(byte[] data)
    {
        if (data.Length < 0x4C || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x4C) return null;

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        var offset = 0x4C;

        // Skip the optional shell item ID list.
        if ((flags & 0x01) != 0)
        {
            if (offset + 2 > data.Length) return null;
            var idListSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
            offset += 2 + idListSize;
            if (offset > data.Length) return null;
        }

        // No LinkInfo (0x02): the StringData fallback handles shortcuts created without it.
        if ((flags & 0x02) == 0 || offset + 0x1C > data.Length) return null;

        var linkInfoSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        if (linkInfoSize < 0x1C || linkInfoSize > data.Length - offset) return null;

        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 4));
        var linkInfoFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 8));
        if ((linkInfoFlags & 0x01) == 0) return null; // no local base path

        var localBaseOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 16));
        var commonSuffixOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 24));
        var linkInfoEnd = offset + linkInfoSize;

        string? unicodeBase = null;
        string? unicodeSuffix = null;
        if (headerSize >= 0x24 && offset + 0x24 <= data.Length)
        {
            var unicodeBaseOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 28));
            var unicodeSuffixOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 32));
            if (unicodeBaseOffset > 0 && unicodeBaseOffset < linkInfoSize)
                unicodeBase = ReadNullTerminatedUtf16(data, offset + unicodeBaseOffset, linkInfoEnd);
            if (unicodeSuffixOffset > 0 && unicodeSuffixOffset < linkInfoSize)
                unicodeSuffix = ReadNullTerminatedUtf16(data, offset + unicodeSuffixOffset, linkInfoEnd);
        }

        var basePath = unicodeBase ?? (localBaseOffset > 0 && localBaseOffset < linkInfoSize
            ? ReadNullTerminatedAnsi(data, offset + localBaseOffset, linkInfoEnd)
            : null);
        var suffix = unicodeSuffix ?? (commonSuffixOffset > 0 && commonSuffixOffset < linkInfoSize
            ? ReadNullTerminatedAnsi(data, offset + commonSuffixOffset, linkInfoEnd)
            : null);

        return CombineWindowsPath(basePath, suffix);
    }

    private static string? ReadStringDataTarget(byte[] data, string? shortcutPath, string bottle)
    {
        if (data.Length < 0x4C || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x4C) return null;

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        var offset = 0x4C;

        if ((flags & 0x01) != 0)
        {
            if (offset + 2 > data.Length) return null;
            var idListSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
            offset += 2 + idListSize;
            if (offset > data.Length) return null;
        }

        if ((flags & 0x02) != 0)
        {
            if (offset + 4 > data.Length) return null;
            var linkInfoSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
            if (linkInfoSize < 0 || linkInfoSize > data.Length - offset) return null;
            offset += linkInfoSize;
        }

        // StringData order: Name, RelativePath, WorkingDir, Arguments, IconLocation.
        var unicode = (flags & 0x80) != 0;
        string? relativePath = null;
        foreach (var flag in new[] { 0x04, 0x08, 0x10, 0x20, 0x40 })
        {
            if ((flags & flag) == 0) continue;
            if (offset + 2 > data.Length) return null;

            var characterCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
            var byteCount = unicode ? characterCount * 2 : characterCount;
            offset += 2;
            if (offset + byteCount > data.Length) return null;

            var value = unicode
                ? Encoding.Unicode.GetString(data, offset, byteCount)
                : Encoding.Latin1.GetString(data, offset, byteCount);
            offset += byteCount;

            if (flag == 0x08) relativePath = value;
        }

        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        if (IsWindowsDrivePath(relativePath)) return MapWindowsPathToBottle(relativePath, bottle);

        // RelativePath is relative to the .lnk location; only resolve it when it stays inside
        // the bottle's virtual C: drive.
        if (string.IsNullOrWhiteSpace(shortcutPath)) return null;
        try
        {
            var relative = relativePath.Replace('\\', Path.DirectorySeparatorChar);
            var baseDirectory = Path.GetDirectoryName(shortcutPath);
            if (string.IsNullOrWhiteSpace(baseDirectory)) return null;

            var resolved = Path.GetFullPath(Path.Combine(baseDirectory, relative));
            var driveRoot = Path.GetFullPath(Path.Combine(bottle, "drive_c"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return resolved.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase) ? resolved : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? CombineWindowsPath(string? basePath, string? suffix)
    {
        basePath = basePath?.Trim().Trim('"');
        suffix = suffix?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(basePath)) return string.IsNullOrWhiteSpace(suffix) ? null : suffix;
        if (string.IsNullOrWhiteSpace(suffix)) return basePath;
        return basePath.TrimEnd('\\', '/') + "\\" + suffix.TrimStart('\\', '/');
    }

    private static bool IsWindowsDrivePath(string path)
    {
        return path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
               (path[2] == '\\' || path[2] == '/');
    }

    private static string? ReadNullTerminatedAnsi(byte[] data, int offset, int limit)
    {
        if (offset <= 0 || offset >= limit) return null;
        var end = Array.IndexOf(data, (byte)0, offset, limit - offset);
        if (end < 0) end = limit;
        return Encoding.Latin1.GetString(data, offset, end - offset);
    }

    private static string? ReadNullTerminatedUtf16(byte[] data, int offset, int limit)
    {
        if (offset <= 0 || offset + 1 >= limit) return null;
        var end = offset;
        while (end + 1 < limit && (data[end] != 0 || data[end + 1] != 0)) end += 2;
        if (end + 1 >= limit) return null;
        return Encoding.Unicode.GetString(data, offset, end - offset);
    }

    private static string? FindNullTerminatedUnicodeDrivePath(byte[] data)
    {
        for (var index = 0; index <= data.Length - 8; index++)
        {
            var drive = (char)data[index];
            if (!char.IsAsciiLetter(drive) || data[index + 1] != 0) continue;
            if (data[index + 2] != ':' || data[index + 3] != 0 ||
                data[index + 4] != '\\' || data[index + 5] != 0)
            {
                continue;
            }

            var path = new StringBuilder();
            for (var offset = index; offset + 1 < data.Length; offset += 2)
            {
                var character = (char)(data[offset] | (data[offset + 1] << 8));
                if (character == '\0') break;
                path.Append(character);
            }

            if (path.Length > 3) return path.ToString();
        }

        return null;
    }

    private static string? MapWindowsPathToBottle(string? windowsPath, string bottle)
    {
        if (string.IsNullOrWhiteSpace(windowsPath)) return null;

        var normalized = windowsPath.Trim().Trim('"');
        if (normalized.StartsWith('\\')) normalized = "C:" + normalized;
        if (!IsWindowsDrivePath(normalized) || char.ToUpperInvariant(normalized[0]) != 'C') return null;

        var segments = normalized[3..].Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(static segment => segment is "." or "..")) return null;

        var resolved = Path.Combine(bottle, "drive_c");
        foreach (var segment in segments) resolved = Path.Combine(resolved, segment);
        return resolved;
    }

    private static string? FindBundledIcon(string iconsDirectory, string title)
    {
        if (!Directory.Exists(iconsDirectory)) return null;

        var normalized = title.ToLowerInvariant().Replace("'", "", StringComparison.Ordinal)
            .Replace(".", "", StringComparison.Ordinal);
        if (normalized.Length < 4) return null;

        var dashSlug = normalized.Replace(' ', '-');
        var bareSlug = normalized.Replace(" ", "", StringComparison.Ordinal);

        try
        {
            foreach (var file in Directory.EnumerateFiles(iconsDirectory, "*.png"))
            {
                var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                var underscore = stem.IndexOf('_');
                var tail = underscore >= 0 ? stem[(underscore + 1)..] : stem;
                if (tail.StartsWith(dashSlug, StringComparison.Ordinal) ||
                    tail.StartsWith(bareSlug, StringComparison.Ordinal))
                {
                    return file;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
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
                IDictionary<string, object> data;
                try
                {
                    data = _vdfParser.Parse(manifest);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
                {
                    // Steam rewrites manifests while an update is applied; skip a partially
                    // written file instead of aborting the whole CrossOver scan.
                    _logger.Information(ex, $"Cannot parse bottled Steam manifest: {manifest}");
                    continue;
                }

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
                if (ScanSteamGames.IsNonGameSteamApp(name)) continue;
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
                    .Replace("^2B", "\u0001", StringComparison.Ordinal)
                    .Replace('+', ' ')
                    .Replace('\u0001', '+');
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
        var result = new StringBuilder();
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

    /// <summary>
    ///     Builds the de-duplication key for a CrossOver title. Unlike <see cref="Normalize" />,
    ///     which ignores punctuation for executable matching, this keeps punctuation and only
    ///     removes whitespace, matching Marquee's shortcut dedupe ("Subnautica 2" and
    ///     "Subnautica2" are the same game; "A-B" and "AB" are not).
    /// </summary>
    private static string NormalizeTitle(string value)
    {
        return new string(value.ToLowerInvariant().Where(static character => !char.IsWhiteSpace(character)).ToArray());
    }

    /// <summary>A Windows game discovered inside a CrossOver bottle.</summary>
    internal readonly record struct CrossOverGame(string Title, string BottleName, string InstallDirectory,
        string Executable, string? SteamAppId, string? IconPath = null);
}
