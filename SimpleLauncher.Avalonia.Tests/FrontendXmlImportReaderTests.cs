using SimpleLauncher.Core.Services.FrontendImport;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the ES-DE and LaunchBox XML importers against the standard folder layouts.
/// </summary>
public class FrontendXmlImportReaderTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-frontend-import-" + Guid.NewGuid().ToString("N"));

    public FrontendXmlImportReaderTests()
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
    public async Task EsDeReader_ResolvesRelativeRomMediaAndUserData()
    {
        var config = Path.Combine(_tempRoot, "config");
        var roms = Path.Combine(_tempRoot, "ROMs", "nes");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        Directory.CreateDirectory(Path.Combine(roms, "images"));
        File.WriteAllText(Path.Combine(roms, "images", "Mario.png"), "cover");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <name>Super Mario Bros.</name>
                <image>./images/Mario.png</image>
                <favorite>true</favorite>
                <playcount>4</playcount>
                <lastplayed>20261201T203000</lastplayed>
                <genre>Platform</genre>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal("nes", system.SystemName);
        var game = Assert.Single(system.Games);
        Assert.Equal("Super Mario Bros.", game.Title);
        Assert.Equal(Path.Combine(roms, "Mario.nes"), game.FilePath);
        Assert.Equal(Path.Combine(roms, "images", "Mario.png"), game.CoverPath);
        Assert.True(game.IsFavorite);
        Assert.Equal(4, game.PlayCount);
        Assert.Equal(new DateTime(2026, 12, 1, 20, 30, 0, DateTimeKind.Local), game.LastPlayed);
        Assert.Equal("Platform", game.Genre);
    }

    [Fact]
    public async Task EsDeReader_UsesSettingsRomDirectoryAndDownloadedMedia()
    {
        var root = Path.Combine(_tempRoot, "ES-DE-root");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs", "nes");
        var media = Path.Combine(config, "downloaded_media", "nes", "covers");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(Path.Combine(config, "settings"));
        Directory.CreateDirectory(roms);
        Directory.CreateDirectory(media);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(media, "Mario.png"), "cover");
        File.WriteAllText(Path.Combine(config, "settings", "es_settings.xml"), $"""
            <?xml version="1.0"?>
            <settings>
              <string name="ROMDirectory" value="{Path.Combine(root, "ROMs")}" />
              <string name="MediaDirectory" value="{Path.Combine(config, "downloaded_media")}" />
            </settings>
            """);
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <name>Super Mario Bros.</name>
                <favorite>true</favorite>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var game = Assert.Single(Assert.Single(preview.Systems).Games);
        Assert.Equal(Path.Combine(roms, "Mario.nes"), game.FilePath);
        Assert.Equal(Path.Combine(media, "Mario.png"), game.CoverPath);
    }

    [Fact]
    public async Task LaunchBoxReader_AcceptsThePlatformsFolderAsDataPath()
    {
        var root = Path.Combine(_tempRoot, "LaunchBox-Platforms");
        var platforms = Path.Combine(root, "Data", "Platforms");
        Directory.CreateDirectory(platforms);
        var rom = Path.Combine(root, "Games", "NES", "Zelda.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        File.WriteAllText(Path.Combine(platforms, "Nintendo Entertainment System.xml"), """
            <?xml version="1.0"?>
            <LaunchBox>
              <Game>
                <Title>Zelda</Title>
                <ApplicationPath>Games\NES\Zelda.zip</ApplicationPath>
                <Platform>Nintendo Entertainment System</Platform>
              </Game>
            </LaunchBox>
            """);

        var preview = await new LaunchBoxImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.LaunchBox,
            DataPath = platforms
        });

        var game = Assert.Single(Assert.Single(preview.Systems).Games);
        Assert.Equal(rom, game.FilePath);
    }

    [Fact]
    public async Task LaunchBoxReader_MatchesSuffixedArtWithoutReenumeratingForEveryGame()
    {
        var root = Path.Combine(_tempRoot, "LaunchBox-Covers");
        Directory.CreateDirectory(Path.Combine(root, "Data", "Platforms"));
        var coverFolder = Path.Combine(root, "Images", "Arcade", "Box - Front");
        Directory.CreateDirectory(coverFolder);
        File.WriteAllText(Path.Combine(coverFolder, "Pac-Man-01.png"), "cover-1");
        File.WriteAllText(Path.Combine(coverFolder, "Galaga-01.png"), "cover-2");

        var games = string.Join("\n", new[]
        {
            """
              <Game>
                <Title>Pac-Man</Title>
                <ApplicationPath>Games\Arcade\Pac-Man.zip</ApplicationPath>
                <Platform>Arcade</Platform>
              </Game>
            """,
            """
              <Game>
                <Title>Galaga</Title>
                <ApplicationPath>Games\Arcade\Galaga.zip</ApplicationPath>
                <Platform>Arcade</Platform>
              </Game>
            """
        });
        File.WriteAllText(Path.Combine(root, "Data", "Platforms", "Arcade.xml"),
            $"<?xml version=\"1.0\"?>\n<LaunchBox>\n{games}\n</LaunchBox>\n");
        var roms = Path.Combine(root, "Games", "Arcade");
        Directory.CreateDirectory(roms);
        foreach (var name in new[] { "Pac-Man", "Galaga" }) File.WriteAllText(Path.Combine(roms, $"{name}.zip"), "rom");

        var preview = await new LaunchBoxImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.LaunchBox,
            DataPath = root
        });

        var imported = Assert.Single(preview.Systems).Games;
        Assert.Equal(Path.Combine(coverFolder, "Pac-Man-01.png"),
            imported.Single(game => string.Equals(game.Title, "Pac-Man", StringComparison.Ordinal)).CoverPath);
        Assert.Equal(Path.Combine(coverFolder, "Galaga-01.png"),
            imported.Single(game => string.Equals(game.Title, "Galaga", StringComparison.Ordinal)).CoverPath);
    }

    [Fact]
    public async Task LaunchBoxReader_ResolvesGamesAndBoxFrontArt()
    {
        var root = Path.Combine(_tempRoot, "LaunchBox");
        Directory.CreateDirectory(Path.Combine(root, "Data", "Platforms"));
        var rom = Path.Combine(root, "Games", "NES", "Mario.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var coverFolder = Path.Combine(root, "Images", "Nintendo Entertainment System", "Box - Front", "World");
        Directory.CreateDirectory(coverFolder);
        var cover = Path.Combine(coverFolder, "Super Mario Bros.-01.png");
        File.WriteAllText(cover, "cover");
        File.WriteAllText(Path.Combine(root, "Data", "Platforms", "Nintendo Entertainment System.xml"), """
            <?xml version="1.0"?>
            <LaunchBox>
              <Game>
                <Title>Super Mario Bros.</Title>
                <ApplicationPath>Games\NES\Mario.zip</ApplicationPath>
                <Platform>Nintendo Entertainment System</Platform>
                <Favorite>true</Favorite>
                <PlayCount>3</PlayCount>
                <PlayTime>3600</PlayTime>
                <LastPlayedDate>2026-12-01T20:30:00</LastPlayedDate>
              </Game>
            </LaunchBox>
            """);

        var preview = await new LaunchBoxImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.LaunchBox,
            DataPath = root
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal("Nintendo Entertainment System", system.SystemName);
        var game = Assert.Single(system.Games);
        Assert.Equal(rom, game.FilePath);
        Assert.Equal(cover, game.CoverPath);
        Assert.True(game.IsFavorite);
        Assert.Equal(3, game.PlayCount);
        Assert.Equal(3600, game.PlayTimeSeconds);
    }
}
