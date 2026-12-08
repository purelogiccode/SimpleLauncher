using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the global-search result model defaults and the emulator display fallback.
/// </summary>
public class SearchResultModelTests
{
    [Fact]
    public void DefaultEmulator_FallsBackWhenNoEmulatorIsConfigured()
    {
        var result = new SearchResult
        {
            FileName = "mario",
            FileNameWithExtension = "mario.nes",
            FilePath = "/roms/nes/mario.nes",
            SystemName = "Nintendo NES"
        };

        Assert.Equal("No Default Emulator", result.DefaultEmulator);
    }

    [Fact]
    public void DefaultEmulator_UsesTheConfiguredEmulatorName()
    {
        var result = new SearchResult
        {
            FileName = "mario",
            FileNameWithExtension = "mario.nes",
            FilePath = "/roms/nes/mario.nes",
            SystemName = "Nintendo NES",
            EmulatorManager = new Emulator
            {
                EmulatorName = "Mesen",
                EmulatorLocation = "/emulators/mesen"
            }
        };

        Assert.Equal("Mesen", result.DefaultEmulator);
    }

    [Fact]
    public void OptionalFields_HaveEmptyDefaults()
    {
        var result = new SearchResult
        {
            FileName = "game",
            FileNameWithExtension = "game.zip",
            FilePath = "game.zip",
            SystemName = "Arcade"
        };

        Assert.Equal("", result.MachineName);
        Assert.Equal("", result.FolderName);
        Assert.Equal("", result.CoverImage);
        Assert.Null(result.EmulatorManager);
        Assert.Equal(0, result.Score);
    }

    [Fact]
    public void Score_IsMutableAndUsedForRanking()
    {
        var result = new SearchResult
        {
            FileName = "game",
            FileNameWithExtension = "game.zip",
            FilePath = "game.zip",
            SystemName = "Arcade",
            Score = 5
        };

        result.Score = 42;

        Assert.Equal(42, result.Score);
    }
}
