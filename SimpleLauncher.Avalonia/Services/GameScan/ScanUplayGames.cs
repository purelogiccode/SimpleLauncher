using Microsoft.Win32;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Ubisoft Connect (Uplay) games via the registry and creates shortcuts for them.
/// </summary>
internal class ScanUplayGames : IGamePlatformScanner
{
    /// <summary>
    ///     Scans the Ubisoft Launcher registry keys for installed games and creates shortcuts and cover images.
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
            // Most apps checks both registry views
            var registryViews = new[] { RegistryView.Registry32, RegistryView.Registry64 };
            const string ubiRegKey = @"SOFTWARE\Ubisoft\Launcher\Installs";
            var seenGameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var view in registryViews)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view).OpenSubKey(ubiRegKey);
                if (baseKey == null) continue;

                foreach (var gameId in baseKey.GetSubKeyNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        using var gameKey = baseKey.OpenSubKey(gameId);
                        if (gameKey == null) continue;

                        var installDir = (gameKey.GetValue("InstallDir") as string)?.Trim('"');
                        if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) continue;

                        // A 32-bit install is visible from both registry views; without
                        // this guard the same game is processed (and the image API hit)
                        // twice on 64-bit Windows. Checked after the install directory so
                        // an incomplete 32-bit entry cannot hide a valid 64-bit one.
                        if (!seenGameIds.Add(gameId)) continue;

                        var gameExe = gameKey.GetValue("ExecPath") as string;
                        // Clean up path separators
                        installDir = installDir.Replace('/', Path.DirectorySeparatorChar);

                        var gameName = StoreGameName.RemoveTrademarks(
                            new DirectoryInfo(installDir).Name.Replace(" Edition", "").Trim());
                        if (string.IsNullOrEmpty(gameName) || ignoredGameNames.Contains(gameName)) continue;

                        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
                        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

                        var shortcutContent = $"[InternetShortcut]\nURL=uplay://launch/{gameId}";
                        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

                        string? fullExePath = null;
                        if (!string.IsNullOrEmpty(gameExe) && File.Exists(gameExe)) fullExePath = gameExe;

                        await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, installDir,
                            sanitizedGameName, windowsImagesPath, fullExePath, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        logErrors.Error(ex, $"Error processing Ubisoft game registry key: {gameId}");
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
            logErrors.Error(ex, "An error occurred while scanning for Ubisoft games");
        }
    }
}