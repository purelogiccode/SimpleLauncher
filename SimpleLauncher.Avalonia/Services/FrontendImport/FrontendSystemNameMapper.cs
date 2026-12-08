namespace SimpleLauncher.Avalonia.Services.FrontendImport;

/// <summary>
///     Translates source system identifiers to the platform names used by Simple Launcher's
///     system aliases. ES-DE uses short identifiers such as <c>gb</c> or <c>megadrive</c>, and
///     Playnite exposes stable platform specification ids (<c>nintendo_nes</c>) next to
///     user-editable display names. Without this mapping the import created new systems with
///     those identifiers instead of merging into the existing "Nintendo Game Boy" /
///     "Sega Genesis" / "Nintendo NES" systems. Unknown identifiers are returned unchanged.
/// </summary>
internal static class FrontendSystemNameMapper
{
    /// <summary>
    ///     ES-DE system identifier to the platform name understood by
    ///     <c>AvaloniaHelpUserService.GetCanonicalSystemName</c>.
    ///     Derived from resources/systems/windows/es_systems.xml (ES-DE 3.5.0).
    /// </summary>
    private static readonly Dictionary<string, string> EsDeSystemNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Commodore / Amstrad / Atari computers and consoles.
            ["amiga"] = "Amiga",
            ["amigacd32"] = "Amiga CD32",
            ["amstradcpc"] = "Amstrad CPC",
            ["c64"] = "Commodore 64",
            ["atari2600"] = "Atari 2600",
            ["atari5200"] = "Atari 5200",
            ["atari7800"] = "Atari 7800",
            ["atari800"] = "Atari 800",
            ["atarixe"] = "Atari 800",
            ["atarijaguar"] = "Atari Jaguar",
            ["atarijaguarcd"] = "Atari Jaguar CD",
            ["atarilynx"] = "Atari Lynx",
            ["atarist"] = "Atari ST",
            ["3do"] = "3DO",
            ["gx4000"] = "GX4000",
            ["intellivision"] = "Intellivision",
            ["colecovision"] = "Colecovision",
            ["odyssey2"] = "Odyssey",
            ["pv1000"] = "PV1000",
            ["supracan"] = "Super A'Can",
            ["cdimono1"] = "CD-i",

            // Arcade variants that Simple Launcher manages as the single "Arcade" system.
            ["arcade"] = "Arcade",
            ["mame"] = "Mame",
            ["mame-advmame"] = "Mame",
            ["cps"] = "Arcade",
            ["cps1"] = "Arcade",
            ["cps2"] = "Arcade",
            ["cps3"] = "Arcade",
            ["fba"] = "Arcade",
            ["fbneo"] = "Arcade",
            ["pcarcade"] = "Arcade",
            ["consolearcade"] = "Arcade",
            ["stv"] = "Arcade",
            ["atomiswave"] = "Atomiswave",
            ["naomi"] = "Naomi",
            ["naomi2"] = "Naomi2",
            ["model3"] = "Model 3",
            ["daphne"] = "Daphne",
            ["laserdisc"] = "LaserDisk",

            // Computers with game engines.
            ["dos"] = "DOS",
            ["pc"] = "DOS",
            ["windows"] = "Windows",
            ["windows3x"] = "Windows",
            ["windows9x"] = "Windows",
            ["fmtowns"] = "FM Towns",
            ["msx"] = "MSX",
            ["msx1"] = "MSX1",
            ["msx2"] = "MSX2",
            ["scummvm"] = "ScummVM",
            ["x68000"] = "x68000",
            ["zxspectrum"] = "ZX Spectrum",

            // Nintendo.
            ["nes"] = "Nintendo Entertainment System",
            ["famicom"] = "Famicom",
            ["fds"] = "Family Computer Disk System",
            ["snes"] = "SNES",
            ["snesna"] = "SNES",
            ["sfc"] = "Super Famicom",
            ["satellaview"] = "Satellaview",
            ["n64"] = "N64",
            ["n64dd"] = "N64DD",
            ["gc"] = "GameCube",
            ["wii"] = "Wii",
            ["wiiu"] = "WiiU",
            ["switch"] = "Switch",
            ["gb"] = "Game Boy",
            ["gbc"] = "Game Boy Color",
            ["gba"] = "Game Boy Advance",
            ["sgb"] = "Game Boy",
            ["nds"] = "DS",
            ["n3ds"] = "3DS",
            ["virtualboy"] = "Virtual Boy",

