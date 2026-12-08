using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Linux/macOS storefront path helper with the pure, environment-independent
///     parts of its API.
/// </summary>
public class UnixGamePathsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ExpandHome_BlankPath_ReturnsEmpty(string? path)
    {
        Assert.Equal("", UnixGamePaths.ExpandHome(path!));
    }

    [Fact]
    public void ExpandHome_TildeAlone_ReturnsTheHomeDirectory()
    {
        Assert.Equal(UnixGamePaths.Home, UnixGamePaths.ExpandHome("~"));
    }

    [Fact]
    public void ExpandHome_TildePrefix_ResolvesAgainstHome()
    {
        // Unix-native helper: the remainder keeps its Unix separators on every host.
        var expected = Path.Combine(UnixGamePaths.Home, "Games/roms");

        Assert.Equal(expected, UnixGamePaths.ExpandHome("~/Games/roms"));
    }

    [Fact]
    public void ExpandHome_TildeWithoutSeparator_IsNotExpanded()
    {
        Assert.Equal("~other/user", UnixGamePaths.ExpandHome("~other/user"));
    }

    [Fact]
    public void ExpandHome_AbsolutePath_IsReturnedUnchanged()
    {
        var path = Path.Combine(Path.GetTempPath(), "roms");
        Assert.Equal(path, UnixGamePaths.ExpandHome(path));
    }

    [Fact]
    public void ExpandHome_RelativePath_IsReturnedUnchanged()
    {
        Assert.Equal("roms/game.bin", UnixGamePaths.ExpandHome("roms/game.bin"));
    }

    [Fact]
    public void ExpandHome_DoesNotChangeInnerTildes()
    {
        Assert.Equal("/tmp/a~b", UnixGamePaths.ExpandHome("/tmp/a~b"));
    }

    [Fact]
    public void IsOnPath_ReturnsFalseForAnExecutableThatDoesNotExist()
    {
        Assert.False(UnixGamePaths.IsOnPath("simplelauncher-definitely-missing-" + Guid.NewGuid().ToString("N")));
    }
}
