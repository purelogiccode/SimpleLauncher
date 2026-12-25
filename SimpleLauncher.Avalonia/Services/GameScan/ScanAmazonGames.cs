using Microsoft.Data.Sqlite;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed Amazon Games and creates shortcuts for them.
/// </summary>
internal class ScanAmazonGames : IGamePlatformScanner
{
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanAmazonGames" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    public ScanAmazonGames(ILogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var dbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Amazon Games", "Data", "Games", "Sql", "GameInstallInfo.sqlite");

            if (!File.Exists(dbPath)) return;

            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();

            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, ProductTitle, InstallDirectory FROM DbSet WHERE Installed = 1";

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!reader.IsDBNull(0) && !reader.IsDBNull(1) && !reader.IsDBNull(2))
                    {
                        var gameId = reader.GetString(0);
                        var title = StoreGameName.RemoveTrademarks(reader.GetString(1));
                        var installDir = reader.GetString(2);

                        if (string.IsNullOrEmpty(title) || ignoredGameNames.Contains(title)) continue;
                        if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) continue;

                        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(title);
                        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

                        // Amazon Games Protocol
                        var shortcutContent = $"[InternetShortcut]\nURL=amazon-games://play/{gameId}";
                        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

                        await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, installDir,
                            sanitizedGameName, windowsImagesPath, cancellationToken: cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A locked shortcut/cover write is an expected environment condition (and
                    // must not abort the remaining Amazon Games entries).
                    logErrors.Information(ex, "Could not create Amazon Games shortcut or cover");
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, "Error processing an Amazon game entry");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            // Log but don't crash if SQLite is missing or DB is locked
            _logger.Debug($"[ScanAmazonGames] Error scanning Amazon games: {ex.Message}");
            logErrors.Information(ex, "Amazon Games database is currently unavailable or locked");
        }
        catch (Exception ex)
        {
            _logger.Debug($"[ScanAmazonGames] Error scanning Amazon games: {ex.Message}");
            logErrors.Error(ex, "Error scanning Amazon games");
        }
    }
}