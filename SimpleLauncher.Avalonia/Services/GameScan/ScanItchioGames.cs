using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed itch.io games. Playnite reads the butler install database through
///     its daemon; SimpleLauncher reads the same SQLite database directly (plus the legacy
///     <c>apps</c> folder) so games installed to a custom location are discovered too. The
///     game's own <c>.itch.toml</c> still supplies the play action.
/// </summary>
internal partial class ScanItchioGames : IGamePlatformScanner
{
    /// <summary>
    ///     Scans itch.io caves and legacy app folders, parses each game's manifest, and
    ///     creates launch shortcuts.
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
        try
        {
            var seenGameIds = new HashSet<string>(StringComparer.Ordinal);
            var processedFolders = new HashSet<string>(OperatingSystem.IsLinux()
                ? StringComparer.Ordinal
                : StringComparer.OrdinalIgnoreCase);

            // Primary source: butler's install database. It knows about custom install
            // locations, classifications and every cave of a game.
            foreach (var root in ItchDataRoots())
            {
                var database = Path.Combine(root, "db", "butler.db");
                foreach (var cave in ReadCaves(database, logErrors))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (seenGameIds.Contains(cave.GameId)) continue;
                    if (!processedFolders.Add(NormalizeFolder(cave.InstallFolder))) continue;

                    var imported = await ProcessGameDirectoryAsync(gameScannerService, logErrors, windowsRomsPath,
                        windowsImagesPath, ignoredGameNames, cave.InstallFolder, cave.Title, cancellationToken);
                    if (imported) seenGameIds.Add(cave.GameId);
                }
            }

            // Fallback for installs created by older clients (or when butler.db is locked).
            foreach (var root in ItchDataRoots())
            {
                var appsDirectory = Path.Combine(root, "apps");
                if (!Directory.Exists(appsDirectory)) continue;

                string[] gameDirectories;
                try
                {
                    gameDirectories = Directory.GetDirectories(appsDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logErrors.Information(ex, $"Cannot enumerate itch.io apps: {appsDirectory}");
                    continue;
                }

                foreach (var gameDirectory in gameDirectories)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!processedFolders.Add(NormalizeFolder(gameDirectory))) continue;
                    await ProcessGameDirectoryAsync(gameScannerService, logErrors, windowsRomsPath,
                        windowsImagesPath, ignoredGameNames, gameDirectory, null, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for itch.io games");
        }
    }

    private static async Task<bool> ProcessGameDirectoryAsync(GameScannerService gameScannerService,
        ILogger logErrors, string windowsRomsPath, string windowsImagesPath, ISet<string> ignoredGameNames,
        string gameDirectory, string? databaseTitle, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var folderName = new DirectoryInfo(gameDirectory).Name;
            var manifestPath = FindManifest(gameDirectory);
            List<ItchAction> actions = manifestPath == null
                ? []
                : ParseActions(await File.ReadAllLinesAsync(manifestPath, cancellationToken));

            var playAction = SelectPlayAction(actions);
            if (playAction is null) return false;

            string? prettyName = databaseTitle;
            string? launchPath = null;
            var isUrl = IsHttpUrl(playAction.Value.Path);

            if (!isUrl)
            {
                launchPath = Path.IsPathRooted(playAction.Value.Path)
                    ? playAction.Value.Path
                    : Path.Combine(gameDirectory, playAction.Value.Path.Replace('/',
                        Path.DirectorySeparatorChar));

                if (!File.Exists(launchPath)) return false;

                if (string.IsNullOrWhiteSpace(prettyName))
                {
                    var versionInfo = FileVersionInfo.GetVersionInfo(launchPath);
                    if (!string.IsNullOrWhiteSpace(versionInfo.ProductName)) prettyName = versionInfo.ProductName;
                }
            }

            prettyName = StoreGameName.RemoveTrademarks(
                string.IsNullOrWhiteSpace(prettyName)
                    ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(folderName.Replace('-', ' '))
                    : prettyName);

            if (string.IsNullOrEmpty(prettyName) || ignoredGameNames.Contains(prettyName)) return false;

            var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(prettyName);

            if (isUrl)
            {
                await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, prettyName, playAction.Value.Path);
            }
            else if (OperatingSystem.IsWindows())
            {
                var arguments = string.IsNullOrWhiteSpace(playAction.Value.Arguments)
                    ? ""
                    : $" {playAction.Value.Arguments}";
                var batContent = "@echo off\r\n" +
                                 $"cd /d \"{Path.GetDirectoryName(launchPath!)}\"\r\n" +
                                 $"start \"\" \"{Path.GetFileName(launchPath!)}\"{arguments}";
                await AtomicFileWriter.WriteAllTextAsync(Path.Combine(windowsRomsPath, $"{sanitizedGameName}.bat"), batContent);
            }
            else
            {
                var command = new List<string> { launchPath! };
                command.AddRange(CommandLineSplitter.Split(playAction.Value.Arguments ?? ""));
                await StoreShortcutWriter.WriteShellAsync(windowsRomsPath, prettyName,
                    Path.GetDirectoryName(launchPath), command);
            }

