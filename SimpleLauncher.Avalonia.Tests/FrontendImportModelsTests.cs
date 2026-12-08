using SimpleLauncher.Core.Services.FrontendImport;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the neutral frontend-import transport models: option defaults, aggregate
///     counts and the optional stable source system id.
/// </summary>
public class FrontendImportModelsTests
{
    [Fact]
    public void Options_EnableAllImportsByDefault()
    {
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = "/tmp/ES-DE"
        };

        Assert.True(options.CopyCovers);
        Assert.True(options.ImportFavorites);
        Assert.True(options.ImportPlayHistory);
        Assert.Null(options.RomRoot);
    }

    [Fact]
    public void System_CountsGamesAndFavorites()
    {
        var system = new FrontendImportSystem
        {
            SystemName = "nes",
            Games =
            [
                new FrontendImportGame { Title = "Mario", FilePath = "mario.nes", IsFavorite = true },
                new FrontendImportGame { Title = "Zelda", FilePath = "zelda.nes" },
                new FrontendImportGame { Title = "Metroid", FilePath = "metroid.nes", IsFavorite = true }
            ]
        };

        Assert.Equal(3, system.GameCount);
        Assert.Equal(2, system.FavoriteCount);
    }

    [Fact]
    public void System_DefaultsToNoGamesAndNoSourceId()
    {
        var system = new FrontendImportSystem { SystemName = "nes" };

        Assert.Equal(0, system.GameCount);
        Assert.Equal(0, system.FavoriteCount);
        Assert.Null(system.SourceSystemId);
        Assert.Empty(system.RomFolders);
        Assert.Empty(system.FileExtensions);
    }

    [Fact]
    public void System_KeepsTheStableSourceSystemId()
    {
        var system = new FrontendImportSystem
        {
            SystemName = "My Renamed SNES",
            SourceSystemId = "nintendo_super_nes"
        };

        Assert.Equal("nintendo_super_nes", system.SourceSystemId);
    }

    [Fact]
    public void Preview_SumsGamesAndFavoritesAcrossSystems()
    {
        var preview = new FrontendImportPreview
        {
            Source = FrontendImportSource.Playnite,
            DataPath = "/tmp/Playnite/library",
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    Games =
                    [
                        new FrontendImportGame { Title = "Mario", FilePath = "mario.nes", IsFavorite = true },
                        new FrontendImportGame { Title = "Zelda", FilePath = "zelda.nes" }
                    ]
                },
                new FrontendImportSystem
                {
                    SystemName = "snes",
                    Games =
                    [
                        new FrontendImportGame { Title = "F-Zero", FilePath = "fzero.sfc", IsFavorite = true },
                        new FrontendImportGame { Title = "Star Fox", FilePath = "starfox.sfc", IsFavorite = true }
                    ]
                }
            ]
        };

        Assert.Equal(4, preview.TotalGames);
        Assert.Equal(3, preview.TotalFavorites);
        Assert.Empty(preview.Warnings);
    }

    [Fact]
    public void Preview_WithoutSystems_CountsZero()
    {
        var preview = new FrontendImportPreview
        {
            Source = FrontendImportSource.LaunchBox,
            DataPath = "/tmp/LaunchBox"
        };

        Assert.Equal(0, preview.TotalGames);
        Assert.Equal(0, preview.TotalFavorites);
    }

    [Fact]
    public void Game_DefaultsToNotFavoriteAndNoPlayData()
    {
        var game = new FrontendImportGame { Title = "Mario", FilePath = "mario.nes" };

        Assert.False(game.IsFavorite);
        Assert.False(game.IsDirectory);
        Assert.Null(game.CoverPath);
        Assert.Equal(0, game.PlayCount);
        Assert.Equal(0, game.PlayTimeSeconds);
        Assert.Null(game.LastPlayed);
        Assert.Null(game.Description);
        Assert.Null(game.Genre);
        Assert.Null(game.Developer);
        Assert.Null(game.Publisher);
        Assert.Null(game.ReleaseDate);
    }

    [Fact]
    public void Game_KeepsAllImportedMetadata()
    {
        var lastPlayed = new DateTime(2026, 12, 1, 20, 30, 0, DateTimeKind.Local);
        var game = new FrontendImportGame
        {
            Title = "Super Mario Bros.",
            FilePath = "/roms/nes/mario.nes",
            IsDirectory = false,
            CoverPath = "/images/mario.png",
            IsFavorite = true,
            PlayCount = 4,
            PlayTimeSeconds = 3600,
            LastPlayed = lastPlayed,
            Description = "Platformer",
            Genre = "Platform",
            Developer = "Nintendo",
            Publisher = "Nintendo",
            ReleaseDate = "1985-09-13"
        };

        Assert.Equal("Super Mario Bros.", game.Title);
        Assert.Equal("/roms/nes/mario.nes", game.FilePath);
        Assert.Equal("/images/mario.png", game.CoverPath);
        Assert.True(game.IsFavorite);
        Assert.Equal(4, game.PlayCount);
        Assert.Equal(3600, game.PlayTimeSeconds);
        Assert.Equal(lastPlayed, game.LastPlayed);
        Assert.Equal("Platformer", game.Description);
        Assert.Equal("Platform", game.Genre);
        Assert.Equal("Nintendo", game.Developer);
        Assert.Equal("Nintendo", game.Publisher);
        Assert.Equal("1985-09-13", game.ReleaseDate);
    }
}
