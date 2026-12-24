using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans Linux <c>.desktop</c> entries whose categories mark them as games. This covers
///     native packages and Flatpak/Snap exports that do not have a dedicated storefront
///     manifest scanner.
/// </summary>
internal sealed class ScanLinuxDesktopGames : IGamePlatformScanner
{
    private static readonly HashSet<string> LauncherNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "heroic", "heroic games launcher", "lutris", "epic games launcher", "gog galaxy",
        "battle.net", "ea app", "ubisoft connect", "rockstar games launcher", "itch", "bottles",
        "wine", "proton"
    };

    private static readonly string[] ExecFieldCodes =
        ["%f", "%F", "%u", "%U", "%i", "%c", "%k", "%d", "%D", "%n", "%N", "%v", "%m"];

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in UnixGamePaths.DesktopApplicationRoots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] files;
            try
            {
                files = Directory.GetFiles(root, "*.desktop", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LinuxDesktopEntry? entry;
                try
                {
                    entry = Parse(await File.ReadAllTextAsync(file, cancellationToken));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logErrors.Information(ex, $"Cannot read desktop entry: {file}");
                    continue;
                }

                if (entry is null) continue;
                var game = entry.Value;
                if (ignoredGameNames.Contains(game.Name) || LauncherNames.Contains(game.Name)) continue;
                if (!seen.Add(game.Name)) continue;

                var title = StoreGameName.RemoveTrademarks(game.Name);
                if (string.IsNullOrWhiteSpace(title)) continue;

                try
                {
                    await StoreShortcutWriter.WriteCommandLineAsync(windowsRomsPath, title,
                        string.IsNullOrWhiteSpace(game.WorkingDirectory) ? null : game.WorkingDirectory,
                        game.Exec);
                }
                catch (InvalidOperationException ex)
                {
                    logErrors.Information(ex, $"Desktop entry has no launch command: {file}");
                    continue;
                }

                var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
                var installPath = !string.IsNullOrWhiteSpace(game.WorkingDirectory) &&
                                  Directory.Exists(game.WorkingDirectory)
                    ? game.WorkingDirectory
                    : UnixGamePaths.Home;
                await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installPath, sanitized,
                    windowsImagesPath, cancellationToken: cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Parses a desktop entry and returns it only when it is a visible application in the
    ///     <c>Game</c> category. Exposed for tests.
    /// </summary>
    internal static LinuxDesktopEntry? Parse(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inDesktopEntry = false;
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                inDesktopEntry = trimmed.Equals("[Desktop Entry]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inDesktopEntry || trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var separator = trimmed.IndexOf('=');
            if (separator <= 0) continue;
            values[trimmed[..separator].Trim()] = trimmed[(separator + 1)..].Trim();
        }

        if (!values.TryGetValue("Type", out var type) ||
            !type.Equals("Application", StringComparison.OrdinalIgnoreCase)) return null;
        if (values.TryGetValue("NoDisplay", out var noDisplay) &&
            noDisplay.Equals("true", StringComparison.OrdinalIgnoreCase)) return null;
        if (values.TryGetValue("Hidden", out var hidden) &&
            hidden.Equals("true", StringComparison.OrdinalIgnoreCase)) return null;

        if (!values.TryGetValue("Categories", out var categories) ||
            !categories.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(static category => category.Equals("Game", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (!values.TryGetValue("Exec", out var exec) || string.IsNullOrWhiteSpace(exec)) return null;
        foreach (var code in ExecFieldCodes) exec = exec.Replace(code, string.Empty, StringComparison.Ordinal);
        exec = exec.Trim();
        if (exec.Length == 0) return null;

        if (values.TryGetValue("Terminal", out var terminal) &&
            terminal.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            // Terminal games would need a terminal emulator; they are not direct launches.
            return null;
        }

        var name = values.GetValueOrDefault("Name");
        if (string.IsNullOrWhiteSpace(name)) return null;

        return new LinuxDesktopEntry(name.Trim(), exec,
            values.GetValueOrDefault("Path")?.Trim() ?? string.Empty);
    }

    /// <summary>A visible Linux desktop entry in the Game category.</summary>
    internal readonly record struct LinuxDesktopEntry(string Name, string Exec, string WorkingDirectory);
}
