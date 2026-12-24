using Microsoft.Data.Sqlite;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans the Lutris library database on Linux (native and Flatpak). Lutris stores its
///     installed games in <c>pga.db</c>; hidden games live in a <c>.hidden</c> category.
/// </summary>
internal sealed class ScanLutrisGames : IGamePlatformScanner
{
    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return;

        foreach (var database in UnixGamePaths.LutrisDatabasePaths())
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Native Lutris and Flatpak Lutris each keep an independent pga.db, and their
            // game IDs start at 1. De-duplicating across databases dropped every game whose
            // ID collided with one already seen in the other database.
            var seen = new HashSet<long>();

            foreach (var game in ReadGames(database.Path, logErrors))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(game.Id)) continue;
                if (string.IsNullOrWhiteSpace(game.Name) || ignoredGameNames.Contains(game.Name)) continue;

                var title = StoreGameName.RemoveTrademarks(game.Name);
                var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);

                if (database.IsFlatpak)
                {
                    await StoreShortcutWriter.WriteShellAsync(windowsRomsPath, title, null,
                    [
                        "flatpak", "run", "net.lutris.Lutris", $"lutris:rungameid/{game.Id}"
                    ]);
                }
                else
                {
                    await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title,
                        $"lutris:rungameid/{game.Id}");
                }

                var installPath = string.IsNullOrWhiteSpace(game.InstallDirectory)
                    ? UnixGamePaths.Home
                    : game.InstallDirectory;
                await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installPath, sanitized,
                    windowsImagesPath, cancellationToken: cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Reads installed, non-hidden games from a Lutris <c>pga.db</c>. The schema is
    ///     intentionally queried defensively: Lutris has changed optional columns over time.
    /// </summary>
    internal static List<LutrisGame> ReadGames(string databasePath, ILogger logErrors)
    {
        var games = new List<LutrisGame>();
        if (!File.Exists(databasePath)) return games;

        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var columns = GetColumns(connection);
            var directoryColumn = columns.Contains("directory") ? "directory" : "NULL";
            var hiddenFilter = HasHiddenCategory(connection)
                ? " AND NOT EXISTS (SELECT 1 FROM games_categories g JOIN categories c ON c.id = g.category_id " +
                  "WHERE g.game_id = games.id AND c.name = '.hidden')"
                : string.Empty;

            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT id, name, {directoryColumn} FROM games WHERE installed = 1{hiddenFilter}";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;

                var directory = reader.FieldCount > 2 && !reader.IsDBNull(2) ? reader.GetString(2) : string.Empty;
                games.Add(new LutrisGame(reader.GetInt64(0), reader.GetString(1), directory));
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            logErrors.Information(ex, $"Cannot read Lutris database: {databasePath}");
        }

        return games;
    }

    private static HashSet<string> GetColumns(SqliteConnection connection)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('games')";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(0)) columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static bool HasHiddenCategory(SqliteConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name IN ('games_categories', 'categories')";
            using var reader = command.ExecuteReader();
            var count = 0;
            while (reader.Read()) count++;
            return count == 2;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>One installed Lutris game.</summary>
    internal readonly record struct LutrisGame(long Id, string Name, string InstallDirectory);
}
