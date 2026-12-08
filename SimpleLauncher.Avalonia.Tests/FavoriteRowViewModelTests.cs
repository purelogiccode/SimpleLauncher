using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the favorites table row model: stored name, resolved path, display name and
///     the fallback values shown when no emulator or machine data is available.
/// </summary>
public class FavoriteRowViewModelTests
{
    [Fact]
    public void DisplayName_ReturnsTheFileNameFromTheResolvedPath()
    {
        var row = new FavoriteRowViewModel
        {
            StoredFileName = "mario.nes",
            FilePath = Path.Combine("roms", "nes", "mario.nes"),
            SystemName = "Nintendo NES"
        };

        Assert.Equal("mario.nes", row.DisplayName);
    }

    [Fact]
    public void DisplayName_IsEmptyWhenNoPathWasResolved()
    {
        var row = new FavoriteRowViewModel
        {
            StoredFileName = "missing.nes",
            FilePath = "",
            SystemName = "Nintendo NES"
        };

        Assert.Equal("", row.DisplayName);
    }

    [Fact]
    public void OptionalValues_HaveUsefulDefaults()
    {
        var row = new FavoriteRowViewModel
        {
            StoredFileName = "game.zip",
            FilePath = "game.zip",
            SystemName = "Arcade"
        };

        Assert.Equal("", row.MachineDescription);
        Assert.Equal("No Default Emulator", row.DefaultEmulator);
        Assert.Equal("", row.CoverImage);
    }

    [Fact]
    public void StoredNameAndSystem_AreKeptForManagerMatching()
    {
        var row = new FavoriteRowViewModel
        {
            StoredFileName = @"legacy\full\path\game.zip",
            FilePath = "game.zip",
            SystemName = "Arcade",
            MachineDescription = "Pac-Man",
            DefaultEmulator = "MAME",
            CoverImage = "cover.png"
        };

        Assert.Equal(@"legacy\full\path\game.zip", row.StoredFileName);
        Assert.Equal("Arcade", row.SystemName);
        Assert.Equal("Pac-Man", row.MachineDescription);
        Assert.Equal("MAME", row.DefaultEmulator);
        Assert.Equal("cover.png", row.CoverImage);
    }
}
