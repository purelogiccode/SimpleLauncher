using System.Globalization;
using System.Text.Json;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed GOG games via the Windows uninstall registry and creates shortcuts for them.
/// </summary>
internal class ScanGogGames : IGamePlatformScanner
{
    /// <summary>
    ///     Scans the registry for GOG.com installations and creates launch shortcuts and cover images.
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
            var seenGameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Playnite reads HKLM and HKCU in both registry views. GOG installs can be
            // per-user, and reading only WOW6432Node misses both cases.
            foreach (var program in UninstallRegistryReader.GetUninstallPrograms(logErrors))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!string.Equals(program.Publisher, "GOG.com", StringComparison.OrdinalIgnoreCase)) continue;
                    if (program.RegistryKeyName.StartsWith("GOGPACK", StringComparison.OrdinalIgnoreCase)) continue;

                    // GOG uninstall keys are "<gameId>_is1"; Playnite only accepts this shape.
                    if (!program.RegistryKeyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase)) continue;
                    var gameId = program.RegistryKeyName[..^4];
                    if (!long.TryParse(gameId, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;

                    var installLocation = program.InstallLocation?.Trim('"');
                    if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation)) continue;

                    var displayName = StoreGameName.RemoveTrademarks(program.DisplayName);
                    if (string.IsNullOrEmpty(displayName) || ignoredGameNames.Contains(displayName)) continue;

                    var gameInfo = await ReadGameInfoAsync(gameId, installLocation, cancellationToken);
                    if (gameInfo == null) continue;

                    // A different rootGameId (or no primary play task) means this entry is a
                    // DLC/soundtrack, not a launchable game.
                    if (!string.IsNullOrEmpty(gameInfo.RootGameId) &&
                        !string.Equals(gameInfo.RootGameId, gameInfo.GameId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var launch = BuildLaunchShortcut(gameInfo, installLocation);
                    if (launch == null || !seenGameIds.Add(gameId)) continue;

                    var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(displayName);
                    var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}{launch.Value.Extension}");
                    await AtomicFileWriter.WriteAllTextAsync(shortcutPath, launch.Value.Content);

                    var mainExePath = launch.Value.ExecutablePath;
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, displayName, installLocation,
                        sanitizedGameName, windowsImagesPath, mainExePath, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    logErrors.Information(ex,
                        $"Error processing GOG game registry key: {program.RegistryKeyName}");
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, $"Error processing GOG game registry key: {program.RegistryKeyName}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for GOG games");
        }
    }

    /// <summary>
    ///     Reads <c>goggame-{id}.info</c>; returns null when the manifest is missing or
    ///     malformed (expected for DLC-only or partially removed installs).
    /// </summary>
    private static async Task<GogGameInfo?> ReadGameInfoAsync(string gameId, string installLocation,
        CancellationToken cancellationToken)
    {
        var infoFile = Path.Combine(installLocation, $"goggame-{gameId}.info");
        if (!File.Exists(infoFile)) return null;

        var json = await File.ReadAllTextAsync(infoFile, cancellationToken);
        return JsonSerializer.Deserialize<GogGameInfo>(json);
    }

    /// <summary>
    ///     Builds the best launch shortcut for a GOG install. Playnite converts every primary
    ///     play task (file tasks plus URL tasks) and preserves its arguments and working
    ///     directory; the previous scanner only used the first FileTask and dropped both.
    /// </summary>
    internal static GogLaunchShortcut? BuildLaunchShortcut(GogGameInfo gameInfo, string installLocation)
    {
        var primaryTasks = gameInfo.PlayTasks?.Where(static task => task.IsPrimary).ToList();
        if (primaryTasks is not { Count: > 0 }) return null;

        // Prefer a file task; URL tasks are a fallback for games whose launcher is a web UI.
        foreach (var task in primaryTasks)
        {
            if (!string.Equals(task.Type, "FileTask", StringComparison.OrdinalIgnoreCase)) continue;

            var relativePath = task.Path?.Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relativePath)) continue;

            var executablePath = Path.Combine(installLocation, relativePath);
            if (!File.Exists(executablePath)) continue;

            var workingDirectory = installLocation;
            if (!string.IsNullOrWhiteSpace(task.WorkingDir))
            {
                workingDirectory = Path.Combine(installLocation,
                    task.WorkingDir.Replace('/', Path.DirectorySeparatorChar));

                // Some games (for example The Witcher 3) put the executable path inside
                // workingDir; Playnite strips the prefix so "start" resolves the real file.
                if (executablePath.StartsWith(workingDirectory + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    executablePath = executablePath[(workingDirectory.Length + 1)..];
                }
            }

            var arguments = string.IsNullOrWhiteSpace(task.Arguments) ? "" : $" {task.Arguments.Trim()}";
            var content = "@echo off\r\n" +
                          $"cd /d \"{workingDirectory}\"\r\n" +
                          $"start \"\" \"{executablePath}\"{arguments}";

            return new GogLaunchShortcut(".bat", content, Path.Combine(installLocation, relativePath));
        }

        var urlTask = primaryTasks.FirstOrDefault(static task =>
            string.Equals(task.Type, "URLTask", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(task.Link));
        if (urlTask?.Link is { } link)
        {
            return new GogLaunchShortcut(".url", $"[InternetShortcut]\nURL={link}", null);
        }

        return null;
    }

    /// <summary>A generated GOG launch shortcut and the executable used for its icon.</summary>
    internal readonly record struct GogLaunchShortcut(string Extension, string Content, string? ExecutablePath);
}
