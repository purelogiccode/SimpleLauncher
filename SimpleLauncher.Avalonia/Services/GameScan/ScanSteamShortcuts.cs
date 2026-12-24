using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Imports non-Steam shortcuts from Steam's <c>userdata/&lt;account&gt;/config/shortcuts.vdf</c>
///     (the data behind Playnite's Steam Non Steam Importer add-on). The files use Valve's
///     binary KeyValue format, so they need a dedicated parser rather than
///     <see cref="SteamVdfParser" />.
/// </summary>
internal sealed class ScanSteamShortcuts : IGamePlatformScanner
{
    private readonly ILogger _logger;

    /// <summary>Initializes the scanner.</summary>
    /// <param name="logger">Diagnostic logger.</param>
    public ScanSteamShortcuts(ILogger logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var seenAppIds = new HashSet<string>(StringComparer.Ordinal);
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in SteamRoots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userDataRoot = Path.Combine(root, "userdata");
            if (!Directory.Exists(userDataRoot)) continue;

            string[] userDirectories;
            try
            {
                userDirectories = Directory.GetDirectories(userDataRoot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logErrors.Information(ex, $"Cannot enumerate Steam userdata: {userDataRoot}");
                continue;
            }

            foreach (var userDirectory in userDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // "0" is the anonymous account; only numeric account directories carry a
                // real user's shortcuts.
                if (!ulong.TryParse(Path.GetFileName(userDirectory), NumberStyles.None,
                        CultureInfo.InvariantCulture, out var accountId) || accountId == 0)
                {
                    continue;
                }

                var shortcutsFile = Path.Combine(userDirectory, "config", "shortcuts.vdf");
                if (!File.Exists(shortcutsFile)) continue;

                List<SteamShortcut> shortcuts;
                try
                {
                    shortcuts = ParseShortcuts(await ReadAllBytesSharedAsync(shortcutsFile, cancellationToken));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
                {
                    // Steam rewrites this file while shortcuts are edited; a partially
                    // written file is an expected condition, not a bug report.
                    logErrors.Information(ex, $"Cannot parse Steam shortcuts: {shortcutsFile}");
                    continue;
                }

                foreach (var shortcut in shortcuts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenAppIds.Add(shortcut.AppId)) continue;

                    var title = StoreGameName.RemoveTrademarks(shortcut.Name);
                    if (string.IsNullOrWhiteSpace(title) || ignoredGameNames.Contains(title)) continue;
                    if (!seenTitles.Add(title)) continue;

                    await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title,
                        $"steam://rungameid/{BuildRunGameId(shortcut.AppId)}");

                    var executable = shortcut.Executable;
                    var installDirectory = ResolveInstallDirectory(shortcut, executable, root);
                    var specificExe = executable is not null && File.Exists(executable) ? executable : null;
                    var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installDirectory,
                        sanitized, windowsImagesPath, specificExe, cancellationToken);
                }
            }
        }

        _logger.Debug("[ScanSteamShortcuts] Steam non-Steam shortcut scan completed");
    }

    /// <summary>
    ///     Reads a file that Steam may still have open. Steam rewrites
    ///     <c>shortcuts.vdf</c> in place while the client is running.
    /// </summary>
    private static async Task<byte[]> ReadAllBytesSharedAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    private static IEnumerable<string> SteamRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            var root = ScanSteamGames.GetSteamInstallationPath();
            if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root)) yield return root;
            yield break;
        }

        foreach (var root in UnixGamePaths.SteamRoots()) yield return root;
    }

    /// <summary>
    ///     Builds the 64-bit rungameid used by Steam shortcuts: the 32-bit shortcut app id in
    ///     the high half and <c>GameTypeShortcut</c> (<c>0x02000000</c>) in the low half.
    ///     This is the same composition the Steam Non-Steam Importer add-on uses.
    /// </summary>
    internal static string BuildRunGameId(string appId)
    {
        if (!uint.TryParse(appId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return "0";
        return (((ulong)parsed << 32) | 0x02000000UL).ToString(CultureInfo.InvariantCulture);
    }

    private static string ResolveInstallDirectory(SteamShortcut shortcut, string? executable, string steamRoot)
    {
        if (!string.IsNullOrWhiteSpace(shortcut.StartDirectory) &&
            Directory.Exists(shortcut.StartDirectory))
        {
            return shortcut.StartDirectory;
        }

        if (!string.IsNullOrWhiteSpace(executable))
        {
            var directory = Path.GetDirectoryName(executable);
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)) return directory;
        }

        return steamRoot;
    }

    /// <summary>
    ///     Parses the <c>shortcuts</c> object from a binary VDF file and returns the visible
    ///     entries. Exposed for tests so the binary format can be verified without Steam.
    /// </summary>
    internal static List<SteamShortcut> ParseShortcuts(byte[] data)
    {
        var shortcuts = new List<SteamShortcut>();
        if (data.Length == 0) return shortcuts;

        var offset = 0;
        var root = ReadObject(data, ref offset);
        if (!root.TryGetValue("shortcuts", out var value) ||
            value is not Dictionary<string, object> entries)
        {
            return shortcuts;
        }

        foreach (var entry in entries.Values.OfType<Dictionary<string, object>>())
        {
            var appId = GetInteger(entry, "appid");
            if (appId == 0 || GetInteger(entry, "IsHidden") == 1) continue;

            var name = GetString(entry, "AppName");
            var executable = GetString(entry, "Exe")?.Trim('"');
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(executable)) continue;

            // Steam stores the generated app id as a signed 32-bit integer; the rungameid
            // URI expects the unsigned form.
            var unsignedAppId = unchecked((uint)appId).ToString(CultureInfo.InvariantCulture);
            shortcuts.Add(new SteamShortcut(unsignedAppId, name, executable,
                GetString(entry, "StartDir")?.Trim('"')));
        }

        return shortcuts;
    }

    private static Dictionary<string, object> ReadObject(byte[] data, ref int offset)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (offset < data.Length)
        {
            var type = data[offset++];
            if (type == 0x08) return result;

            var key = ReadNullTerminatedString(data, ref offset);
            switch (type)
            {
                case 0x00:
                    result[key] = ReadObject(data, ref offset);
                    break;
                case 0x01:
                    result[key] = ReadNullTerminatedString(data, ref offset);
                    break;
                case 0x02:
                    EnsureRemaining(data, offset, 4);
                    result[key] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
                    offset += 4;
                    break;
                case 0x03:
                case 0x04:
                case 0x06:
                    EnsureRemaining(data, offset, 4);
                    offset += 4;
                    break;
                case 0x05:
                    result[key] = ReadUtf16String(data, ref offset);
                    break;
                case 0x07:
                    EnsureRemaining(data, offset, 8);
                    result[key] = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8));
                    offset += 8;
                    break;
                case 0x0A:
                    EnsureRemaining(data, offset, 8);
                    result[key] = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(offset, 8));
                    offset += 8;
                    break;
                default:
                    throw new FormatException($"Unsupported binary VDF type 0x{type:X2}");
            }
        }

        return result;
    }

    private static string ReadNullTerminatedString(byte[] data, ref int offset)
    {
        var start = offset;
        while (offset < data.Length && data[offset] != 0) offset++;
        if (offset >= data.Length) throw new FormatException("Unterminated binary VDF string.");

        var value = Encoding.UTF8.GetString(data, start, offset - start);
        offset++;
        return value;
    }

    private static string ReadUtf16String(byte[] data, ref int offset)
    {
        var start = offset;
        while (offset + 1 < data.Length && (data[offset] != 0 || data[offset + 1] != 0)) offset += 2;
        if (offset + 1 >= data.Length) throw new FormatException("Unterminated binary VDF wide string.");

        var value = Encoding.Unicode.GetString(data, start, offset - start);
        offset += 2;
        return value;
    }

    private static void EnsureRemaining(byte[] data, int offset, int count)
    {
        if (offset + count > data.Length)
            throw new FormatException("Truncated binary VDF value.");
    }

    private static long GetInteger(Dictionary<string, object> dictionary, string key)
    {
        if (!dictionary.TryGetValue(key, out var value)) return 0;

        if (value is string text)
        {
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
        }

        return value switch
        {
            int intValue => intValue,
            uint uintValue => uintValue,
            long longValue => longValue,
            ulong ulongValue => unchecked((long)ulongValue),
            _ => 0
        };
    }

    private static string? GetString(Dictionary<string, object> dictionary, string key)
    {
        return dictionary.TryGetValue(key, out var value) ? value as string : null;
    }
}

/// <summary>A non-Steam shortcut imported from Steam's shortcuts.vdf.</summary>
internal readonly record struct SteamShortcut(string AppId, string Name, string? Executable,
    string? StartDirectory);
