using SimpleLauncher.Avalonia.Services.FrontendImport;
using SimpleLauncher.Core.Services.FrontendImport;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the source-system name mapper that lets ES-DE system ids and Playnite
///     platform specification ids merge into the canonical Simple Launcher systems.
/// </summary>
public class FrontendSystemNameMapperTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MapEsDeSystem_BlankInput_IsReturnedAsIs(string? id)
    {
        Assert.Equal(id, FrontendSystemNameMapper.MapEsDeSystem(id!));
    }

    [Theory]
    [InlineData("nes", "Nintendo Entertainment System")]
    [InlineData("snes", "SNES")]
    [InlineData("gb", "Game Boy")]
    [InlineData("gba", "Game Boy Advance")]
    [InlineData("gbc", "Game Boy Color")]
    [InlineData("gc", "GameCube")]
    [InlineData("n64", "N64")]
    [InlineData("megadrive", "Mega Drive")]
    [InlineData("genesis", "Genesis")]
    [InlineData("mastersystem", "Master System")]
    [InlineData("gamegear", "Game Gear")]
    [InlineData("psx", "PlayStation")]
    [InlineData("ps2", "PlayStation 2")]
    [InlineData("psp", "PSP")]
    [InlineData("psvita", "Vita")]
    [InlineData("xbox360", "Xbox 360")]
    [InlineData("tg16", "TurboGrafx16")]
    [InlineData("tg-cd", "TurboGrafx CD")]
    [InlineData("neogeo", "Neo Geo")]
    [InlineData("wonderswancolor", "WonderSwan Color")]
    [InlineData("scummvm", "ScummVM")]
    [InlineData("pc", "DOS")]
    [InlineData("windows", "Windows")]
    [InlineData("arcade", "Arcade")]
    [InlineData("mame", "Mame")]
    [InlineData("laserdisc", "LaserDisk")]
    [InlineData("daphne", "Daphne")]
    [InlineData("zxspectrum", "ZX Spectrum")]
    [InlineData("x68000", "x68000")]
    [InlineData("gamecom", "Tiger Game.com")]
    public void MapEsDeSystem_KnownIds_MapToPlatformNames(string id, string expected)
    {
        Assert.Equal(expected, FrontendSystemNameMapper.MapEsDeSystem(id));
    }

    [Fact]
    public void MapEsDeSystem_IsCaseInsensitive()
    {
        Assert.Equal("Game Boy", FrontendSystemNameMapper.MapEsDeSystem("GB"));
        Assert.Equal("Mega Drive", FrontendSystemNameMapper.MapEsDeSystem("MegaDrive"));
    }

    [Fact]
    public void MapEsDeSystem_TrimsWhitespace()
    {
        Assert.Equal("Game Boy", FrontendSystemNameMapper.MapEsDeSystem("  gb  "));
    }

    [Theory]
    [InlineData("apple2")]
    [InlineData("vectrex")]
    [InlineData("custom-system")]
    public void MapEsDeSystem_UnknownIds_PassThrough(string id)
    {
        Assert.Equal(id, FrontendSystemNameMapper.MapEsDeSystem(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("custom_platform")]
    public void MapPlayniteSpecification_UnknownIds_ReturnNull(string? specId)
    {
        Assert.Null(FrontendSystemNameMapper.MapPlayniteSpecification(specId));
    }

    [Theory]
    [InlineData("nintendo_nes", "Nintendo Entertainment System")]
    [InlineData("nintendo_super_nes", "Nintendo SNES")]
    [InlineData("nintendo_gameboy", "Nintendo Game Boy")]
    [InlineData("nintendo_wiiu", "Nintendo Wii U")]
    [InlineData("pc_windows", "PC (Windows)")]
    [InlineData("pc_dos", "PC (DOS)")]
    [InlineData("sega_genesis", "Sega Genesis")]
    [InlineData("sega_cd", "Sega CD")]
    [InlineData("sony_playstation", "Sony PlayStation")]
    [InlineData("sony_psp", "Sony PlayStation Portable")]
    [InlineData("arcade", "Arcade")]
    [InlineData("3do", "3DO Interactive Multiplayer")]
    [InlineData("coleco_vision", "Coleco ColecoVision")]
    [InlineData("nec_turbografx_cd", "NEC TurboGrafx-CD")]
    [InlineData("snk_neogeo_aes", "SNK Neo Geo")]
    public void MapPlayniteSpecification_KnownIds_MapToPlatformNames(string specId, string expected)
    {
        Assert.Equal(expected, FrontendSystemNameMapper.MapPlayniteSpecification(specId));
    }

    [Fact]
    public void MapPlayniteSpecification_IsCaseInsensitiveAndTrims()
    {
        Assert.Equal("Nintendo Entertainment System",
            FrontendSystemNameMapper.MapPlayniteSpecification(" NINTENDO_NES "));
    }
}
