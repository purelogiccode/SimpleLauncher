using LiteDB;
using SimpleLauncher.Core.Services.FrontendImport;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the read-only Playnite 10.x LiteDB importer (games.db/platforms.db).
/// </summary>
public class PlayniteImportReaderTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-playnite-import-" + Guid.NewGuid().ToString("N"));

    public PlayniteImportReaderTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public async Task ReadAsync_MapsPlatformsRomsMetadataAndCover()
    {
        var library = Path.Combine(_tempRoot, "library");
        Directory.CreateDirectory(library);
        var platformId = Guid.NewGuid();
        var gameId = Guid.NewGuid();
        var romPath = Path.Combine(_tempRoot, "roms", "Mario (USA).nes");
        Directory.CreateDirectory(Path.GetDirectoryName(romPath)!);
        File.WriteAllText(romPath, "rom");
        var coverPath = Path.Combine(library, "files", gameId.ToString(), "cover.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(coverPath)!);
        File.WriteAllText(coverPath, "cover");
        var lastPlayed = new DateTime(2026, 12, 1, 20, 30, 0, DateTimeKind.Local);

        using (var platformsDb = new LiteDatabase(new ConnectionString
                   { Filename = Path.Combine(library, "platforms.db") }))
        {
            platformsDb.GetCollection("Platform").Insert(new BsonDocument
            {
                ["_id"] = new BsonValue(platformId),
                ["Name"] = "Nintendo Entertainment System"
            });
        }

        using (var gamesDb = new LiteDatabase(new ConnectionString
                   { Filename = Path.Combine(library, "games.db") }))
        {
            var roms = new BsonArray
            {
                new BsonDocument
                {
                    ["Name"] = "Mario (USA).nes",
                    ["Path"] = romPath
                }
            };
            gamesDb.GetCollection("Game").Insert(new BsonDocument
            {
                ["_id"] = new BsonValue(gameId),
                ["Name"] = "Mario",
                ["PlatformIds"] = new BsonArray { new BsonValue(platformId) },
                ["Roms"] = roms,
                ["Favorite"] = true,
                ["Playtime"] = 3600L,
                ["PlayCount"] = 2L,
                ["LastActivity"] = new BsonValue(lastPlayed),
                ["CoverImage"] = gameId + "/cover.jpg"
            });
        }

        var preview = await new PlayniteImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.Playnite,
            DataPath = library
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal("Nintendo Entertainment System", system.SystemName);
        var game = Assert.Single(system.Games);
        Assert.Equal("Mario", game.Title);
        Assert.Equal(romPath, game.FilePath);
        Assert.Equal(coverPath, game.CoverPath);
        Assert.True(game.IsFavorite);
        Assert.Equal(2, game.PlayCount);
        Assert.Equal(3600, game.PlayTimeSeconds);
        Assert.Equal(lastPlayed, game.LastPlayed);
    }

    [Fact]
    public async Task ReadAsync_UpgradesPlayniteV4DatabasesFromATempCopy()
    {
        var library = Path.Combine(_tempRoot, "v4-library");
        Directory.CreateDirectory(library);
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Playnite");
        var gamesPath = Path.Combine(library, "games.db");
        var platformsPath = Path.Combine(library, "platforms.db");
        File.Copy(Path.Combine(fixtures, "games.v4.db"), gamesPath);
        File.Copy(Path.Combine(fixtures, "platforms.v4.db"), platformsPath);

        var romPath = Path.Combine(library, "roms", "Mario (USA).nes");
        Directory.CreateDirectory(Path.GetDirectoryName(romPath)!);
        File.WriteAllText(romPath, "rom");
        var gameId = Guid.Parse("7a5c9b0e-4b1c-4c6d-9f2e-9b1f0f3a2c11");
        var coverPath = Path.Combine(library, "files", gameId.ToString(), "cover.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(coverPath)!);
        File.WriteAllText(coverPath, "cover");
        var gamesBytes = File.ReadAllBytes(gamesPath);
        var platformsBytes = File.ReadAllBytes(platformsPath);

        var preview = await new PlayniteImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.Playnite,
            DataPath = library
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal("Nintendo Entertainment System", system.SystemName);
        var game = Assert.Single(system.Games);
        Assert.Equal("Fixture Mario", game.Title);
        Assert.Equal(romPath, game.FilePath);
        Assert.Equal(coverPath, game.CoverPath);
        Assert.True(game.IsFavorite);
        Assert.Equal(5, game.PlayCount);
        Assert.Equal(1234, game.PlayTimeSeconds);
        Assert.Equal(new DateTime(2026, 11, 20, 18, 30, 0, DateTimeKind.Utc), game.LastPlayed!.Value.ToUniversalTime());
        Assert.Contains(preview.Warnings, warning => warning.Contains("without a ROM path"));

        // The importer must never modify Playnite's own v4 datafiles.
        Assert.Equal(gamesBytes, File.ReadAllBytes(gamesPath));
        Assert.Equal(platformsBytes, File.ReadAllBytes(platformsPath));
    }

    [Fact]
    public async Task ReadAsync_MissingGamesDbThrowsHelpfulError()
    {
        var exception = await Assert.ThrowsAsync<FileNotFoundException>(() =>
            new PlayniteImportReader().ReadAsync(new FrontendImportOptions
            {
                Source = FrontendImportSource.Playnite,
                DataPath = _tempRoot
            }));

        Assert.Contains("games.db", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
