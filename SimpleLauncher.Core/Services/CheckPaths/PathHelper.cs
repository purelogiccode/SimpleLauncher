using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Diagnostics;

namespace SimpleLauncher.Core.Services.CheckPaths;

/// <summary>
///     Provides path resolution, token expansion, and file lookup helpers used across the application.
/// </summary>
public static partial class PathHelper
{
    private const string BaseFolderPlaceholder = "%BASEFOLDER%";

    /// <summary>
    ///     Gets the folder that <c>%BASEFOLDER%</c> expands to.
    /// </summary>
    /// <remarks>
    ///     Portable Windows/Linux builds keep the whole library in the application folder, so the
    ///     base folder is the executable's directory. A macOS <c>.app</c>, AppImage and Flatpak are
    ///     read-only bundles that are replaced on update, so user content (ROMs, images, emulators,
    ///     image packs) must live in the per-user data folder instead. Resource files that ship
    ///     inside the bundle are still resolved against the application directory (see
    ///     <see cref="ResolveRelativeToAppDirectory" />).
    /// </remarks>
    public static string BaseFolder => OperatingSystem.IsMacOS() || PackagingEnvironment.HasReadOnlyInstall
        ? AppDataPaths.SimpleLauncherDataFolder
        : AppDomain.CurrentDomain.BaseDirectory;

    // Path length limit to prevent potential recursion issues or overflows
    private const int MaxPathLength = 4096;

    private static readonly string[] GameSpecificPlaceholders =
    [
        "%GAME%", "%ROMNAME%", "%ROMFILE%", "$game$", "$romname$", "$romfile$",
        "{game}", "{romname}", "{romfile}"
    ];

    private static readonly string[] KnownParameterFlags =
    [
        "-f", "--fullscreen", "/f", "-window", "-fullscreen", "--window", "-cart",
        "-L", "-g", "-rompath"
    ];

    private static bool IsKnownFlag(string text)
    {
        return KnownParameterFlags.Any(flag =>
            string.Equals(text, flag, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Determines whether a resolved path is the base folder itself or lives inside it.
    ///     Handles base folders that carry a trailing directory separator (e.g.
    ///     <c>AppDomain.CurrentDomain.BaseDirectory</c> on Windows).
    /// </summary>
    internal static bool IsPathContainedInBaseFolder(string resolvedPath, string baseFolder)
    {
        if (string.IsNullOrEmpty(resolvedPath) || string.IsNullOrEmpty(baseFolder)) return false;

        var normalizedResolved = Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolvedPath));
        var normalizedBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseFolder));

        // The comparison follows the target filesystem's case rules. A case-insensitive
        // prefix check on Linux would accept "/HOME/USER/app/..." as living inside
        // "/home/user/app", letting a ".."-style relative path escape the app directory.
        if (normalizedResolved.Equals(normalizedBase, PathComparison)) return true;

        if (!normalizedBase.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) &&
            !normalizedBase.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
        {
            normalizedBase += Path.DirectorySeparatorChar;
        }