            // Sega.
            ["mastersystem"] = "Master System",
            ["mark3"] = "Mark3",
            ["gamegear"] = "Game Gear",
            ["genesis"] = "Genesis",
            ["megadrive"] = "Mega Drive",
            ["megadrivejp"] = "Mega Drive",
            ["sega32x"] = "Sega 32X",
            ["sega32xjp"] = "Sega 32X",
            ["sega32xna"] = "Sega 32X",
            ["segacd"] = "Sega CD",
            ["megacd"] = "Mega CD",
            ["megacdjp"] = "Mega CD",
            ["saturn"] = "Saturn",
            ["saturnjp"] = "Saturn",
            ["dreamcast"] = "Dreamcast",
            ["sg-1000"] = "SG-1000",

            // NEC / SNK.
            ["pcengine"] = "PC Engine",
            ["pcenginecd"] = "PC Engine CD",
            ["pcfx"] = "PC-FX",
            ["supergrafx"] = "SuperGrafx",
            ["tg16"] = "TurboGrafx16",
            ["tg-cd"] = "TurboGrafx CD",
            ["neogeo"] = "Neo Geo",
            ["neogeocd"] = "Neo Geo CD",
            ["neogeocdjp"] = "Neo Geo CD",
            ["ngp"] = "Neo Geo Pocket",
            ["ngpc"] = "Neo Geo Pocket Color",

