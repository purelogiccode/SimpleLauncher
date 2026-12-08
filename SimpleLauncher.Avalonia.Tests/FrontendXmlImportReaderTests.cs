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
    public async Task EsDeReader_ReadsFlatSettingsFileForRomAndMediaDirectories()
    {
        // ES-DE writes a flat settings file (multiple top-level elements, no <settings> root);
        // XDocument rejected it and the reader silently fell back to the default ROM folder.
        var root = Path.Combine(_tempRoot, "FlatSettings");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "MyRoms", "nes");
        var media = Path.Combine(root, "MyMedia", "nes", "covers");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(Path.Combine(config, "settings"));
        Directory.CreateDirectory(roms);
        Directory.CreateDirectory(media);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(media, "Mario.png"), "cover");
        File.WriteAllText(Path.Combine(config, "settings", "es_settings.xml"),
            $"""
            <?xml version="1.0"?>
            <string name="ROMDirectory" value="{Path.Combine(root, "MyRoms")}" />
            <string name="MediaDirectory" value="{Path.Combine(root, "MyMedia")}" />
            <bool name="ShowHiddenGames" value="true" />
            """);
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <name>Super Mario Bros.</name>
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
    public async Task EsDeReader_SkipsHiddenGamesOnlyWhenShowHiddenGamesIsDisabled()
    {
        var root = Path.Combine(_tempRoot, "HiddenSettings");
        var configSkip = Path.Combine(root, "skip", "ES-DE");
        var configKeep = Path.Combine(root, "keep", "ES-DE");
        foreach (var config in new[] { configSkip, configKeep })
        {
            Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
            Directory.CreateDirectory(Path.Combine(config, "settings"));
            var roms = Path.Combine(Path.GetDirectoryName(config)!, "ROMs", "nes");
            Directory.CreateDirectory(roms);
            File.WriteAllText(Path.Combine(roms, "Visible.nes"), "rom");
            File.WriteAllText(Path.Combine(roms, "Hidden.nes"), "rom");
            File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
                <?xml version="1.0"?>
                <gameList>
                  <game>
                    <path>./Visible.nes</path>
                  </game>
                  <game>
                    <path>./Hidden.nes</path>
                    <hidden>true</hidden>
                  </game>
                </gameList>
                """);
        }

        File.WriteAllText(Path.Combine(configSkip, "settings", "es_settings.xml"), """
            <?xml version="1.0"?>
            <bool name="ShowHiddenGames" value="false" />
            """);

        var skipping = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = configSkip
        });
        var kept = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = configKeep
        });

        Assert.Equal("Visible", Assert.Single(Assert.Single(skipping.Systems).Games).Title);
        Assert.Contains(skipping.Warnings, warning => warning.Contains("hidden ES-DE game", StringComparison.Ordinal));
        Assert.Equal(2, Assert.Single(kept.Systems).Games.Count);
    }

    [Fact]
    public async Task EsDeReader_DerivesMissingNamesAndTreatsEpochPlayDatesAsNever()
    {
        var root = Path.Combine(_tempRoot, "NameFallback");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs", "nes");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(roms);
        Directory.CreateDirectory(Path.Combine(roms, "Grouped Game"));
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(roms, "Zelda.nes"), "rom");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <lastplayed>19700101T000000</lastplayed>
              </game>
              <game>
                <path>./Zelda.nes</path>
                <lastplayed>0</lastplayed>
              </game>
              <folder>
                <path>./Grouped Game</path>
              </folder>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var games = Assert.Single(preview.Systems).Games;
        var mario = games.Single(game =>
            string.Equals(game.FilePath, Path.Combine(roms, "Mario.nes"), StringComparison.Ordinal));
        var zelda = games.Single(game =>
            string.Equals(game.FilePath, Path.Combine(roms, "Zelda.nes"), StringComparison.Ordinal));
        var folder = games.Single(game =>
            string.Equals(game.FilePath, Path.Combine(roms, "Grouped Game"), StringComparison.Ordinal));
        Assert.Equal("Mario", mario.Title);
        Assert.Equal("Zelda", zelda.Title);
        Assert.Equal("Grouped Game", folder.Title);
        Assert.True(folder.IsDirectory);
        Assert.Null(mario.LastPlayed);
        Assert.Null(zelda.LastPlayed);
    }

    [Fact]
    public async Task EsDeReader_ResolvesRomsWhenTheRomRootContainingGamelistsIsSelected()
    {
        var romRoot = Path.Combine(_tempRoot, "rom-root-selected");
        var roms = Path.Combine(romRoot, "nes");
        Directory.CreateDirectory(Path.Combine(romRoot, "gamelists", "nes"));
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(romRoot, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <name>Super Mario Bros.</name>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = romRoot
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal(roms, Assert.Single(system.RomFolders));
        Assert.Equal(Path.Combine(roms, "Mario.nes"), Assert.Single(system.Games).FilePath);
    }

    [Fact]
    public async Task EsDeReader_ReadsLegacyPerSystemGamelistsInsideTheRomRoot()
    {
        var romRoot = Path.Combine(_tempRoot, "legacy-rom-root");
        var roms = Path.Combine(romRoot, "nes");
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(roms, "gamelist.xml"), """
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
            DataPath = romRoot
        });

        var game = Assert.Single(Assert.Single(preview.Systems).Games);
        Assert.Equal(Path.Combine(roms, "Mario.nes"), game.FilePath);
        Assert.True(game.IsFavorite);
    }

    [Fact]
    public async Task EsDeReader_UsesCustomSystemsRomPathAndExtensions()
    {
        var root = Path.Combine(_tempRoot, "CustomSystems");
        var config = Path.Combine(root, "ES-DE");
        var romRoot = Path.Combine(root, "MyRoms");
        var customRoms = Path.Combine(romRoot, "custom games");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "mysystem"));
        Directory.CreateDirectory(Path.Combine(config, "custom_systems"));
        Directory.CreateDirectory(Path.Combine(config, "settings"));
        Directory.CreateDirectory(customRoms);
        File.WriteAllText(Path.Combine(customRoms, "Game.rom"), "rom");
        File.WriteAllText(Path.Combine(config, "settings", "es_settings.xml"), $"""
            <?xml version="1.0"?>
            <string name="ROMDirectory" value="{romRoot}" />
            """);
        File.WriteAllText(Path.Combine(config, "custom_systems", "es_systems.xml"), """
            <?xml version="1.0"?>
            <systemList>
              <system>
                <name>mysystem</name>
                <fullname>My System</fullname>
                <path>%ROMPATH%/custom games</path>
                <extension>.rom .ROM .zip</extension>
                <command label="Play">%EMULATOR% %ROM%</command>
              </system>
            </systemList>
            """);
        File.WriteAllText(Path.Combine(config, "gamelists", "mysystem", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Game.rom</path>
                <name>Game</name>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal(customRoms, Assert.Single(system.RomFolders));
        Assert.Equal(Path.Combine(customRoms, "Game.rom"), Assert.Single(system.Games).FilePath);
        Assert.Contains("rom", system.FileExtensions, StringComparer.Ordinal);
        Assert.Contains("zip", system.FileExtensions, StringComparer.Ordinal);
    }

    [Fact]
    public async Task EsDeReader_MalformedGamelistWarnsAndKeepsOtherSystems()
    {
        var root = Path.Combine(_tempRoot, "MalformedGamelist");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "snes"));
        Directory.CreateDirectory(Path.Combine(roms, "nes"));
        Directory.CreateDirectory(Path.Combine(roms, "snes"));
        File.WriteAllText(Path.Combine(roms, "nes", "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(roms, "snes", "F-Zero.sfc"), "rom");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), "<gameList><game>");
        File.WriteAllText(Path.Combine(config, "gamelists", "snes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./F-Zero.sfc</path>
                <name>F-Zero</name>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal("snes", system.SystemName);
        Assert.Contains(preview.Warnings,
            warning => warning.Contains("Could not read ES-DE gamelist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EsDeReader_DuplicatePathsAreImportedOnce()
    {
        var root = Path.Combine(_tempRoot, "DuplicateEntries");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs", "nes");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game><path>./Mario.nes</path><name>Mario</name></game>
              <game><path>./Mario.nes</path><name>Mario (duplicate)</name><favorite>true</favorite></game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var game = Assert.Single(Assert.Single(preview.Systems).Games);
        Assert.Equal("Mario", game.Title);
        Assert.False(game.IsFavorite);
    }

    [Fact]
    public async Task EsDeReader_UsesThumbnailWhenImageIsMissing()
    {
        var root = Path.Combine(_tempRoot, "ThumbnailFallback");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs", "nes");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        var thumbnail = Path.Combine(roms, "thumb.png");
        File.WriteAllText(thumbnail, "thumb");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game>
                <path>./Mario.nes</path>
                <name>Mario</name>
                <image>./missing.png</image>
                <thumbnail>./thumb.png</thumbnail>
              </game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        Assert.Equal(thumbnail, Assert.Single(Assert.Single(preview.Systems).Games).CoverPath);
    }

    [Fact]
    public async Task EsDeReader_ExplicitRomRootTakesPrecedence()
    {
        var root = Path.Combine(_tempRoot, "ExplicitRomRoot");
        var config = Path.Combine(root, "ES-DE");
        var explicitRoot = Path.Combine(root, "CustomRoms");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(Path.Combine(explicitRoot, "nes"));
        File.WriteAllText(Path.Combine(explicitRoot, "nes", "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game><path>./Mario.nes</path><name>Mario</name></game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config,
            RomRoot = explicitRoot
        });

        var system = Assert.Single(preview.Systems);
        Assert.Equal(Path.Combine(explicitRoot, "nes"), Assert.Single(system.RomFolders));
        Assert.Equal(Path.Combine(explicitRoot, "nes", "Mario.nes"), Assert.Single(system.Games).FilePath);
    }

    [Fact]
    public async Task EsDeReader_SettingsWithEspathPlaceholderFallsBackToStandardLayout()
    {
        var root = Path.Combine(_tempRoot, "EspathSettings");
        var config = Path.Combine(root, "ES-DE");
        var roms = Path.Combine(root, "ROMs", "nes");
        Directory.CreateDirectory(Path.Combine(config, "gamelists", "nes"));
        Directory.CreateDirectory(Path.Combine(config, "settings"));
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "Mario.nes"), "rom");
        File.WriteAllText(Path.Combine(config, "settings", "es_settings.xml"), """
            <?xml version="1.0"?>
            <string name="ROMDirectory" value="%ESPATH%/portable-roms" />
            """);
        File.WriteAllText(Path.Combine(config, "gamelists", "nes", "gamelist.xml"), """
            <?xml version="1.0"?>
            <gameList>
              <game><path>./Mario.nes</path><name>Mario</name></game>
            </gameList>
            """);

        var preview = await new EsDeImportReader().ReadAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = config
        });

        var game = Assert.Single(Assert.Single(preview.Systems).Games);
        Assert.Equal(Path.Combine(roms, "Mario.nes"), game.FilePath);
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
