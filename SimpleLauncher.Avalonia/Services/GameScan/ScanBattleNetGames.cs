using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Battle.net games and creates shortcuts for them.
/// </summary>
internal partial class ScanBattleNetGames : IGamePlatformScanner
{
    // Mapping from the internal id found in the uninstall string to the display name and
    // the product id Battle.net expects. The product id is not the same as the internal id
    // (WoW vs wow, D3 vs diablo3); launching with the internal id fails for several titles.
    private static readonly List<BNetAppDef> AppDefinitions =
    [
        new() { InternalId = "wow", ProductId = "WoW", Name = "World of Warcraft" },
        new() { InternalId = "diablo3", ProductId = "D3", Name = "Diablo III" },
        new() { InternalId = "s2", ProductId = "S2", Name = "StarCraft II" },
        new() { InternalId = "s1", ProductId = "S1", Name = "StarCraft" },
        new() { InternalId = "hs_beta", ProductId = "WTCG", Name = "Hearthstone" },
        new() { InternalId = "heroes", ProductId = "Hero", Name = "Heroes of the Storm" },
        new() { InternalId = "prometheus", ProductId = "Pro", Name = "Overwatch 2" },
        new() { InternalId = "viper", ProductId = "VIPR", Name = "Call of Duty: Black Ops 4" },
        new() { InternalId = "odin", ProductId = "ODIN", Name = "Call of Duty: Modern Warfare" },
        new() { InternalId = "w3", ProductId = "W3", Name = "Warcraft III: Reforged" },
        new() { InternalId = "lazarus", ProductId = "LAZR", Name = "Call of Duty: Modern Warfare 2 Campaign Remastered" },
        new() { InternalId = "zeus", ProductId = "ZEUS", Name = "Call of Duty: Black Ops Cold War" },
        new() { InternalId = "wlby", ProductId = "WLBY", Name = "Crash Bandicoot 4" },
        new() { InternalId = "osi", ProductId = "OSI", Name = "Diablo II: Resurrected" },
        new() { InternalId = "rtro", ProductId = "RTRO", Name = "Blizzard Arcade Collection" },
        new() { InternalId = "fore", ProductId = "FORE", Name = "Call of Duty: Vanguard" },
        new() { InternalId = "anbs", ProductId = "ANBS", Name = "Diablo Immortal" },
        new() { InternalId = "auks", ProductId = "AUKS", Name = "Call of Duty: Modern Warfare II" },
        new() { InternalId = "Fen", ProductId = "Fen", Name = "Diablo IV" },
        new() { InternalId = "gryphon", ProductId = "GRY", Name = "Warcraft Rumble" },
        new() { InternalId = "w1", ProductId = "W1", Name = "Warcraft: Orcs & Humans" },
        new() { InternalId = "w2", ProductId = "W2", Name = "Warcraft II: Battle.net Edition" },
        new() { InternalId = "w1r", ProductId = "W1R", Name = "Warcraft: Remastered" },
        new() { InternalId = "w2r", ProductId = "W2R", Name = "Warcraft II: Remastered" },
        new() { InternalId = "d1", ProductId = "D1", Name = "Diablo" },
        new() { InternalId = "aris", ProductId = "ARIS", Name = "Doom: The Dark Ages" },
        new() { InternalId = "scorpio", ProductId = "SCOR", Name = "Sea of Thieves" },
        new() { InternalId = "arkansas", ProductId = "ARK", Name = "The Outer Worlds 2" },
        new() { InternalId = "libra", ProductId = "LBRA", Name = "Tony Hawk's Pro Skater 3 + 4" },
        new() { InternalId = "pinta", ProductId = "PNTA", Name = "Call of Duty: Modern Warfare III" },
        new() { InternalId = "aqua", ProductId = "AQUA", Name = "Avowed" },
        // Classic (non-Battle.net-client) installs are launched from their executable.
        new()
        {
            InternalId = "Diablo II", ProductId = "D2", Name = "Diablo II", IsClassic = true,
            Exe = "Diablo II.exe"
        },
        new()
        {
            InternalId = "Warcraft III", ProductId = "W3C", Name = "Warcraft III", IsClassic = true,
            Exe = "Warcraft III.exe"
        }
    ];

    /// <summary>
    ///     Definitions ordered by the longest internal id first, so a remaster such as
    ///     <c>w1r</c> is not shadowed by its base game <c>w1</c>.
    /// </summary>
    private static readonly List<BNetAppDef> AppDefinitionsByLength =
        AppDefinitions.OrderByDescending(static definition => definition.InternalId.Length).ToList();

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var processedProductIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Playnite reads HKLM and HKCU in both registry views; per-user Battle.net
            // installs (and 64-bit-only ones) are invisible to the old WOW6432Node-only loop.
            foreach (var program in UninstallRegistryReader.GetUninstallPrograms(logErrors))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var displayName = program.DisplayName;
                    if (string.IsNullOrWhiteSpace(displayName)) continue;