            // Sony / Microsoft / others.
            ["psx"] = "PlayStation",
            ["ps2"] = "PlayStation 2",
            ["ps3"] = "PlayStation 3",
            ["ps4"] = "PlayStation 4",
            ["psp"] = "PSP",
            ["psvita"] = "Vita",
            ["xbox"] = "Xbox",
            ["xbox360"] = "Xbox 360",
            ["wonderswan"] = "WonderSwan",
            ["wonderswancolor"] = "WonderSwan Color",
            ["gamecom"] = "Tiger Game.com"
        };

    /// <summary>
    ///     Playnite's built-in platform specification ids (Platforms.yaml) to the platform
    ///     names understood by <c>AvaloniaHelpUserService.GetCanonicalSystemName</c>. The
    ///     specification id survives platform renames, so it is the reliable key.
    /// </summary>
    private static readonly Dictionary<string, string> PlayniteSpecificationNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["3do"] = "3DO Interactive Multiplayer",
            ["amstrad_cpc"] = "Amstrad CPC",
            ["arcade"] = "Arcade",
            ["atari_2600"] = "Atari 2600",
            ["atari_5200"] = "Atari 5200",
            ["atari_7800"] = "Atari 7800",
            ["atari_8bit"] = "Atari 8-bit",
            ["atari_jaguar"] = "Atari Jaguar",
            ["atari_lynx"] = "Atari Lynx",
            ["atari_st"] = "Atari ST/STE",
            ["bandai_wonderswan"] = "Bandai WonderSwan",
            ["bandai_wonderswan_color"] = "Bandai WonderSwan Color",
            ["coleco_vision"] = "Coleco ColecoVision",
            ["commodore_64"] = "Commodore 64",
            ["commodore_amiga"] = "Commodore Amiga",
            ["commodore_amiga_cd32"] = "Commodore Amiga CD32",
            ["magnavox_odyssey_2"] = "Magnavox Odyssey 2",
            ["mattel_intellivision"] = "Mattel Intellivision",
            ["microsoft_msx"] = "Microsoft MSX",
            ["microsoft_msx2"] = "Microsoft MSX2",
            ["microsoft_xbox"] = "Microsoft Xbox",
            ["microsoft_xbox360"] = "Microsoft Xbox 360",
            ["nec_pcfx"] = "NEC PC-FX",
            ["nec_supergrafx"] = "NEC SuperGrafx",
            ["nec_turbografx_16"] = "NEC TurboGrafx 16",
            ["nec_turbografx_cd"] = "NEC TurboGrafx-CD",
            ["nintendo_3ds"] = "Nintendo 3DS",
            ["nintendo_64"] = "Nintendo 64",
            ["nintendo_ds"] = "Nintendo DS",
            ["nintendo_dsi"] = "Nintendo DS",
            ["nintendo_nes"] = "Nintendo Entertainment System",
            ["nintendo_famicom_disk"] = "Nintendo Family Computer Disk System",
            ["nintendo_gameboyadvance"] = "Nintendo Game Boy Advance",
            ["nintendo_gameboycolor"] = "Nintendo Game Boy Color",
            ["nintendo_gameboy"] = "Nintendo Game Boy",
            ["nintendo_gamecube"] = "Nintendo GameCube",
            ["nintendo_super_nes"] = "Nintendo SNES",
            ["nintendo_switch"] = "Nintendo Switch",
            ["nintendo_virtualboy"] = "Nintendo Virtual Boy",
            ["nintendo_wii"] = "Nintendo Wii",
            ["nintendo_wiiu"] = "Nintendo Wii U",
            ["pc_dos"] = "PC (DOS)",
            ["pc_windows"] = "PC (Windows)",
            ["philips_cdi"] = "Philips CD-i",
            ["sega_32x"] = "Sega 32X",
            ["sega_cd"] = "Sega CD",
            ["sega_dreamcast"] = "Sega Dreamcast",
            ["sega_gamegear"] = "Sega Game Gear",
            ["sega_genesis"] = "Sega Genesis",
            ["sega_mastersystem"] = "Sega Master System",
            ["sega_saturn"] = "Sega Saturn",
            ["sega_sg1000"] = "Sega SG-1000",
            ["sharp_x68000"] = "Sharp X68000",
            ["sinclair_zxspectrum"] = "Sinclair ZX Spectrum",
            ["sinclair_zxspectrum3"] = "Sinclair ZX Spectrum",
            ["snk_neogeo_aes"] = "SNK Neo Geo",
            ["snk_neogeo_cd"] = "SNK Neo Geo CD",
            ["snk_neogeopocket"] = "SNK Neo Geo Pocket",
            ["snk_neogeopocket_color"] = "SNK Neo Geo Pocket Color",
            ["sony_playstation"] = "Sony PlayStation",
            ["sony_playstation2"] = "Sony PlayStation 2",
            ["sony_playstation3"] = "Sony PlayStation 3",
            ["sony_playstation4"] = "Sony PlayStation 4",
            ["sony_psp"] = "Sony PlayStation Portable",
            ["sony_vita"] = "Sony PlayStation Vita"
        };

    /// <summary>
    ///     Maps an ES-DE system identifier to its platform name, leaving unknown identifiers
    ///     untouched so an import never loses a system.
    /// </summary>
    /// <param name="systemIdentifier">The ES-DE system identifier (gamelist folder name).</param>
    /// <returns>The mapped platform name, or the identifier when no mapping exists.</returns>
    public static string MapEsDeSystem(string systemIdentifier)
    {
        if (string.IsNullOrWhiteSpace(systemIdentifier)) return systemIdentifier;
        var trimmed = systemIdentifier.Trim();
        return EsDeSystemNames.GetValueOrDefault(trimmed, trimmed);
    }

    /// <summary>
    ///     Maps a Playnite platform specification id to the Playnite platform name.
    /// </summary>
    /// <param name="specificationId">The <c>Platform.SpecificationId</c> value.</param>
    /// <returns>The platform name, or null when the id is missing or unknown.</returns>
    public static string? MapPlayniteSpecification(string? specificationId)
    {
        if (string.IsNullOrWhiteSpace(specificationId)) return null;
        return PlayniteSpecificationNames.GetValueOrDefault(specificationId.Trim());
    }
}