        return normalizedResolved.StartsWith(normalizedBase, PathComparison);
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    ///     Returns a stable identity for a directory that resolves symbolic links/junctions
    ///     to their final target, so recursive scans can visit each physical folder once and
    ///     cannot loop forever on a link cycle.
    /// </summary>
    public static string GetDirectoryIdentity(string path)
    {
        try
        {
            var target = Directory.ResolveLinkTarget(path, returnFinalTarget: true);
            if (target is not null) return Path.GetFullPath(target.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Fall through to the literal path below.
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    /// <summary>
    ///     Determines whether an emulator belongs to the MAME family (MAME, MAMEUI, Arcade64,
    ///     VMAME and similar derivatives) so the launcher can pass the bare ROM name instead
    ///     of a full path. Matching is intentionally narrow: the friendly name must equal
    ///     "MAME"/"M.A.M.E." (a <c>Contains</c> check would misfire on RetroArch profiles
    ///     such as "Retroarch mame", which need the full ROM path), while the executable
    ///     file name must contain "mame" or "arcade".
    /// </summary>
    /// <param name="emulatorName">The configured emulator friendly name.</param>
    /// <param name="emulatorLocation">The configured emulator executable path.</param>
    /// <returns>True when the emulator is a MAME-family executable.</returns>
    public static bool IsMameFamilyEmulator(string? emulatorName, string? emulatorLocation)
    {
        if (!string.IsNullOrWhiteSpace(emulatorName) &&
            (emulatorName.Equals("MAME", StringComparison.OrdinalIgnoreCase) ||
             emulatorName.Equals("M.A.M.E.", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (string.IsNullOrWhiteSpace(emulatorLocation)) return false;

        var fileName = Path.GetFileName(emulatorLocation);
        var target = string.IsNullOrEmpty(fileName) ? emulatorLocation : fileName;
        return target.Contains("mame", StringComparison.OrdinalIgnoreCase) ||
               target.Contains("arcade", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Normalizes a raw Emulator Parameters string before it is persisted: stray line
    ///     breaks (bug 67575, an empty line pasted into the field) collapse to spaces and
    ///     the result is trimmed, so an empty line can never reach the command line.
    /// </summary>
    /// <param name="parameters">The raw parameter string from the UI or the AI suggestion.</param>
    /// <returns>A single-line, trimmed parameter string.</returns>
    public static string SanitizeParameterString(string? parameters)
    {
        if (string.IsNullOrWhiteSpace(parameters)) return "";
        return parameters.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    /// <summary>
    ///     Determines whether the given text contains any game-specific placeholder tokens such as %GAME% or %ROMNAME%.
    /// </summary>
    /// <param name="text">The text to inspect.</param>
    /// <returns>True if the text contains a game-specific placeholder, false otherwise.</returns>
    public static bool ContainsGameSpecificPlaceholder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        return GameSpecificPlaceholders.Any(placeholder =>
            text.Contains(placeholder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Determines whether an emulator parameter string contains a standalone CLI flag
    ///     (e.g. RetroArch's <c>-L</c>). A plain <see cref="string.Contains(string)" /> check
    ///     is not enough: a typo such as <c>v-L</c> contains the substring <c>-L</c> and
    ///     would slip through, only for the emulator to fail with a cryptic exit code.
    /// </summary>
    /// <param name="parameters">The raw emulator parameter string.</param>
    /// <param name="flag">The flag to look for (e.g. "-L").</param>
    /// <returns>True when the flag appears as its own whitespace-separated token.</returns>
    public static bool ContainsStandaloneFlag(string? parameters, string flag)
    {
        if (string.IsNullOrWhiteSpace(parameters) || string.IsNullOrWhiteSpace(flag)) return false;

        foreach (var token in parameters.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = token.Trim('"', '\'');
            if (string.Equals(trimmed, flag, StringComparison.OrdinalIgnoreCase)) return true;

            if (trimmed.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith(flag + ":", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Resolves placeholder tokens in an emulator parameter string, such as %BASEFOLDER%, %SYSTEMFOLDER%, %ROM%, and
    ///     %NAME%.
    /// </summary>
    /// <param name="parameters">The parameter string containing tokens to resolve.</param>
    /// <param name="systemFolders">The list of system folders used to resolve the %SYSTEMFOLDER% token.</param>
    /// <param name="resolvedEmulatorFolderPath">The emulator folder path used to resolve the %EMULATORFOLDER% token.</param>
    /// <param name="resolvedRomPath">The ROM file path used to resolve the %ROM% token.</param>
    /// <param name="romSystemFolder">The ROM system folder used to resolve the %ROMSYSTEMFOLDER% token.</param>
    /// <param name="resolvedRomName">The ROM name used to resolve the %NAME% token.</param>
    /// <returns>The parameter string with all known tokens resolved.</returns>
    public static string ResolveParameterString(
        string parameters,
        IList<string>? systemFolders = null,
        string? resolvedEmulatorFolderPath = null,
        string? resolvedRomPath = null,
        string? romSystemFolder = null,
        string? resolvedRomName = null)
    {
        if (string.IsNullOrWhiteSpace(parameters)) return "";

        // Normalize stray line breaks in the parameter template: a pasted/hand-edited
        // empty line (bug 67575) otherwise reaches the command line verbatim —
        // DuckStation received "\n\"game.chd\"" and exited 1. A newline is never
        // meaningful in a command line (it is not even an argv separator on Windows),
        // so collapse it to a space before tokenizing.
        parameters = parameters.Replace('\r', ' ').Replace('\n', ' ');

        var pathTokenRegex = MyRegex();

        var resolvedParameters = pathTokenRegex.Replace(parameters, match =>
        {
            if (match is not { Success: true }) return "";

            var originalToken = match.Value;
            var isQuotedToken = (originalToken.StartsWith('"') && originalToken.EndsWith('"')) ||
                                (originalToken.StartsWith('\'') && originalToken.EndsWith('\''));
            var tokenForLogic = isQuotedToken ? originalToken[1..^1] : originalToken;

            // Legacy per-game placeholders (%ROMFILE%, %ROMNAME%, %GAME% and the
            // $...$ / {...} variants) resolve to the current ROM. Without this they
            // were passed literally to the emulator (e.g. RetroArch received a
            // literal "%romfile%" and exited with code 1).
            var preSubstitutionToken = tokenForLogic;
            tokenForLogic = SubstituteLegacyGamePlaceholders(tokenForLogic, resolvedRomPath, resolvedRomName);
            var legacyPlaceholderSubstituted =
                !string.Equals(preSubstitutionToken, tokenForLogic, StringComparison.Ordinal);

            if (!legacyPlaceholderSubstituted &&
                (ContainsGameSpecificPlaceholder(tokenForLogic) ||
                 IsKnownFlag(tokenForLogic) ||
                 (!tokenForLogic.Contains("%BASEFOLDER%", StringComparison.OrdinalIgnoreCase) &&
                  !tokenForLogic.Contains("%SYSTEMFOLDER%", StringComparison.OrdinalIgnoreCase) &&
                  !tokenForLogic.Contains("%ROMSYSTEMFOLDER%", StringComparison.OrdinalIgnoreCase) &&
                  !tokenForLogic.Contains("%EMULATORFOLDER%", StringComparison.OrdinalIgnoreCase) &&
                  !tokenForLogic.Contains("%ROM%", StringComparison.OrdinalIgnoreCase) &&
                  !tokenForLogic.Contains("%NAME%", StringComparison.OrdinalIgnoreCase))))
            {
                return originalToken;
            }

            var processedToken = tokenForLogic;

            if (processedToken.Contains("%BASEFOLDER%", StringComparison.OrdinalIgnoreCase))
            {
                processedToken = processedToken.Replace("%BASEFOLDER%",
                    SanitizePathToken(BaseFolder), StringComparison.OrdinalIgnoreCase);
            }

            if (processedToken.Contains("%SYSTEMFOLDER%", StringComparison.OrdinalIgnoreCase))
            {
                var resolvedSystemFolderPaths = "";
                if (systemFolders is { Count: > 0 })
                {
                    var resolvedFolders = systemFolders
                        .Select(static folder => ResolveRelativeToAppDirectory(folder))
                        .Where(static resolved => !string.IsNullOrEmpty(resolved))
                        .Select(SanitizePathToken)
                        .ToList();

                    if (resolvedFolders.Count > 0) resolvedSystemFolderPaths = string.Join(";", resolvedFolders);
                }

                processedToken = processedToken.Replace("%SYSTEMFOLDER%", resolvedSystemFolderPaths,
                    StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(romSystemFolder) &&
                processedToken.Contains("%ROMSYSTEMFOLDER%", StringComparison.OrdinalIgnoreCase))
            {
                processedToken = processedToken.Replace("%ROMSYSTEMFOLDER%", SanitizePathToken(romSystemFolder),
                    StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(resolvedEmulatorFolderPath) &&
                processedToken.Contains("%EMULATORFOLDER%", StringComparison.OrdinalIgnoreCase))
            {
                processedToken = processedToken.Replace("%EMULATORFOLDER%",
                    SanitizePathToken(resolvedEmulatorFolderPath), StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(resolvedRomPath) &&
                processedToken.Contains("%ROM%", StringComparison.OrdinalIgnoreCase))
            {
                processedToken = processedToken.Replace("%ROM%", SanitizePathToken(resolvedRomPath),
                    StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(resolvedRomName) &&
                processedToken.Contains("%NAME%", StringComparison.OrdinalIgnoreCase))
            {
                processedToken = processedToken.Replace("%NAME%", resolvedRomName, StringComparison.OrdinalIgnoreCase);
            }

            processedToken = Environment.ExpandEnvironmentVariables(processedToken);

            var finalTokenValue = processedToken;

            if (isQuotedToken)
            {
                if (originalToken.StartsWith('"') || finalTokenValue.Contains('\''))
                    return $"\"{finalTokenValue.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

                return $"'{finalTokenValue}'";
            }

            // Quote any value containing whitespace. The old guard also skipped values
            // containing an apostrophe (e.g. "Bob's game"), which left the argument
            // unquoted and split it at the spaces on the command line.
            if (finalTokenValue.Contains(' ') && !finalTokenValue.Contains('"'))
            {
                return $"\"{finalTokenValue}\"";
            }

            return finalTokenValue;
        });

        // Drop edge whitespace left by the line-break collapse (and any leading/trailing
        // spaces in the stored template) so the command line never starts or ends with
        // a stray blank.
        return resolvedParameters.Trim();
    }

    /// <summary>
    ///     Substitutes legacy per-game placeholders with the current ROM context.
    ///     <c>%ROMFILE%</c> (<c>$romfile$</c>, <c>{romfile}</c>) resolves to the full ROM path;
    ///     <c>%ROMNAME%</c>, <c>%GAME%</c> (<c>$romname$</c>, <c>$game$</c>, <c>{romname}</c>, <c>{game}</c>)
    ///     resolve to the ROM file name without extension. Placeholders without available
    ///     context are left intact so callers keep the previous behavior.
    /// </summary>
    private static string SubstituteLegacyGamePlaceholders(string token, string? resolvedRomPath,
        string? resolvedRomName)
    {
        if (!string.IsNullOrEmpty(resolvedRomPath))
        {
            var sanitizedRomPath = SanitizePathToken(resolvedRomPath);
            token = token.Replace("%ROMFILE%", sanitizedRomPath, StringComparison.OrdinalIgnoreCase)
                .Replace("$romfile$", sanitizedRomPath, StringComparison.OrdinalIgnoreCase)
                .Replace("{romfile}", sanitizedRomPath, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrEmpty(resolvedRomName))
        {
            token = token.Replace("%ROMNAME%", resolvedRomName, StringComparison.OrdinalIgnoreCase)
                .Replace("%GAME%", resolvedRomName, StringComparison.OrdinalIgnoreCase)
                .Replace("$romname$", resolvedRomName, StringComparison.OrdinalIgnoreCase)
                .Replace("$game$", resolvedRomName, StringComparison.OrdinalIgnoreCase)
                .Replace("{romname}", resolvedRomName, StringComparison.OrdinalIgnoreCase)
                .Replace("{game}", resolvedRomName, StringComparison.OrdinalIgnoreCase);
        }

        return token;
    }

    /// <summary>
    ///     Resolves the given path to a full path relative to the application directory, handling the %BASEFOLDER%
    ///     placeholder.
    /// </summary>
    /// <param name="path">The path to resolve.</param>
    /// <param name="logger">Optional logger for path-resolution diagnostics.</param>
    /// <returns>The full resolved path, or null if the path could not be resolved.</returns>
    public static string? ResolveRelativeToAppDirectory(string? path, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxPathLength) return null;

        // Length check: a single quote satisfies both StartsWith and EndsWith, and
        // path[1..^1] on a length-1 string throws ArgumentOutOfRangeException.
        if (path.Length >= 2 &&
            ((path.StartsWith('"') && path.EndsWith('"')) ||
             (path.StartsWith('\'') && path.EndsWith('\''))))
        {
            path = path[1..^1];
        }

        string basePath;
        var remainingPath = path;

        // Inputs anchored at the app directory (placeholder or relative) must resolve
        // inside it; explicitly absolute paths are the caller's responsibility (CORE-17).
        var mustStayInAppDirectory = true;
        var containmentBase = AppDomain.CurrentDomain.BaseDirectory;

        if (path.StartsWith(BaseFolderPlaceholder, StringComparison.OrdinalIgnoreCase))
        {
            // On macOS the placeholder is the per-user content folder, not the .app bundle.
            basePath = BaseFolder;
            containmentBase = BaseFolder;
            remainingPath = path[BaseFolderPlaceholder.Length..];

            // Stored configurations use Windows separators after the placeholder
            // ("%BASEFOLDER%\roms\x"). Backslashes are ordinary characters on Unix, so
            // normalize them before trimming, otherwise the path resolves to a single
            // folder literally named "\roms\x". Normalize first so a leading backslash
            // does not survive TrimStart as a rooted path.
            if (!OperatingSystem.IsWindows())
            {
                remainingPath = remainingPath.Replace('\\', Path.DirectorySeparatorChar);
            }

            remainingPath = remainingPath.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        else if (Path.IsPathRooted(path))
        {
            basePath = "";
            mustStayInAppDirectory = false;
        }
        else
        {
            basePath = AppDomain.CurrentDomain.BaseDirectory;

            // A migrated/hand-edited value like "tools\retroarch\retroarch" uses Windows
            // separators; backslashes are ordinary characters on Unix, so the whole string
            // would resolve to one file name and the emulator is reported missing (LB-13).
            if (!OperatingSystem.IsWindows())
            {
                remainingPath = remainingPath.Replace('\\', Path.DirectorySeparatorChar);
                remainingPath = remainingPath.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        try
        {
            var combinedPath = Path.Combine(basePath, remainingPath);
            var fullPath = Path.GetFullPath(combinedPath);

            if (mustStayInAppDirectory &&
                !IsPathContainedInBaseFolder(fullPath, containmentBase))
            {
                logger?.Debug(
                    $"[PathHelper] Rejected path '{path}': resolves outside the base directory.");
                return null;
            }

            return fullPath;
        }
        catch (Exception ex)
        {
            logger?.Debug($"[PathHelper] Error resolving path '{path}' relative to app directory: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Resolves the full path of the user error log file, matching the exact location where Serilog writes it
    ///     (see the file sink configuration in the Avalonia <c>App.axaml.cs</c>:
    ///     '%LOCALAPPDATA%\SimpleLauncher\' + LogPath, defaulting to 'error_user.log').
    /// </summary>
    /// <param name="logFileName">
    ///     The log file name from configuration (LogPath key), or null to use the default
    ///     'error_user.log'.
    /// </param>
    /// <returns>The absolute path of the log file.</returns>
    public static string ResolveLogFilePath(string? logFileName)
    {
        return LogPaths.ResolveLogFilePath(logFileName);
    }

    /// <summary>
    ///     Resolves the full path of the user error log file from application configuration,
    ///     matching the exact location where Serilog writes it (see the file sink configuration
    ///     in the Avalonia <c>App.axaml.cs</c>: '%LOCALAPPDATA%\SimpleLauncher\' + 'LogPath',
    ///     defaulting to 'error_user.log').
    /// </summary>
    /// <param name="configuration">
    ///     The application configuration to read the 'LogPath' key from, or null to use the default
    ///     'error_user.log'.
    /// </param>
    /// <returns>The absolute path of the log file.</returns>
    public static string ResolveLogFilePath(IConfiguration? configuration)
    {
        return ResolveLogFilePath(configuration?["LogPath"]);
    }

    /// <summary>
    ///     Resolves the actual log file that should be opened for the user.
    /// </summary>
    /// <remarks>
    ///     The configured log file (see <see cref="ResolveLogFilePath(Microsoft.Extensions.Configuration.IConfiguration)" />) uses a fixed base name such as
    ///     <c>error_user.log</c>, but the Serilog sink is configured with a daily rolling interval
    ///     (<c>RollingInterval.Day</c>). As a result the file actually written to disk is date-stamped, e.g.
    ///     <c>error_user20260825.log</c>. Offering the fixed base name to the user therefore always fails with a
    ///     "file not found" error. This helper returns the most recently written date-stamped file when one exists,
    ///     falling back to the base name only when no rolling file has been created yet. If no matching file exists,
    ///     the original base path is returned so the caller can report that no log file has been created.
    /// </remarks>
    /// <param name="preferredPath">The preferred log path (typically from <see cref="ResolveLogFilePath(Microsoft.Extensions.Configuration.IConfiguration)" />).</param>
    /// <returns>The path of the most recently written matching log file, or <paramref name="preferredPath" /> if none exists.</returns>
    public static string ResolveActualLogFile(string? preferredPath)
    {
        return LogPaths.ResolveActualLogFile(preferredPath);
    }

    private static string CombineAndResolveRelativeToAppDirectory(string path1, string path2)
    {
        var resolvedPath1 = ResolveRelativeToAppDirectory(path1);

        if (string.IsNullOrEmpty(resolvedPath1)) return "";

        var combinedPath = Path.Combine(resolvedPath1, path2);
        return ResolveRelativeToAppDirectory(combinedPath) ?? "";
    }

    /// <summary>
    ///     Gets the file name of the given path without its extension.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The file name without its extension.</returns>
    public static string GetFileNameWithoutExtension(string path)
    {
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>
    ///     Gets the file name of the given path.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The file name including its extension.</returns>
    public static string GetFileName(string path)
    {
        return Path.GetFileName(path);
    }

    /// <summary>
    ///     Resolves the drive/mount that actually contains <paramref name="path" />. On Unix,
    ///     <see cref="Path.GetPathRoot(string)" /> always returns "/"; using that root would
    ///     report free space for the root filesystem instead of the actual target mount
    ///     (e.g. a separate /home or /tmp tmpfs). Windows UNC roots return <c>null</c> because
    ///     <see cref="DriveInfo" /> cannot represent them.
    /// </summary>
    /// <param name="path">The file or folder path to inspect.</param>
    /// <returns>The matching drive, or <c>null</c> when it cannot be determined (or is UNC).</returns>
    public static DriveInfo? GetDriveInfoForPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            var fullPath = Path.GetFullPath(path);

            if (!OperatingSystem.IsWindows())
            {
                DriveInfo? best = null;
                var bestRootLength = -1;

                foreach (var drive in DriveInfo.GetDrives())
                {
                    string root;
                    try
                    {
                        if (!drive.IsReady) continue;
                        root = Path.TrimEndingDirectorySeparator(drive.RootDirectory.FullName);
                        if (string.IsNullOrEmpty(root)) root = Path.DirectorySeparatorChar.ToString();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    var isFilesystemRoot = string.Equals(root, Path.DirectorySeparatorChar.ToString(),
                        StringComparison.Ordinal);
                    var matches = string.Equals(fullPath, root, StringComparison.Ordinal) ||
                                  (isFilesystemRoot
                                      ? fullPath.StartsWith(root, StringComparison.Ordinal)
                                      : fullPath.StartsWith(root + Path.DirectorySeparatorChar,
                                          StringComparison.Ordinal));
                    if (!matches || root.Length <= bestRootLength) continue;

                    best = drive;
                    bestRootLength = root.Length;
                }

                return best;
            }

            var windowsRoot = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(windowsRoot) || windowsRoot.StartsWith(@"\\", StringComparison.Ordinal))
                return null;

            return new DriveInfo(windowsRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                       or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Trims trailing directory separators from the given path token value.
    /// </summary>
    /// <param name="pathTokenValue">The path token value to sanitize.</param>
    /// <returns>The sanitized path token value, or an empty string if null or blank.</returns>
    public static string SanitizePathToken(string? pathTokenValue)
    {
        if (string.IsNullOrEmpty(pathTokenValue)) return "";

        return pathTokenValue.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    ///     Converts the given path to a long path format supported by Windows APIs, if it is not already.
    ///     On non-Windows platforms the path is returned untouched: the extended-length prefix is a
    ///     Windows-only concept, and prefixing a POSIX path would turn it into a literal filename that
    ///     does not exist (breaking existence checks, file sizes, file locks and deletions).
    /// </summary>
    /// <param name="path">The path to convert.</param>
    /// <returns>The long path representation of the given path, or null if the path is null.</returns>
    public static string? GetLongPath(string? path)
    {
        if (path == null) return null;

        if (!OperatingSystem.IsWindows()) return path;

        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        // The \\?\ prefix is only valid on fully-qualified absolute paths. Prefixing a
        // relative path (e.g. "images\default.png") produces an invalid path that makes
        // File.Exists return false, so relative paths are returned untouched (CORE-16).
        try
        {
            if (!Path.IsPathFullyQualified(path)) return path;
        }
        catch
        {
            return path;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path[2..];

        return @"\\?\" + path;
    }

    /// <summary>
    ///     Searches the given system folders for a file matching the given file name and returns its full path.
    /// </summary>
    /// <param name="systemFolders">The list of system folders to search.</param>
    /// <param name="fileName">The name of the file to find.</param>
    /// <param name="logger">Optional logger for recursive-search diagnostics.</param>
    /// <returns>The full path of the found file, or null if it was not found.</returns>
    public static string? FindFileInSystemFolders(IList<string>? systemFolders, string? fileName, ILogger? logger = null)
    {
        if (systemFolders == null || systemFolders.Count == 0 || string.IsNullOrEmpty(fileName)) return null;

        foreach (var folder in systemFolders)
        {
            var filePath = CombineAndResolveRelativeToAppDirectory(folder, fileName);
            if (string.IsNullOrEmpty(filePath)) continue;

            var longPath = GetLongPath(filePath);

            if (File.Exists(filePath) || File.Exists(longPath)) return filePath;
        }

        // The game browser scans system folders recursively (GetListOfFilesService), so favorites and
        // play-history records can reference files that live inside subfolders of a system folder.
        // Fall back to a recursive search, preserving the direct-hit priority of the loop above.
        foreach (var folder in systemFolders)
        {
            var resolvedFolder = ResolveRelativeToAppDirectory(folder);
            if (string.IsNullOrEmpty(resolvedFolder) || !Directory.Exists(resolvedFolder)) continue;

            try
            {
                // Legacy favorites/history entries may store a bare name without its
                // extension; match any extension in that case (WPF stores the full name).
                var searchPattern = Path.HasExtension(fileName) ? fileName : fileName + ".*";
                var match = Directory
                    .EnumerateFiles(resolvedFolder, searchPattern, new EnumerationOptions
                    {
                        MatchCasing = MatchCasing.CaseInsensitive,
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true
                    })
                    .FirstOrDefault();

                if (!string.IsNullOrEmpty(match)) return match;
            }
            catch (Exception ex)
            {
                logger?.Debug(
                    $"[PathHelper] Error searching subfolders of '{resolvedFolder}' for '{fileName}': {ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    ///     Finds which of the given system folders contains the given file path.
    /// </summary>
    /// <param name="systemFolders">The list of system folders to check.</param>
    /// <param name="primarySystemFolder">The primary system folder returned when no match is found.</param>
    /// <param name="filePath">The file path to locate within the folders.</param>
    /// <returns>The resolved folder containing the file, or the primary system folder if none contains it.</returns>
    public static string? FindContainingSystemFolder(IList<string>? systemFolders, string? primarySystemFolder,
        string? filePath)
    {
        if (systemFolders == null || systemFolders.Count == 0 || string.IsNullOrEmpty(filePath))
            return primarySystemFolder;

        var normalizedFilePath = Path.GetFullPath(filePath);

        foreach (var folder in systemFolders)
        {
            var resolvedFolder = ResolveRelativeToAppDirectory(folder);
            if (string.IsNullOrEmpty(resolvedFolder)) continue;

            var normalizedFolder = Path.GetFullPath(resolvedFolder);

            if (IsPathContainedInBaseFolder(normalizedFilePath, normalizedFolder)) return resolvedFolder;
        }

        return primarySystemFolder;
    }

    [GeneratedRegex("""
                    "[^"]*"|'[^']*'|\S+
                    """, RegexOptions.None, 1000)]
    private static partial Regex MyRegex();

    /// <summary>
    ///     Resolves the given folder path and returns it if the directory exists.
    /// </summary>
    /// <param name="folderPath">The folder path to resolve and validate.</param>
    /// <param name="logger">Optional logger for resolution diagnostics.</param>
    /// <returns>The resolved existing directory path, or null if it does not exist.</returns>
    public static string? TryGetExistingDirectory(string? folderPath, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return null;

        try
        {
            var resolved = ResolveRelativeToAppDirectory(folderPath);
            if (!string.IsNullOrEmpty(resolved) && Directory.Exists(resolved)) return resolved;
        }
        catch (Exception ex)
        {
            logger?.Debug($"[PathHelper] Error resolving '{folderPath}': {ex.Message}");
        }

        return null;
    }

    /// <summary>
    ///     Determines whether an existing file occupies the given path or one of its parent segments,
    ///     which makes it impossible to create a directory at that path.
    /// </summary>
    /// <param name="path">The path that should become a directory.</param>
    /// <param name="logger">Optional logger for inspection diagnostics.</param>
    /// <returns>True when an existing file blocks directory creation; false otherwise.</returns>
    public static bool IsPathBlockedByFile(string? path, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            var current = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(current))
            {
                if (Directory.Exists(current)) return false;
                if (File.Exists(current)) return true;

                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal)) return false;

                current = parent;
            }
        }
        catch (Exception ex)
        {
            logger?.Debug($"[PathHelper] Error inspecting '{path}': {ex.Message}");
        }

        return false;
    }

    /// <summary>
    ///     Attempts to find a file on disk matching the given path, tolerating Unicode normalization differences in the file
    ///     name.
    /// </summary>
    /// <param name="filePath">The file path to find.</param>
    /// <param name="logger">Optional logger for normalization-search diagnostics.</param>
    /// <returns>The path of the matching file or directory, or null if none was found.</returns>
    public static string? TryFindFileWithNormalizedPath(string? filePath, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        try
        {
            var directoryPath = Path.GetDirectoryName(filePath);
            var fileName = Path.GetFileName(filePath);

            if (string.IsNullOrEmpty(directoryPath) || string.IsNullOrEmpty(fileName)) return null;

            if (!Directory.Exists(directoryPath)) return null;

            var normalizedFileNames = new HashSet<string>(StringComparer.Ordinal)
            {
                fileName,
                fileName.Normalize(NormalizationForm.FormC),
                fileName.Normalize(NormalizationForm.FormD),
                fileName.Normalize(NormalizationForm.FormKC),
                fileName.Normalize(NormalizationForm.FormKD)
            };

            foreach (var existingFile in Directory.EnumerateFiles(directoryPath))
            {
                var existingFileName = Path.GetFileName(existingFile);

                foreach (var normalizedFileName in normalizedFileNames)
                {
                    if (existingFileName.Equals(normalizedFileName, StringComparison.OrdinalIgnoreCase))
                        return existingFile;
                }
            }

            foreach (var existingDir in Directory.EnumerateDirectories(directoryPath))
            {
                var existingDirName = Path.GetFileName(existingDir);

                foreach (var normalizedFileName in normalizedFileNames)
                {
                    if (existingDirName.Equals(normalizedFileName, StringComparison.OrdinalIgnoreCase))
                        return existingDir;
                }
            }
        }
        catch (Exception ex)
        {
            logger?.Debug($"[PathHelper] Error during normalization search: {ex.Message}");
        }

        return null;
    }
}