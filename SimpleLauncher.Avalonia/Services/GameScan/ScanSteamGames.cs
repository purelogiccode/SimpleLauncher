using System.Diagnostics;
using System.Globalization;
using System.Security;
using Microsoft.Win32;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
#endif

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Steam games by reading the Steam installation registry entry,
///     library folders VDF, and app manifests, and creates shortcuts for them.
/// </summary>
internal class ScanSteamGames : IGamePlatformScanner
{
    /// <summary>
    ///     Name fragments that identify Steam runtimes, Proton builds and redistributables
    ///     instead of games. They are installed as regular Steam apps on Linux, so both the
    ///     native and the bottled Steam scanners filter them.
    /// </summary>
    internal static readonly string[] NonGameSteamNameFragments =
        ["steamworks common redistributables", "steam linux runtime", "proton "];

    /// <summary>Returns true for a Steam runtime, Proton build or redistributable.</summary>
    internal static bool IsNonGameSteamApp(string name)
    {
        return NonGameSteamNameFragments.Any(fragment =>
            name.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    private readonly ILogger _logger;
    private readonly ISteamVdfParser _vdfParser;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanSteamGames" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="vdfParser">The VDF parser used to read Steam configuration files.</param>
    public ScanSteamGames(ILogger logger, ISteamVdfParser vdfParser)
    {
        _logger = logger;
        _vdfParser = vdfParser;
    }

    /// <summary>
    ///     Locates all Steam library folders, scans their app manifests and source mods,
    ///     and creates shortcuts for the installed games.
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

        var libraryPaths = new List<string>();

        try
        {
            var steamPath = GetSteamInstallationPath();
            if (string.IsNullOrEmpty(steamPath))
            {
                _logger.Debug("[GameScannerService] Steam installation not found");
                return;
            }

            // 1. Add Default Library
            libraryPaths.Add(Path.Combine(steamPath, "steamapps"));

            // 2. Parse libraryfolders.vdf for external libraries
            var libraryFoldersVdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraryFoldersVdf))
            {
                try
                {
                    var vdfData = _vdfParser.Parse(libraryFoldersVdf, logErrors);
                    libraryPaths.AddRange(GetSteamLibraryFolders(vdfData, steamPath));
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, "Error parsing libraryfolders.vdf");
                }
            }

            // 3. Scan for Games in all libraries
            foreach (var libraryPath in libraryPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(libraryPath)) continue;

                string[] manifestFiles;
                try
                {
                    manifestFiles = Directory.GetFiles(libraryPath, "appmanifest_*.acf");
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible library paths
                    continue;
                }
                catch (IOException)
                {
                    continue;
                }

