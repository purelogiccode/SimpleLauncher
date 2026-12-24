using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Rockstar Games by matching uninstall strings against known title IDs
///     and creates shortcuts for them.
/// </summary>
internal partial class ScanRockstarGames : IGamePlatformScanner
{
    // Mapping from TitleId to Name and Executable
    private static readonly List<RockstarGameDef> Games =
    [
        new() { TitleId = "gta5", Name = "Grand Theft Auto V", Exe = "PlayGTAV.exe" },
        new() { TitleId = "gta5_gen9", Name = "Grand Theft Auto V Enhanced", Exe = "GTA5_Enhanced_BE.exe" },
        new() { TitleId = "rdr2", Name = "Red Dead Redemption 2", Exe = "RDR2.exe" },
        new() { TitleId = "rdr", Name = "Red Dead Redemption", Exe = "RDR.exe" },
        new() { TitleId = "lanoire", Name = "L.A. Noire", Exe = "LANoire.exe" },
        new() { TitleId = "lanoirevr", Name = "L.A. Noire: The VR Case Files", Exe = "LANoireVR.exe" },
        new() { TitleId = "mp3", Name = "Max Payne 3", Exe = "MaxPayne3.exe" },
        new() { TitleId = "gtasa", Name = "Grand Theft Auto: San Andreas", Exe = "gta_sa.exe" },
        new() { TitleId = "gta3", Name = "Grand Theft Auto III", Exe = "gta3.exe" },
        new() { TitleId = "gtavc", Name = "Grand Theft Auto: Vice City", Exe = "gta-vc.exe" },
        new() { TitleId = "bully", Name = "Bully: Scholarship Edition", Exe = "Bully.exe" },
        new() { TitleId = "gta4", Name = "Grand Theft Auto IV", Exe = "GTAIV.exe" },
        new()
        {
            TitleId = "gta3unreal", Name = "Grand Theft Auto III: The Definitive Edition",
            Exe = "Gameface/Binaries/Win64/LibertyCity.exe"
        },
        new()
        {
            TitleId = "gtavcunreal", Name = "Grand Theft Auto: Vice City – The Definitive Edition",
            Exe = "Gameface/Binaries/Win64/ViceCity.exe"
        },
        new()
        {
            TitleId = "gtasaunreal", Name = "Grand Theft Auto: San Andreas – The Definitive Edition",
            Exe = "Gameface/Binaries/Win64/SanAndreas.exe"
        }
    ];

    /// <summary>
    ///     Scans the registry uninstall entries for known Rockstar title IDs and creates shortcuts and cover images.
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
            var seenTitleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var program in UninstallRegistryReader.GetUninstallPrograms(logErrors))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (string.IsNullOrWhiteSpace(program.UninstallString)) continue;

                    var match = MyRegex().Match(program.UninstallString);
                    if (!match.Success) continue;

                    var titleId = match.Groups[1].Value.Trim();
                    var gameDef = Games.FirstOrDefault(g =>
                        g.TitleId.Equals(titleId, StringComparison.OrdinalIgnoreCase));
                    if (gameDef == null) continue;

                    var installLocation = program.InstallLocation?.Trim('"');
                    if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation)) continue;
                    if (!seenTitleIds.Add(titleId)) continue;

                    var gameName = StoreGameName.RemoveTrademarks(gameDef.Name);
                    if (ignoredGameNames.Contains(gameName)) continue;

                    var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
                    var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

                    var shortcutContent = $"[InternetShortcut]\nURL=rockstargames://launch/{titleId}";
                    await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

                    var exePath = Path.Combine(installLocation, gameDef.Exe);
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, installLocation,
                        sanitizedGameName, windowsImagesPath, exePath, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logErrors.Information(ex,
                        $"Error processing Rockstar uninstall entry: {program.RegistryKeyName}");
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex,
                        $"Error processing Rockstar uninstall entry: {program.RegistryKeyName}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for Rockstar games");
        }
    }

    [SuppressMessage("Meziantou.Analyzer", "MA0023:UseRegexOptionsExplicitCapture",
        Justification = "Capturing group is needed to extract the Rockstar title id")]
    [GeneratedRegex(@"(?:Launcher|uninstall)\.exe.+uninstall=(.+)$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex MyRegex();
}