                    // Playnite skips public test/beta clients; their uninstall entries point
                    // at the same games but are not the user's installed game.
                    if (displayName.EndsWith("Test", StringComparison.OrdinalIgnoreCase) ||
                        displayName.EndsWith("Beta", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(program.UninstallString)) continue;
                    var match = MyRegex().Match(program.UninstallString);

                    if (match.Success)
                    {
                        var uid = match.Groups[1].Value;
                        var def = AppDefinitionsByLength.FirstOrDefault(a =>
                            !a.IsClassic && uid.StartsWith(a.InternalId, StringComparison.OrdinalIgnoreCase));
                        if (def == null) continue;

                        var installLocation = program.InstallLocation;
                        if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation))
                            continue;

                        if (!processedProductIds.Add(def.ProductId)) continue;

                        await CreateModernShortcutAsync(gameScannerService, logErrors, def, installLocation,
                            windowsRomsPath, windowsImagesPath, ignoredGameNames, cancellationToken);
                    }
                    else if (string.Equals(program.Publisher, "Blizzard Entertainment",
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        // Classic games do not go through Battle.net.exe; Playnite requires
                        // the Blizzard publisher and a real executable in the install folder.
                        var def = AppDefinitions.FirstOrDefault(a =>
                            a.IsClassic && displayName.Equals(a.InternalId, StringComparison.OrdinalIgnoreCase));
                        if (def == null) continue;

                        var installLocation = program.InstallLocation;
                        if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation))
                            continue;

                        var exePath = Path.Combine(installLocation, def.Exe);
                        if (!File.Exists(exePath)) continue;
                        if (!processedProductIds.Add(def.ProductId)) continue;

                        var gameName = StoreGameName.RemoveTrademarks(def.Name);
                        if (ignoredGameNames.Contains(gameName)) continue;

                        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
                        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.bat");
                        var batContent =
                            $"@echo off\r\ncd /d \"{installLocation}\"\r\nstart \"\" \"{def.Exe}\"";
                        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, batContent);

                        await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, installLocation,
                            sanitizedGameName, windowsImagesPath, exePath, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logErrors.Information(ex,
                        $"Error processing Battle.net uninstall entry: {program.RegistryKeyName}");
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex,
                        $"Error processing Battle.net uninstall entry: {program.RegistryKeyName}");
                }
            }

            // The Battle.net client does not create uninstall keys for every game. Playnite
            // falls back to the agent's product.db for exactly this case.
            var productDbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Battle.net", "Agent", "product.db");
            foreach (var product in BattleNetProductDbReader.Read(productDbPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var def = AppDefinitions.FirstOrDefault(a =>
                    !a.IsClassic && string.Equals(a.InternalId, product.InternalId, StringComparison.OrdinalIgnoreCase));
                if (def == null) continue;

                var installLocation = product.InstallPath.Replace('/', Path.DirectorySeparatorChar).Trim('"');
                if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation)) continue;
                if (!processedProductIds.Add(def.ProductId)) continue;

                await CreateModernShortcutAsync(gameScannerService, logErrors, def, installLocation,
                    windowsRomsPath, windowsImagesPath, ignoredGameNames, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for Battle.net games");
        }
    }

    private static async Task CreateModernShortcutAsync(GameScannerService gameScannerService, ILogger logErrors,
        BNetAppDef def, string installLocation, string windowsRomsPath, string windowsImagesPath,
        ISet<string> ignoredGameNames, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gameName = StoreGameName.RemoveTrademarks(def.Name);
        if (ignoredGameNames.Contains(gameName)) return;

        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(gameName);
        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

        var launchId = string.IsNullOrWhiteSpace(def.ProductId) ? def.InternalId : def.ProductId;
        var shortcutContent = $"[InternetShortcut]\nURL=battlenet://{launchId}";
        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

        await gameScannerService.FindAndSaveGameImageAsync(logErrors, gameName, installLocation,
            sanitizedGameName, windowsImagesPath, cancellationToken: cancellationToken);
    }

    [SuppressMessage("Meziantou.Analyzer", "MA0023:UseRegexOptionsExplicitCapture",
        Justification = "Capturing group is needed to extract the Battle.net uid")]
    [GeneratedRegex(@"Battle\.net.*--uid=(.*?)(?:\s|$)", RegexOptions.None, 1000)]
    private static partial Regex MyRegex();
}
