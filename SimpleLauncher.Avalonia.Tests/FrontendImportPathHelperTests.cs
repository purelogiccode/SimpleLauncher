using SimpleLauncher.Core.Services.FrontendImport;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the shared path helper used by the frontend importers (home expansion and
///     separator normalization for gamelist entries authored on another OS).
/// </summary>
public class FrontendImportPathHelperTests
{
    private static readonly string Home =
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    public void ExpandHome_TildeAlone_ReturnsTheHomeDirectory()
    {
        Assert.Equal(Home, FrontendImportPathHelper.ExpandHome("~"));
    }

    [Fact]
    public void ExpandHome_TildeWithUnixSeparator_ResolvesAgainstHome()
    {
        Assert.Equal(Path.Combine(Home, "ROMs", "nes"),
            FrontendImportPathHelper.ExpandHome("~/ROMs/nes"));
    }

    [Fact]
    public void ExpandHome_TildeWithWindowsSeparator_ResolvesAgainstHome()
    {
        Assert.Equal(Path.Combine(Home, "ROMs", "nes"),
            FrontendImportPathHelper.ExpandHome("~\\ROMs\\nes"));
    }

    [Fact]
    public void ExpandHome_DoesNotExpandTildesInTheMiddleOfAPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "a~b");
        Assert.Equal(path, FrontendImportPathHelper.ExpandHome(path));
    }

    [Fact]
    public void ExpandHome_NormalizesUnixSeparatorsToTheHostSeparator()
    {
        var normalized = FrontendImportPathHelper.ExpandHome("roms/nes/mario.nes");

        Assert.Equal(Path.Combine("roms", "nes", "mario.nes"), normalized);
    }

    [Fact]
    public void ExpandHome_NormalizesWindowsSeparatorsToTheHostSeparator()
    {
        var normalized = FrontendImportPathHelper.ExpandHome(@"roms\nes\mario.nes");

        Assert.Equal(Path.Combine("roms", "nes", "mario.nes"), normalized);
    }

    [Fact]
    public void ExpandHome_MixedSeparators_AreNormalized()
    {
        var normalized = FrontendImportPathHelper.ExpandHome(@"roms/nes\mario.nes");

        Assert.Equal(Path.Combine("roms", "nes", "mario.nes"), normalized);
    }

    [Fact]
    public void ExpandHome_AbsolutePath_KeepsItsRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "roms", "nes");
        Assert.Equal(path, FrontendImportPathHelper.ExpandHome(path));
    }

    [Fact]
    public void ExpandHome_Whitespace_IsReturnedUnchanged()
    {
        Assert.Equal("   ", FrontendImportPathHelper.ExpandHome("   "));
    }
}