                foreach (var manifestFile in manifestFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ProcessSteamManifestAsync(gameScannerService, manifestFile, libraryPath, steamPath, logErrors,
                        windowsRomsPath, windowsImagesPath, ignoredGameNames, cancellationToken);
                }
            }

            // 4. Scan for GoldSrc mods. Playnite reads ModInstallPath from the Steam key
            // (typically the Half-Life folder) and skips Valve's own first-party mods.
            var modInstallPath = GetSteamRegistryValue("ModInstallPath");
            if (!string.IsNullOrEmpty(modInstallPath) && Directory.Exists(modInstallPath))
            {
                foreach (var modDir in Directory.GetDirectories(modInstallPath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var modFolderName = new DirectoryInfo(modDir).Name;
                    if (FirstPartyModPrefixes.Any(prefix =>
                            modFolderName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    await ProcessGoldSrcModAsync(gameScannerService, modDir, windowsRomsPath, windowsImagesPath,
                        logErrors, cancellationToken);
                }
            }

            // 5. Scan for Source Mods. Playnite uses the SourceModInstallPath registry value
            // and falls back to <Steam>\steamapps\sourcemods.
            var sourceModsPath = GetSteamRegistryValue("SourceModInstallPath")
                                 ?? Path.Combine(steamPath, "steamapps", "sourcemods");
            if (Directory.Exists(sourceModsPath))
            {
                string[] modDirectories;
                try
                {
                    modDirectories = Directory.GetDirectories(sourceModsPath);
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible sourcemods path
                    modDirectories = [];
                }
                catch (IOException)
                {
                    modDirectories = [];
                }

                foreach (var modDir in modDirectories)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Pass windowsImagesPath here
                    await ProcessSourceModAsync(gameScannerService, modDir, windowsRomsPath, windowsImagesPath,
                        logErrors, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for Steam games");
        }
    }

    private async Task ProcessSteamManifestAsync(GameScannerService gameScannerService, string manifestFile,
        string libraryPath, string steamPath, ILogger logErrors, string windowsRomsPath, string windowsImagesPath,
        ISet<string> ignoredGameNames, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var appData = _vdfParser.Parse(manifestFile, logErrors);
            if (appData.TryGetValue("AppState", out var appState) &&
                appState is Dictionary<string, object> appStateDict)
            {
                if (appStateDict.TryGetValue("appid", out var appIdObj) && appIdObj is string appId &&
                    appStateDict.TryGetValue("installdir", out var installDirObj) && installDirObj is string installDir)
                {
                    // SteamWorks Common Redistributables (228980) is a redistributable, not a game.
                    if (string.Equals(appId, "228980", StringComparison.Ordinal)) return;

                    // Playnite only imports apps whose manifest says FullyInstalled. A manifest
                    // can stay behind while a game is paused, partially downloaded or queued for
                    // removal; creating a shortcut for those apps produces broken entries.
                    if (!IsFullyInstalled(GetStringValue(appStateDict, "StateFlags"))) return;

                    var gameName = GetManifestName(appStateDict);
                    if (string.IsNullOrEmpty(gameName)) return;
                    if (ignoredGameNames.Contains(gameName)) return;
                    if (IsNonGameSteamApp(gameName)) return;

                    // Playnite skips soundtracks and apps whose install folder is gone.
                    if (!TryGetSteamInstallDirectory(libraryPath, installDir, out var gameInstallPath)) return;

                    gameName = StoreGameName.RemoveTrademarks(gameName);
                    var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
                    var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

                    // Playnite launches installed Steam games through the canonical
                    // rungameid URI; "steam://run" is only kept for mods below because
                    // the mod form needs the extra "-game <folder>" argument.
                    var shortcutContent = $"[InternetShortcut]\nURL=steam://rungameid/{appId}";
                    if (!await TryWriteShortcutAsync(shortcutPath, shortcutContent, logErrors)) return;

                    await TryCopySteamArtworkAsync(gameScannerService, logErrors, steamPath, appId, gameName,
                        sanitizedGameName, gameInstallPath, windowsImagesPath, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DirectoryNotFoundException ex)
        {
            // Expected condition: ROMs directory doesn't exist (e.g. app in protected location).
            // Log at Information level so the bug report API does not pick it up.
            logErrors.Information(ex,
                "Cannot create Steam shortcut: ROMs directory does not exist. Manifest: {ManifestFile}",
                manifestFile);
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, $"Error processing Steam manifest: {manifestFile}");
        }
    }

    /// <summary>
    ///     Extracts external Steam library folders from <c>libraryfolders.vdf</c>. Only numeric
    ///     keys are library indexes; the legacy format also has <c>TimeNextStatsReport</c> and
    ///     <c>ContentStatsID</c> string values that must never be mistaken for paths.
    /// </summary>
    internal static List<string> GetSteamLibraryFolders(IDictionary<string, object> vdfData, string steamPath)
    {
        var libraries = new List<string>();
        var rootNode = vdfData.TryGetValue("libraryfolders", out var value)
            ? value as Dictionary<string, object>
            : vdfData;
        if (rootNode == null) return libraries;

        foreach (var kvp in rootNode)
        {
            if (!int.TryParse(kvp.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;

            var libraryPath = kvp.Value switch
            {
                // Modern format: "0" { "path" "C:\\Games" ... }
                Dictionary<string, object> libData when
                    libData.TryGetValue("path", out var pathObj) && pathObj is string pathStr => pathStr,
                // Legacy format: "1" "C:\\Games"
                string legacyPath => legacyPath,
                _ => null
            };

            if (string.IsNullOrWhiteSpace(libraryPath) ||
                string.Equals(libraryPath, steamPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            libraries.Add(Path.Combine(libraryPath, "steamapps"));
        }

        return libraries;
    }

    /// <summary>
    ///     Returns true when the manifest's <c>StateFlags</c> contains the Steam
    ///     <c>FullyInstalled</c> bit (4). Playnite requires this before importing an app.
    /// </summary>
    internal static bool IsFullyInstalled(string? stateFlags)
    {
        return int.TryParse(stateFlags, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags) &&
               (flags & (int)SteamAppStateFlags.FullyInstalled) != 0;
    }

    /// <summary>
    ///     Reads the manifest name, falling back to the user-configured override that Steam
    ///     stores under <c>UserConfig.name</c> (Playnite has the same fallback).
    /// </summary>
    internal static string? GetManifestName(Dictionary<string, object> appState)
    {
        var name = GetStringValue(appState, "name");
        if (!string.IsNullOrWhiteSpace(name)) return name;

        if (appState.TryGetValue("UserConfig", out var userConfig) &&
            userConfig is Dictionary<string, object> userConfigDict)
        {
            var userName = GetStringValue(userConfigDict, "name");
            if (!string.IsNullOrWhiteSpace(userName)) return userName;
        }

        return null;
    }

    /// <summary>
    ///     Resolves the install folder under <c>steamapps\common</c>. A folder under
    ///     <c>steamapps\music</c> is a soundtrack, not a game, and is rejected. A missing
    ///     folder means the manifest is stale, so it is rejected too.
    /// </summary>
    internal static bool TryGetSteamInstallDirectory(string libraryPath, string installDir, out string gameInstallPath)
    {
        gameInstallPath = string.Empty;
        if (string.IsNullOrWhiteSpace(installDir)) return false;

        var commonPath = Path.Combine(libraryPath, "common", installDir);
        if (Directory.Exists(commonPath))
        {
            gameInstallPath = commonPath;
            return true;
        }

        // Soundtracks live in steamapps\music and stale manifests point at removed folders;
        // Playnite skips both, so a missing steamapps\common folder is not importable.
        return false;
    }

    private static string? GetStringValue(Dictionary<string, object> dictionary, string key)
    {
        return dictionary.TryGetValue(key, out var value) ? value as string : null;
    }

    private enum SteamAppStateFlags
    {
        FullyInstalled = 4
    }

    private async Task ProcessSourceModAsync(GameScannerService gameScannerService, string modDir,
        string windowsRomsPath, string windowsImagesPath, ILogger logErrors, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var gameInfoPath = Path.Combine(modDir, "gameinfo.txt");
            if (!File.Exists(gameInfoPath)) return;

            // 1. Parse gameinfo.txt using the existing VDF parser
            var vdfData = _vdfParser.Parse(gameInfoPath, logErrors);

            string? gameName = null;
            string? baseAppId = null;

            // Source mods store info under a "GameInfo" root key
            if (vdfData.TryGetValue("GameInfo", out var gi) && gi is Dictionary<string, object> gameInfo)
            {
                // Get the Display Name
                if (gameInfo.TryGetValue("game", out var nameObj)) gameName = nameObj.ToString();

                // Get the Base AppID (e.g., 243730 for Source SDK 2013)
                if (gameInfo.TryGetValue("FileSystem", out var fs) && fs is Dictionary<string, object> fileSystem)
                {
                    if (fileSystem.TryGetValue("SteamAppId", out var appIdObj))
                        baseAppId = appIdObj.ToString();
                }
            }

            // Fallback for name if not found in VDF
            if (string.IsNullOrEmpty(gameName)) gameName = new DirectoryInfo(modDir).Name;

            if (string.IsNullOrEmpty(baseAppId))
            {
                _logger.Debug($"[GameScannerService] Could not resolve Base AppID for mod: {gameName}. Skipping.");
                return;
            }

            var modFolderName = new DirectoryInfo(modDir).Name;
            var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
            var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

            // 2. Create the Shortcut
            // The protocol for mods is: steam://run/<BaseAppID>//-game <ModFolderName>
            var shortcutContent = $"[InternetShortcut]\nURL=steam://run/{baseAppId}//-game \"{modFolderName}\"";
            if (!await TryWriteShortcutAsync(shortcutPath, shortcutContent, logErrors)) return;

            // 3. Handle Icon/Image
            var destArtworkPath = Path.Combine(windowsImagesPath, $"{sanitizedGameName}.png");
            if (!File.Exists(destArtworkPath))
            {
                // Source mods usually have a game.ico in the root folder
#if WINDOWS
                var modIcon = Path.Combine(modDir, "game.ico");
                if (File.Exists(modIcon))
                    try
                    {
                        using var icon = new Icon(modIcon, 256, 256);
                        using var bmp = icon.ToBitmap();
                        var tempIconPath = Path.Combine(windowsImagesPath,
                            $".{sanitizedGameName}.{Guid.NewGuid():N}.tmp");
                        try
                        {
                            bmp.Save(tempIconPath, ImageFormat.Png);
                            AtomicFileWriter.Replace(tempIconPath, destArtworkPath);
                        }
                        finally
                        {
                            AtomicFileWriter.TryDelete(tempIconPath);
                        }
                    }
                    catch
                    {
                        /* Fallback to generic scan */
                    }
#endif

                if (!File.Exists(destArtworkPath))
                {
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, modDir, sanitizedGameName,
                        windowsImagesPath, cancellationToken: cancellationToken);
                }
            }

            _logger.Debug($"[GameScannerService] Created shortcut for Source Mod: {gameName}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DirectoryNotFoundException ex)
        {
            // Expected condition: ROMs directory doesn't exist (e.g. app in protected location).
            // Log at Information level so the bug report API does not pick it up.
            logErrors.Information(ex, "Cannot create Source Mod shortcut: ROMs directory does not exist. Mod: {ModDir}",
                modDir);
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, $"Error processing Source Mod in {modDir}");
        }
    }

    private static readonly string[] FirstPartyModPrefixes =
        ["bshift", "cstrike", "czero", "dmc", "dod", "gearbox", "ricochet", "tfc", "valve"];

    private static string? GetSteamRegistryValue(string valueName)
    {
        if (!OperatingSystem.IsWindows()) return null;

        string[] keyPaths =
        [
            @"HKEY_CURRENT_USER\Software\Valve\Steam",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam"
        ];

        foreach (var keyPath in keyPaths)
        {
            try
            {
                if (Registry.GetValue(keyPath, valueName, null) is string value &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    return value.Replace('/', Path.DirectorySeparatorChar);
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                // Expected: registry access can be restricted by policy. Try the next hive.
            }
        }

        return null;
    }

    /// <summary>
    ///     Writes a Steam shortcut, reporting a persistently locked file as an expected condition
    ///     instead of a bug-reportable error (bugs 70962, 70964).
    /// </summary>
    /// <returns>True when the shortcut was written; false when the file stayed locked.</returns>
    private static async Task<bool> TryWriteShortcutAsync(string shortcutPath, string content, ILogger logErrors)
    {
        try
        {
            await AtomicFileWriter.WriteAllTextAsync(shortcutPath, content);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logErrors.Information(ex,
                $"Cannot write the Steam shortcut because the file stays locked: {shortcutPath}");
            return false;
        }
    }

    /// <summary>
    ///     Processes a GoldSrc mod folder: <c>liblist.gam</c> supplies the display name and the
    ///     shortcut launches Half-Life (app 70) with <c>-game &lt;folder&gt;</c>.
    /// </summary>
    private static async Task ProcessGoldSrcModAsync(GameScannerService gameScannerService, string modDir,
        string windowsRomsPath, string windowsImagesPath, ILogger logErrors, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var libListPath = Path.Combine(modDir, "liblist.gam");
            if (!File.Exists(libListPath)) return;

            var folderName = new DirectoryInfo(modDir).Name;
            var gameName = ReadLibListValue(libListPath, "game");
            if (string.IsNullOrWhiteSpace(gameName)) gameName = folderName;
            gameName = StoreGameName.RemoveTrademarks(gameName);
            if (string.IsNullOrEmpty(gameName)) return;

            var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
            var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");
            var shortcutContent = $"[InternetShortcut]\nURL=steam://run/70//-game \"{folderName}\"";
            if (!await TryWriteShortcutAsync(shortcutPath, shortcutContent, logErrors)) return;

            await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, modDir, sanitizedGameName,
                windowsImagesPath, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DirectoryNotFoundException ex)
        {
            logErrors.Information(ex,
                "Cannot create GoldSrc mod shortcut: ROMs directory does not exist. Mod: {ModDir}", modDir);
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, $"Error processing GoldSrc mod in {modDir}");
        }
    }

    /// <summary>
    ///     Reads a quoted key from a GoldSrc <c>liblist.gam</c> file. The format is
    ///     <c>key "value"</c> without VDF braces, so the VDF parser cannot be used.
    /// </summary>
    internal static string? ReadLibListValue(string filePath, string key)
    {
        foreach (var line in File.ReadLines(filePath))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;

            var firstQuote = trimmed.IndexOf('"');
            var lastQuote = trimmed.LastIndexOf('"');
            if (firstQuote <= 0 || lastQuote <= firstQuote) continue;

            var parsedKey = trimmed[..firstQuote].Trim();
            if (!parsedKey.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;

            return trimmed[(firstQuote + 1)..lastQuote];
        }

        return null;
    }

    /// <summary>
    ///     Resolves the Steam installation from the registry (HKCU first, then both HKLM
    ///     views), falling back to a running <c>steam.exe</c>. Shared with the non-Steam
    ///     shortcut scanner, which reads <c>userdata</c> beside the installation.
    /// </summary>
    internal static string? GetSteamInstallationPath()
    {
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            // Prioritize HKCU as it reflects the current user's installation
            var steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;

            if (string.IsNullOrEmpty(steamPath))
            {
                steamPath = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath",
                    null) as string;
            }

            if (string.IsNullOrEmpty(steamPath))
            {
                steamPath = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath",
                    null) as string;
            }

            if (string.IsNullOrEmpty(steamPath)) steamPath = GetSteamPathFromProcess();

            // Portable / pre-registry installs still live in the default Program Files
            // location, which is also where the Playnite add-on looks as a last resort.
            if (string.IsNullOrEmpty(steamPath))
            {
                var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrWhiteSpace(programFilesX86))
                {
                    var candidate = Path.Combine(programFilesX86, "Steam");
                    if (Directory.Exists(candidate)) steamPath = candidate;
                }
            }

            return string.IsNullOrEmpty(steamPath)
                ? null
                : steamPath.Replace('/', Path.DirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Registry access can be restricted by policy; the caller falls back to the
            // process probe / Unix roots.
            return null;
        }
    }

    private static string? GetSteamPathFromProcess()
    {
        try
        {
            var steamProcess = Process.GetProcessesByName("steam").FirstOrDefault();
            return steamProcess?.MainModule?.FileName != null
                ? Path.GetDirectoryName(steamProcess.MainModule.FileName)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task TryCopySteamArtworkAsync(GameScannerService gameScannerService, ILogger logErrors,
        string steamPath, string appId, string gameName, string sanitizedGameName, string gameInstallPath,
        string windowsImagesPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // steamPath/appId are used by the Windows-only Steam cache copy below; log them
        // unconditionally so the parameters stay referenced on every target platform.
        logErrors.Debug($"Steam artwork copy for '{gameName}' (app {appId}) using Steam path '{steamPath}'.");

        var destArtworkPath = Path.Combine(windowsImagesPath, $"{sanitizedGameName}.png");
        if (File.Exists(destArtworkPath)) return;

        // 1. Try API first
        if (await gameScannerService.TryDownloadImageFromApiAsync(gameName, destArtworkPath, logErrors,
                cancellationToken))
            return;

        // 2. Try Steam's local artwork cache (System.Drawing conversion is Windows-only)
#if WINDOWS
        var cachePath = Path.Combine(steamPath, "appcache", "librarycache");
        if (Directory.Exists(cachePath))
        {
            string[] searchPatterns =
            [
                $"{appId}_library_600x900.jpg",
                $"{appId}_header.jpg",
                $"{appId}_library_hero.jpg"
            ];

            foreach (var pattern in searchPatterns)
            {
                var sourcePath = Path.Combine(cachePath, pattern);
                if (File.Exists(sourcePath))
                    try
                    {
                        // Convert JPG to PNG through a temp file: the destination can be held
                        // open by antivirus or an overlapping scan (bugs 70960-70964).
                        using var image = Image.FromFile(sourcePath);
                        var destDirectory = Path.GetDirectoryName(destArtworkPath);
                        if (string.IsNullOrEmpty(destDirectory)) destDirectory = Directory.GetCurrentDirectory();
                        var tempArtworkPath = Path.Combine(destDirectory,
                            $".{sanitizedGameName}.{Guid.NewGuid():N}.tmp");
                        try
                        {
                            image.Save(tempArtworkPath, ImageFormat.Png);
                            AtomicFileWriter.Replace(tempArtworkPath, destArtworkPath);
                        }
                        finally
                        {
                            AtomicFileWriter.TryDelete(tempArtworkPath);
                        }

                        return; // Successfully converted and saved
                    }
                    catch (DirectoryNotFoundException ex)
                    {
                        // Expected condition: images directory doesn't exist (e.g. app in protected location).
                        // Log at Information level so the bug report API does not pick it up.
                        logErrors.Information(ex,
                            "Cannot save Steam artwork: images directory does not exist. Game: {SanitizedGameName}",
                            sanitizedGameName);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
                    {
                        // Expected condition: GDI+ or the file system refused a locked/protected target.
                        logErrors.Information(ex,
                            $"Cannot save Steam artwork for {sanitizedGameName} (Source: {sourcePath})");
                    }
                    catch (Exception ex)
                    {
                        logErrors.Error(ex,
                            $"Error converting Steam artwork from JPG to PNG for {sanitizedGameName} (Source: {sourcePath})");
                    }
            }
        }
#endif

        // 3. Fallback to EXE icon if no artwork was found
        cancellationToken.ThrowIfCancellationRequested();
        await gameScannerService.ExtractIconFromGameFolderAsync(logErrors, gameInstallPath, sanitizedGameName,
            windowsImagesPath, cancellationToken: cancellationToken);
    }
}