            await gameScannerService.FindAndSaveGameImageAsync(logErrors, prettyName, gameDirectory,
                sanitizedGameName, windowsImagesPath, launchPath, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logErrors.Information(ex, $"Error processing itch.io game directory: {gameDirectory}");
            return false;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, $"Error processing itch.io game directory: {gameDirectory}");
            return false;
        }
    }

    /// <summary>Selects the action literally named "play", falling back to the first action.</summary>
    internal static ItchAction? SelectPlayAction(List<ItchAction> actions)
    {
        // Playnite prefers the action literally named "play"; taking the first action could
        // launch an editor, manual or uninstaller instead.
        var namedPlay = actions.FirstOrDefault(static action =>
            string.Equals(action.Name, "play", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(namedPlay.Path)) return namedPlay;

        var fallback = actions.FirstOrDefault(static action => !string.IsNullOrWhiteSpace(action.Path));
        return string.IsNullOrWhiteSpace(fallback.Path) ? null : fallback;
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
    ///     Reads installed caves from itch's butler database. The query is assembled from the
    ///     columns the local schema actually has, because butler has migrated its schema over
    ///     time and an old/new client must not abort the whole scan.
    /// </summary>
    internal static List<ItchCave> ReadCaves(string databasePath, ILogger logErrors)
    {
        var caves = new List<ItchCave>();
        if (!File.Exists(databasePath)) return caves;

        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var caveColumns = GetColumns(connection, "caves");
            var gameColumns = GetColumns(connection, "games");
            if (!caveColumns.Contains("id") || !caveColumns.Contains("game_id") ||
                !gameColumns.Contains("id") || !gameColumns.Contains("title"))
            {
                return caves;
            }

            var customFolder = caveColumns.Contains("custom_install_folder")
                ? "c.custom_install_folder"
                : "NULL";
            var folderName = caveColumns.Contains("install_folder_name")
                ? "c.install_folder_name"
                : "NULL";
            var canJoinLocations = caveColumns.Contains("install_location_id") && HasInstallLocations(connection);
            var locationJoin = canJoinLocations
                ? "LEFT JOIN install_locations l ON l.id = c.install_location_id"
                : "";
            var locationPath = canJoinLocations ? "l.path" : "NULL";
            var classification = gameColumns.Contains("classification") ? "g.classification" : "NULL";
            var morphingFilter = caveColumns.Contains("morphing") ? " AND COALESCE(c.morphing, 0) = 0" : "";

            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT g.id, g.title, {classification}, {customFolder}, {folderName}, {locationPath} " +
                "FROM caves c JOIN games g ON g.id = c.game_id " +
                locationJoin + " WHERE 1 = 1" + morphingFilter;

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;

                var gameId = Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "";
                if (string.IsNullOrEmpty(gameId)) continue;

                // Playnite's defaults import "game" and "tool"; assets, soundtracks and
                // other classifications are not launchable games.
                var gameClassification = reader.IsDBNull(2)
                    ? null
                    : Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture);
                if (gameClassification is not null &&
                    !gameClassification.Equals("game", StringComparison.OrdinalIgnoreCase) &&
                    !gameClassification.Equals("tool", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var installFolder = ResolveInstallFolder(reader, 3, 4, 5);
                if (string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(installFolder)) continue;

                caves.Add(new ItchCave(gameId,
                    Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? "",
                    installFolder));
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            logErrors.Information(ex, $"Cannot read itch.io database: {databasePath}");
        }

        return caves;
    }

    private static string? ResolveInstallFolder(SqliteDataReader reader, int customIndex, int folderNameIndex,
        int locationIndex)
    {
        var custom = reader.IsDBNull(customIndex)
            ? null
            : Convert.ToString(reader.GetValue(customIndex), CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(custom)) return custom;

        var folderName = reader.IsDBNull(folderNameIndex)
            ? null
            : Convert.ToString(reader.GetValue(folderNameIndex), CultureInfo.InvariantCulture);
        var location = reader.IsDBNull(locationIndex)
            ? null
            : Convert.ToString(reader.GetValue(locationIndex), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(folderName) || string.IsNullOrWhiteSpace(location)) return null;

        return Path.Combine(location, folderName);
    }

    private static HashSet<string> GetColumns(SqliteConnection connection, string table)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0)) columns.Add(reader.GetString(0));
            }
        }
        catch (SqliteException)
        {
            // Missing table: the caller treats the empty column set as "not usable".
        }

        return columns;
    }

    private static bool HasInstallLocations(SqliteConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'install_locations'";
            using var reader = command.ExecuteReader();
            return reader.Read();
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    private static IEnumerable<string> ItchDataRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(appData)) yield return Path.Combine(appData, "itch");
            yield break;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(UnixGamePaths.Home, "Library", "Application Support", "itch");
            yield break;
        }

        var xdgConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        yield return string.IsNullOrWhiteSpace(xdgConfigHome)
            ? Path.Combine(UnixGamePaths.Home, ".config", "itch")
            : Path.Combine(xdgConfigHome, "itch");
    }

    private static string NormalizeFolder(string path)
    {
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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

    /// <summary>An installed cave discovered in itch's butler database.</summary>
    internal readonly record struct ItchCave(string GameId, string Title, string InstallFolder);
}
