using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed itch.io games by inspecting the itch app library folder and creates shortcuts for them.
/// </summary>
internal partial class ScanItchioGames : IGamePlatformScanner
{
    /// <summary>
    ///     Scans the itch.io apps directory, parses each game's manifest, and creates launch shortcuts.
    /// </summary>
    /// <param name="gameScannerService">The scanner service providing shared helpers.</param>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="windowsRomsPath">The directory where game shortcuts are created.</param>
    /// <param name="windowsImagesPath">The directory where game images are stored.</param>
    /// <param name="ignoredGameNames">The set of game names to skip.</param>
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames)
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var itchUserData = Path.Combine(appData, "itch");
            var defaultLibraryPath = Path.Combine(itchUserData, "apps");

            if (!Directory.Exists(defaultLibraryPath)) return;

            foreach (var gameDir in Directory.GetDirectories(defaultLibraryPath))
            {
                try
                {
                    var dirInfo = new DirectoryInfo(gameDir);
                    var gameName = dirInfo.Name;
                    var manifestPath = FindManifest(gameDir);
                    List<ItchAction> actions = manifestPath == null
                        ? []
                        : ParseActions(await File.ReadAllLinesAsync(manifestPath));

                    // Playnite prefers the action literally named "play"; taking the first
                    // action could launch an editor, manual or uninstaller instead.
                    var namedPlay = actions.FirstOrDefault(static action =>
                        string.Equals(action.Name, "play", StringComparison.OrdinalIgnoreCase));
                    ItchAction? playAction = string.IsNullOrWhiteSpace(namedPlay.Path) ? null : namedPlay;

                    if (playAction is null)
                    {
                        var fallback = actions.FirstOrDefault(static action =>
                            !string.IsNullOrWhiteSpace(action.Path));
                        playAction = string.IsNullOrWhiteSpace(fallback.Path) ? null : fallback;
                    }

                    if (playAction is null) continue;

                    string? prettyName = null;
                    string? launchPath = null;
                    var isUrl = IsHttpUrl(playAction.Value.Path);

                    if (!isUrl)
                    {
                        launchPath = Path.IsPathRooted(playAction.Value.Path)
                            ? playAction.Value.Path
                            : Path.Combine(gameDir, playAction.Value.Path.Replace('/',
                                Path.DirectorySeparatorChar));

                        if (!File.Exists(launchPath)) continue;

                        var versionInfo = FileVersionInfo.GetVersionInfo(launchPath);
                        if (!string.IsNullOrWhiteSpace(versionInfo.ProductName)) prettyName = versionInfo.ProductName;
                    }

                    prettyName = StoreGameName.RemoveTrademarks(
                        string.IsNullOrWhiteSpace(prettyName)
                            ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(gameName.Replace("-", " "))
                            : prettyName);

                    if (string.IsNullOrEmpty(prettyName) || ignoredGameNames.Contains(prettyName)) continue;

                    var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(prettyName);

                    if (isUrl)
                    {
                        var urlPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");
                        await File.WriteAllTextAsync(urlPath, $"[InternetShortcut]\nURL={playAction.Value.Path}");
                    }
                    else
                    {
                        var batPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.bat");
                        var arguments = string.IsNullOrWhiteSpace(playAction.Value.Arguments)
                            ? ""
                            : $" {playAction.Value.Arguments}";
                        var batContent = "@echo off\r\n" +
                                         $"cd /d \"{Path.GetDirectoryName(launchPath!)}\"\r\n" +
                                         $"start \"\" \"{Path.GetFileName(launchPath!)}\"{arguments}";
                        await File.WriteAllTextAsync(batPath, batContent);
                    }

                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, prettyName, gameDir,
                        sanitizedGameName, windowsImagesPath, launchPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logErrors.Information(ex, $"Error processing itch.io game directory: {gameDir}");
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, $"Error processing itch.io game directory: {gameDir}");
                }
            }
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for itch.io games");
        }
    }

    private static string? FindManifest(string gameDir)
    {
        try
        {
            return Directory.GetFiles(gameDir, ".itch.toml", SearchOption.AllDirectories).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Parses the <c>[[actions]]</c> blocks of an itch <c>.itch.toml</c> manifest. Internal
    ///     so the action selection and argument handling can be tested without the file system.
    /// </summary>
    internal static List<ItchAction> ParseActions(IEnumerable<string> lines)
    {
        var actions = new List<ItchAction>();
        string? name = null;
        string? path = null;
        string? arguments = null;
        var inAction = false;

        void Commit()
        {
            if (inAction && !string.IsNullOrWhiteSpace(path))
                actions.Add(new ItchAction(name, path, arguments));

            name = null;
            path = null;
            arguments = null;
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("[[actions]]", StringComparison.Ordinal))
            {
                Commit();
                inAction = true;
                continue;
            }

            if (trimmed.StartsWith('[') && inAction)
            {
                Commit();
                inAction = false;
                continue;
            }

            if (!inAction || trimmed.StartsWith('#') || !trimmed.Contains('=')) continue;

            var separator = trimmed.IndexOf('=');
            var key = trimmed[..separator].Trim();
            var value = trimmed[(separator + 1)..].Trim();

            switch (key)
            {
                case "name":
                    name = value.Trim('"', '\'');
                    break;
                case "path":
                    path = value.Trim('"', '\'');
                    break;
                case "args":
                    arguments = string.Join(" ", QuotedArgRegex().Matches(value)
                        .Select(static match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value)
                        .Where(static argument => !string.IsNullOrWhiteSpace(argument))
                        .Select(static argument => argument.Contains(' ') ? $"\"{argument}\"" : argument));
                    break;
            }
        }

        Commit();
        return actions;
    }

    private static bool IsHttpUrl(string path)
    {
        return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    [SuppressMessage("Meziantou.Analyzer", "MA0023:UseRegexOptionsExplicitCapture",
        Justification = "Capturing groups are needed to extract quoted manifest arguments")]
    [GeneratedRegex("\"([^\"]*)\"|'([^']*)'", RegexOptions.None, 1000)]
    private static partial Regex QuotedArgRegex();

    /// <summary>A launch action declared by an itch.io manifest.</summary>
    internal readonly record struct ItchAction(string? Name, string Path, string? Arguments);
}
