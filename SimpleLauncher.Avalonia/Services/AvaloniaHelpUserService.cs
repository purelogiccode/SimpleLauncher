using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.HelpUser;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Provides emulator parameter help text for systems, sourced from parameters.md
///     (loaded by the Core <see cref="HelpUserManager" />). Avalonia port of the WPF
///     <c>HelpUserService</c>: the same markdown parser (headings to bold, **bold**,
///     [text](url) and raw URLs) renders into <see cref="SelectableTextBlock" /> inlines,
///     with links as underlined inline spans (WPF <c>Hyperlink</c> parity) instead of
///     embedded controls, so text flows and wraps exactly like the WPF RichTextBox.
/// </summary>
internal class AvaloniaHelpUserService
{
    /// <summary>
    ///     Maps system-name aliases (user-typed names) to the canonical names used by parameters.md.
    ///     Same alias set as the WPF HelpUserService.
    /// </summary>
    private static readonly Dictionary<string, string> AliasToCanonicalName = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Amstrad CPC", "Amstrad CPC" },
        { "CPC", "Amstrad CPC" },
        { "Amstrad CPC GX4000", "Amstrad GX4000" },
        { "Amstrad GX4000", "Amstrad GX4000" },
        { "CPC GX4000", "Amstrad GX4000" },
        { "GX4000", "Amstrad GX4000" },
        { "Arcade", "Arcade" },
        { "Mame", "Arcade" },
        { "Raine", "Arcade" },
        { "Atari 2600", "Atari 2600" },
        { "Atari2600", "Atari 2600" },
        { "Atari 5200", "Atari 5200" },
        { "Atari5200", "Atari 5200" },
        { "Atari 7800", "Atari 7800" },
        { "Atari7800", "Atari 7800" },
        { "Atari 8-Bit", "Atari 8-Bit" },
        { "Atari 8-Bits", "Atari 8-Bit" },
        { "Atari 8 bits", "Atari 8-Bit" },
        { "Atari 8bits", "Atari 8-Bit" },
        { "Atari 800", "Atari 8-Bit" },
        { "Atari Jaguar", "Atari Jaguar" },
        { "Jaguar", "Atari Jaguar" },
        { "Atari Jaguar CD", "Atari Jaguar CD" },
        { "Jaguar CD", "Atari Jaguar CD" },
        { "Atari Lynx", "Atari Lynx" },
        { "Lynx", "Atari Lynx" },
        { "Atari ST", "Atari ST" },
        { "AtariST", "Atari ST" },
        { "Atari ST/STE", "Atari ST" },
        { "Atomiswave", "Atomiswave" },
        { "Bandai WonderSwan", "Bandai WonderSwan" },
        { "Bandai Wonder Swan", "Bandai WonderSwan" },
        { "WonderSwan", "Bandai WonderSwan" },
        { "Wonder Swan", "Bandai WonderSwan" },
        { "Bandai WonderSwan Color", "Bandai WonderSwan Color" },
        { "Bandai Wonder Swan Color", "Bandai WonderSwan Color" },
        { "WonderSwan Color", "Bandai WonderSwan Color" },
        { "Wonder Swan Color", "Bandai WonderSwan Color" },
        { "Casio PV-1000", "Casio PV-1000" },
        { "Casio PV1000", "Casio PV-1000" },
        { "Casio PV 1000", "Casio PV-1000" },
        { "PV-1000", "Casio PV-1000" },
        { "PV1000", "Casio PV-1000" },
        { "PV 1000", "Casio PV-1000" },
        { "Colecovision", "Colecovision" },
        { "Commander Genius", "Commander Genius" },
        { "Comander Genius", "Commander Genius" },
        { "Commodore 64", "Commodore 64" },
        { "Commodore64", "Commodore 64" },
        { "Commodore C64/128/MAX", "Commodore 64" },
        { "Commodore 128", "Commodore 128" },
        { "Commodore128", "Commodore 128" },
        { "Amiga", "Commodore Amiga" },
        { "Commodore Amiga", "Commodore Amiga" },
        { "Commodore Amiga CD32", "Commodore Amiga CD32" },
        { "Commodore Amiga CD", "Commodore Amiga CD32" },
        { "Amiga CD", "Commodore Amiga CD32" },
        { "Amiga CD32", "Commodore Amiga CD32" },
        { "AmigaCD", "Commodore Amiga CD32" },
        { "AmigaCD32", "Commodore Amiga CD32" },
        { "FMTowns", "FM Towns" },
        { "FM Towns", "FM Towns" },
        { "LaserDisk", "LaserDisk" },
        { "Laser Disk", "LaserDisk" },
        { "Daphne", "LaserDisk" },
        { "Magnavox Odyssey 2", "Magnavox Odyssey 2" },
        { "Odyssey", "Magnavox Odyssey 2" },
        { "Mattel Aquarius", "Mattel Aquarius" },
        { "Aquarius", "Mattel Aquarius" },
        { "Mattel Intellivision", "Mattel Intellivision" },
        { "Intellivision", "Mattel Intellivision" },
        { "Microsoft DOS", "Microsoft DOS" },
        { "DOS", "Microsoft DOS" },
        { "PC (DOS)", "Microsoft DOS" },
        { "Microsoft MSX", "Microsoft MSX" },
        { "MSX", "Microsoft MSX" },
        { "MSX1", "Microsoft MSX" },
        { "Microsoft MSX2", "Microsoft MSX2" },
        { "MSX2", "Microsoft MSX2" },
        { "MSX 2", "Microsoft MSX2" },
        { "Microsoft Windows", "Microsoft Windows" },
        { "Windows", "Microsoft Windows" },
        { "PC", "Microsoft Windows" },
        { "PC (Windows)", "Microsoft Windows" },
        { "PC (Microsoft Windows)", "Microsoft Windows" },
        { "Microsoft Xbox", "Microsoft Xbox" },
        { "Xbox", "Microsoft Xbox" },
        { "Xbox Original", "Microsoft Xbox" },
        { "Microsoft Xbox 360", "Microsoft Xbox 360" },
        { "Xbox 360", "Microsoft Xbox 360" },
        { "Xbox360", "Microsoft Xbox 360" },
        { "Microsoft Xbox 360 XBLA", "Microsoft Xbox 360 XBLA" },
        { "Xbox 360 XBLA", "Microsoft Xbox 360 XBLA" },
        { "Xbox360 XBLA", "Microsoft Xbox 360 XBLA" },
        { "XBLA", "Microsoft Xbox 360 XBLA" },
        { "NEC PC Engine", "NEC PC Engine" },
        { "PC Engine", "NEC PC Engine" },
        { "PCEngine", "NEC PC Engine" },
        { "NEC PC Engine CD", "NEC PC Engine CD" },
        { "PC Engine CD", "NEC PC Engine CD" },
        { "PCEngine CD", "NEC PC Engine CD" },
        { "PCEngineCD", "NEC PC Engine CD" },
        { "NEC PC-FX", "NEC PC-FX" },
        { "PC-FX", "NEC PC-FX" },
        { "PCFX", "NEC PC-FX" },
        { "NEC SuperGrafx", "NEC SuperGrafx" },
        { "SuperGrafx", "NEC SuperGrafx" },
        { "NEC TurboGrafx-16", "NEC TurboGrafx-16" },
        { "NEC TurboGrafx 16", "NEC TurboGrafx-16" },
        { "NEC TurboGrafx", "NEC TurboGrafx-16" },
        { "TurboGrafx", "NEC TurboGrafx-16" },
        { "TurboGrafx16", "NEC TurboGrafx-16" },
        { "NEC TurboGrafx CD", "NEC PC Engine CD" },
        { "NEC TurboGrafx-CD", "NEC PC Engine CD" },
        { "TurboGrafx CD", "NEC PC Engine CD" },
        { "TurboGrafx-CD", "NEC PC Engine CD" },
        { "TurboGrafxCD", "NEC PC Engine CD" },
        { "Nintendo 3DS", "Nintendo 3DS" },
        { "Nintendo3DS", "Nintendo 3DS" },
        { "3DS", "Nintendo 3DS" },
        { "Nintendo 64", "Nintendo 64" },
        { "Nintendo64", "Nintendo 64" },
        { "N64", "Nintendo 64" },
        { "Nintendo 64DD", "Nintendo 64DD" },
        { "Nintendo64DD", "Nintendo 64DD" },
        { "N64DD", "Nintendo 64DD" },
        { "Nintendo DS", "Nintendo DS" },
        { "NintendoDS", "Nintendo DS" },
        { "DS", "Nintendo DS" },
        { "Nintendo DSi", "Nintendo DS" },
        { "Nintendo Family Computer Disk System", "Nintendo Family Computer Disk System" },
        { "Family Computer Disk System", "Nintendo Family Computer Disk System" },
        { "Famicom Disk System", "Nintendo Family Computer Disk System" },
        { "Nintendo Famicom Disk System", "Nintendo Family Computer Disk System" },
        { "Nintendo Game Boy", "Nintendo Game Boy" },
        { "Game Boy", "Nintendo Game Boy" },
        { "GameBoy", "Nintendo Game Boy" },
        { "Nintendo Game Boy Advance", "Nintendo Game Boy Advance" },
        { "Game Boy Advance", "Nintendo Game Boy Advance" },
        { "GameBoy Advance", "Nintendo Game Boy Advance" },
        { "Nintendo Game Boy Color", "Nintendo Game Boy Color" },
        { "Game Boy Color", "Nintendo Game Boy Color" },
        { "GameBoy Color", "Nintendo Game Boy Color" },
        { "Nintendo GameCube", "Nintendo GameCube" },
        { "GameCube", "Nintendo GameCube" },
        { "Nintendo NES", "Nintendo NES" },
        { "NES", "Nintendo NES" },
        { "Nintendo Entertainment System", "Nintendo NES" },
        { "Nintendo Famicom", "Nintendo NES" },
        { "Famicom", "Nintendo NES" },
        { "Nintendo Satellaview", "Nintendo Satellaview" },
        { "Satellaview", "Nintendo Satellaview" },
        { "Nintendo SNES", "Nintendo SNES" },
        { "SNES", "Nintendo SNES" },
        { "Super Nintendo", "Nintendo SNES" },
        { "Super NES", "Nintendo SNES" },
        { "Super Nintendo Entertainment System", "Nintendo SNES" },
        { "Nintendo Super Famicom", "Nintendo SNES" },
        { "Super Famicom", "Nintendo SNES" },
        { "Nintendo SNES MSU1", "Nintendo SNES MSU1" },
        { "Nintendo Super NES MSU1", "Nintendo SNES MSU1" },
        { "SNES MSU1", "Nintendo SNES MSU1" },
        { "MSU1", "Nintendo SNES MSU1" },
        { "Super NES MSU1", "Nintendo SNES MSU1" },
        { "Nintendo Switch", "Nintendo Switch" },
        { "Switch", "Nintendo Switch" },
        { "Nintendo Virtual Boy", "Nintendo Virtual Boy" },
        { "Nintendo VirtualBoy", "Nintendo Virtual Boy" },
        { "Virtual Boy", "Nintendo Virtual Boy" },
        { "VirtualBoy", "Nintendo Virtual Boy" },
        { "Virtual-Boy", "Nintendo Virtual Boy" },
        { "V-Boy", "Nintendo Virtual Boy" },
        { "VBoy", "Nintendo Virtual Boy" },
        { "Nintendo Wii", "Nintendo Wii" },
        { "Wii", "Nintendo Wii" },
        { "Nintendo WiiU", "Nintendo WiiU" },
        { "WiiU", "Nintendo WiiU" },
        { "Nintendo Wii U", "Nintendo WiiU" },
        { "Wii U", "Nintendo WiiU" },
        { "Nintendo WiiWare", "Nintendo WiiWare" },
        { "WiiWare", "Nintendo WiiWare" },
        { "Panasonic 3DO", "Panasonic 3DO" },
        { "Panasonic3DO", "Panasonic 3DO" },
        { "3DO", "Panasonic 3DO" },
        { "3DO Interactive Multiplayer", "Panasonic 3DO" },
        { "Coleco ColecoVision", "Colecovision" },
        { "Philips CD-i", "Philips CD-i" },
        { "Philips CDi", "Philips CD-i" },
        { "CD-i", "Philips CD-i" },
        { "CDi", "Philips CD-i" },
        { "ScummVM", "ScummVM" },
        { "Scumm-VM", "ScummVM" },
        { "Sega Dreamcast", "Sega Dreamcast" },
        { "Dreamcast", "Sega Dreamcast" },
        { "Sega Game Gear", "Sega Game Gear" },
        { "Game Gear", "Sega Game Gear" },
        { "GameGear", "Sega Game Gear" },
        { "Sega Genesis", "Sega Genesis" },
        { "Genesis", "Sega Genesis" },
        { "Mega Drive", "Sega Genesis" },
        { "MegaDrive", "Sega Genesis" },
        { "Sega Mega Drive", "Sega Genesis" },
        { "Sega Mega Drive/Genesis", "Sega Genesis" },
        { "Sega Mega Drive / Genesis", "Sega Genesis" },
        { "Sega Genesis 32X", "Sega Genesis 32X" },
        { "Genesis 32X", "Sega Genesis 32X" },
        { "Genesis32X", "Sega Genesis 32X" },
        { "Sega 32X", "Sega Genesis 32X" },
        { "Sega32X", "Sega Genesis 32X" },
        { "Sega Genesis CD", "Sega Genesis CD" },
        { "Genesis CD", "Sega Genesis CD" },
        { "GenesisCD", "Sega Genesis CD" },
        { "Sega CD", "Sega Genesis CD" },
        { "SegaCD", "Sega Genesis CD" },
        { "Mega CD", "Sega Genesis CD" },
        { "MegaCD", "Sega Genesis CD" },
        { "Sega Mega CD", "Sega Genesis CD" },
        { "Mega Drive CD", "Sega Genesis CD" },
        { "MegaDrive CD", "Sega Genesis CD" },
        { "Sega Master System", "Sega Master System" },
        { "Sega Master System/Mark III", "Sega Master System" },
        { "MasterSystem", "Sega Master System" },
        { "Master System", "Sega Master System" },
        { "Sega Mark3", "Sega Master System" },
        { "Mark3", "Sega Master System" },
        { "Sega MarkIII", "Sega Master System" },
        { "MarkIII", "Sega Master System" },
        { "Mark III", "Sega Master System" },
        { "Sega Model 3", "Sega Model 3" },
        { "Model 3", "Sega Model 3" },
        { "Model3", "Sega Model 3" },
        { "Sega Naomi", "Sega Naomi" },
        { "SegaNaomi", "Sega Naomi" },
        { "Naomi", "Sega Naomi" },
        { "Sega Naomi2", "Sega Naomi 2" },
        { "SegaNaomi2", "Sega Naomi 2" },
        { "Naomi2", "Sega Naomi 2" },
        { "Sega Saturn", "Sega Saturn" },
        { "Saturn", "Sega Saturn" },
        { "Sega SC-3000", "Sega SC-3000" },
        { "Sega SC3000", "Sega SC-3000" },
        { "SC-3000", "Sega SC-3000" },
        { "SC3000", "Sega SC-3000" },
        { "Sega SG-1000", "Sega SG-1000" },
        { "Sega SG1000", "Sega SG-1000" },
        { "SG-1000", "Sega SG-1000" },
        { "SG1000", "Sega SG-1000" },
        { "Sharp x68000", "Sharp x68000" },
        { "Sharp x-68000", "Sharp x68000" },
        { "x68000", "Sharp x68000" },
        { "x-68000", "Sharp x68000" },
        { "Sinclair ZX Spectrum", "Sinclair ZX Spectrum" },
        { "ZX Spectrum", "Sinclair ZX Spectrum" },
        { "ZX-Spectrum", "Sinclair ZX Spectrum" },
        { "Spectrum", "Sinclair ZX Spectrum" },
        { "Sinclair ZX Spectrum +3", "Sinclair ZX Spectrum" },
        { "SNK Neo Geo", "SNK Neo Geo" },
        { "SNK NeoGeo", "SNK Neo Geo" },
        { "Neo Geo", "SNK Neo Geo" },
        { "NeoGeo", "SNK Neo Geo" },
        { "SNK Neo Geo AES", "SNK Neo Geo" },
        { "SNK Neo Geo CD", "SNK Neo Geo CD" },
        { "SNK NeoGeo CD", "SNK Neo Geo CD" },
        { "SNK NeoGeoCD", "SNK Neo Geo CD" },
        { "Neo Geo CD", "SNK Neo Geo CD" },
        { "NeoGeo CD", "SNK Neo Geo CD" },
        { "NeoGeoCD", "SNK Neo Geo CD" },
        { "SNK Neo Geo Pocket", "SNK Neo Geo Pocket" },
        { "SNK NeoGeo Pocket", "SNK Neo Geo Pocket" },
        { "NeoGeo Pocket", "SNK Neo Geo Pocket" },
        { "SNK Neo Geo Pocket Color", "SNK Neo Geo Pocket Color" },
        { "SNK NeoGeo Pocket Color", "SNK Neo Geo Pocket Color" },
        { "Neo Geo Pocket Color", "SNK Neo Geo Pocket Color" },
        { "NeoGeo Pocket Color", "SNK Neo Geo Pocket Color" },
        { "Sony PlayStation 1", "Sony PlayStation 1" },
        { "Sony PlayStation", "Sony PlayStation 1" },
        { "PlayStation 1", "Sony PlayStation 1" },
        { "PlayStation", "Sony PlayStation 1" },
        { "PSX", "Sony PlayStation 1" },
        { "PSX1", "Sony PlayStation 1" },
        { "PSX 1", "Sony PlayStation 1" },
        { "Sony PlayStation 2", "Sony PlayStation 2" },
        { "PlayStation 2", "Sony PlayStation 2" },
        { "PSX2", "Sony PlayStation 2" },
        { "PSX 2", "Sony PlayStation 2" },
        { "Sony PlayStation 3", "Sony PlayStation 3" },
        { "PlayStation 3", "Sony PlayStation 3" },
        { "PSX3", "Sony PlayStation 3" },
        { "PSX 3", "Sony PlayStation 3" },
        { "Sony PlayStation 4", "Sony PlayStation 4" },
        { "PlayStation 4", "Sony PlayStation 4" },
        { "PSX4", "Sony PlayStation 4" },
        { "PSX 4", "Sony PlayStation 4" },
        { "Sony PlayStation Vita", "Sony PlayStation Vita" },
        { "PlayStation Vita", "Sony PlayStation Vita" },
        { "Vita", "Sony PlayStation Vita" },
        { "Sony PSP", "Sony PSP" },
        { "PlayStation Portable", "Sony PSP" },
        { "Sony PlayStation Portable", "Sony PSP" },
        { "PSP", "Sony PSP" },
        { "Super A'Can", "Super Acan" },
        { "Super ACan", "Super Acan" },
        { "Super-A'Can", "Super Acan" },
        { "Super-ACan", "Super Acan" },
        { "SuperA'Can", "Super Acan" },
        { "SuperACan", "Super Acan" },
        { "A'Can", "Super Acan" },
        { "ACan", "Super Acan" },
        { "Zeebo", "Zeebo" }
    };

    private static readonly Regex HeadingRegex = new(@"^##\s*(?<text>.*?)$",
        RegexOptions.Multiline | RegexOptions.Compiled | RegexOptions.ExplicitCapture,
        TimeSpan.FromMilliseconds(1000));

    private static readonly Regex BoldRegex = new(@"\*\*(?<text>.*?)\*\*",
        RegexOptions.Compiled | RegexOptions.ExplicitCapture,
        TimeSpan.FromMilliseconds(1000));

    private static readonly Regex MarkdownLinkRegex = new(@"\[(?<text>[^\]]+?)\]\((?<url>https?://\S+?)\)",
        RegexOptions.Compiled, TimeSpan.FromMilliseconds(1000));

    private static readonly Regex RawUrlRegex =
        new(@"\b(?:https?://|www\.)\S+\b", RegexOptions.Compiled, TimeSpan.FromMilliseconds(1000));

    // Clickable link ranges (flattened inline-text offsets) per rendered text block,
    // plus a flag so the pointer handlers are attached only once per control.
    private static readonly ConditionalWeakTable<SelectableTextBlock, LinkState> LinkStates = new();

    private readonly LocalizationService? _localization;
    private readonly HelpUserManager _manager;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaHelpUserService" /> class
    ///     and starts loading the parameters file.
    /// </summary>
    /// <param name="logger">The Serilog logger.</param>
    /// <param name="messageBoxLibrary">The message box service for user notifications.</param>
    /// <param name="localization">
    ///     Optional localization service for fallback messages
    ///     (WPF DynamicResource Nosystemnameprovided / Nodetailsavailablefor parity).
    /// </param>
    /// <param name="recovery">Optional host recovery actions for parameters.md reinstall prompts.</param>
    public AvaloniaHelpUserService(
        ILogger logger,
        IMessageBoxLibraryService messageBoxLibrary,
        LocalizationService? localization = null,
        IApplicationRecoveryService? recovery = null)
    {
        _localization = localization;
        _manager = new HelpUserManager(logger, messageBoxLibrary, recovery);
        // Load synchronously so GetHelpText/HasSystemDetails see the systems immediately;
        // the previous fire-and-forget LoadAsync raced callers and its failures were never
        // observed by the surrounding try/catch.
        _manager.LoadSynchronously();
    }

    /// <summary>
    ///     Gets the help text for the given system name (alias-aware), falling back to
    ///     a message when no information is available for the system.
    /// </summary>
    /// <param name="systemName">The name of the system to get help for.</param>
    /// <returns>The help text for the system.</returns>
    public string GetHelpText(string systemName)
    {
        if (string.IsNullOrEmpty(systemName))
            return _localization?.GetString("Nosystemnameprovided") ?? "No system name provided.";

        var canonicalName = AliasToCanonicalName.GetValueOrDefault(systemName, systemName);
        // parameters.md uses <br> tags; strip them like the WPF renderer does and convert
        // "## Heading" to "**Heading**" so Markdown.Avalonia renders it as bold like WPF's
        // FlowDocument (WPF HeadingRegex -> **bold**). Keeps **bold**, [text](url) and raw URLs intact.
        var text = GetSystemDetails(canonicalName).Replace("<br>", string.Empty, StringComparison.Ordinal);
        return HeadingRegex.Replace(text, static m => $"**{m.Groups["text"].Value.Trim()}**");
    }

    /// <summary>
    ///     Maps a frontend/platform alias (for example LaunchBox's "Nintendo Entertainment
    ///     System" or ES-DE's "nes") to the canonical system name used by Simple Launcher.
    ///     Unknown names are returned unchanged so an import never loses a platform.
    /// </summary>
    /// <param name="systemName">The source system/platform name.</param>
    /// <returns>The canonical Simple Launcher system name.</returns>
    internal static string GetCanonicalSystemName(string? systemName)
    {
        if (string.IsNullOrWhiteSpace(systemName)) return systemName ?? "";
        return AliasToCanonicalName.GetValueOrDefault(systemName, systemName);
    }

    /// <summary>
    ///     Updates a <see cref="SelectableTextBlock" /> with WPF-parity formatted help text.
    ///     Uses the same regex pipeline as WPF HelpUserService.SetTextWithMarkdownInternal:
    ///     headings→bold, **bold**, [text](url) links, and raw URLs become clickable hyperlinks.
    /// </summary>
    public void UpdateHelpTextBlock(SelectableTextBlock textBlock, string systemName)
    {
        var text = GetHelpText(systemName);
        SetTextWithMarkdown(textBlock, text);
    }

    private static void SetTextWithMarkdown(SelectableTextBlock textBlock, string text)
    {
        if (textBlock.Inlines == null)
            textBlock.Inlines = new InlineCollection();
        else
            textBlock.Inlines.Clear();

        textBlock.TextWrapping = TextWrapping.Wrap;

        // Per-block link map: rebuilt on every update; pointer handlers attached once.
        var state = LinkStates.GetOrCreateValue(textBlock);
        state.Links.Clear();
        EnsurePointerHandlers(textBlock, state);

        // Normalize line endings: the Core parser joins lines with Environment.NewLine,
        // and Avalonia runs must not receive raw \r (WPF FlowDocument handles both).
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');

        // WPF parity: strip <br> already done in GetHelpText, but keep for direct calls
        text = text.Replace("<br>", string.Empty, StringComparison.Ordinal);
        text = HeadingRegex.Replace(text, static m => $"**{m.Groups["text"].Value.Trim()}**");

        var matches = new List<(Match Match, string Type)>();
        foreach (Match m in BoldRegex.Matches(text)) matches.Add((m, "bold"));

        foreach (Match m in MarkdownLinkRegex.Matches(text)) matches.Add((m, "markdownLink"));

        matches.Sort(static (a, b) => a.Match.Index.CompareTo(b.Match.Index));

        var inlines = textBlock.Inlines;
        var sourceIndex = 0;
        var emittedLength = 0;

        foreach (var (match, type) in matches)
        {
            // Skip matches that overlap an already-emitted region: a markdown link nested in a
            // bold segment (e.g. **[click](url)**) starts before the bold match ends and used
            // to be emitted a second time, duplicating text and leaving stray ** markers.
            if (match.Index < sourceIndex) continue;

            if (match.Index > sourceIndex)
                emittedLength += AddPlainText(inlines, text[sourceIndex..match.Index], state, emittedLength);

            if (string.Equals(type, "bold", StringComparison.OrdinalIgnoreCase))
            {
                var value = match.Groups["text"].Value;
                var bold = new Bold();
                bold.Inlines.Add(new Run(value));
                inlines.Add(bold);
                emittedLength += value.Length;
            }
            else if (string.Equals(type, "markdownLink", StringComparison.OrdinalIgnoreCase))
            {
                var linkText = match.Groups["text"].Value;
                var url = match.Groups["url"].Value;
                state.Links.Add(new LinkRange(emittedLength, linkText.Length, url));
                inlines.Add(CreateLinkInline(linkText));
                emittedLength += linkText.Length;
            }

            sourceIndex = match.Index + match.Length;
        }

        if (sourceIndex < text.Length)
            AddPlainText(inlines, text[sourceIndex..], state, emittedLength);
    }

    private static int AddPlainText(InlineCollection inlines, string text, LinkState state, int startOffset)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        // Preserve line breaks like WPF's FlowDocument: split on \n and insert LineBreak between lines
        var emitted = 0;
        var lines = text.Split('\n');
        for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
        {
            var line = lines[lineIdx];
            if (lineIdx > 0)
            {
                inlines.Add(new LineBreak());
                // LineBreak contributes Environment.NewLine to the flattened inline text
                emitted += Environment.NewLine.Length;
            }

            if (string.IsNullOrEmpty(line)) continue;

            var parts = RawUrlRegex.Split(line);
            var matches = RawUrlRegex.Matches(line);
            var matchIndex = 0;

            foreach (var part in parts)
            {
                if (!string.IsNullOrEmpty(part))
                {
                    inlines.Add(new Run(part));
                    emitted += part.Length;
                }

                if (matchIndex < matches.Count)
                {
                    var rawUrl = matches[matchIndex].Value;
                    var navigateUrl = rawUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? rawUrl
                        : "http://" + rawUrl;
                    // Use the global offset: a segment-local offset made links after bold/link
                    // segments clickable at the wrong place in the flattened text.
                    state.Links.Add(new LinkRange(startOffset + emitted, rawUrl.Length, navigateUrl));
                    inlines.Add(CreateLinkInline(rawUrl));
                    emitted += rawUrl.Length;
                    matchIndex++;
                }
            }
        }

        return emitted;
    }

    /// <summary>
    ///     Creates an underlined inline link span (WPF <c>Hyperlink</c> parity). The click is
    ///     handled by the parent text block's pointer handlers (see <see cref="FindLink" />),
    ///     so the link stays part of the text flow and wraps like regular text.
    /// </summary>
    private static Span CreateLinkInline(string linkText)
    {
        var span = new Span { TextDecorations = TextDecorations.Underline };
        span.Inlines.Add(new Run(linkText));

        // Theme-aware link color (same App LinkBrush used by the other Avalonia hyperlinks)
        span.Bind(TextElement.ForegroundProperty, new DynamicResourceExtension("LinkBrush"));
        return span;
    }

    private static void EnsurePointerHandlers(SelectableTextBlock textBlock, LinkState state)
    {
        if (state.HandlersAttached) return;

        state.HandlersAttached = true;
        textBlock.PointerMoved += OnPointerMoved;
        textBlock.PointerPressed += OnPointerPressed;
        textBlock.PointerExited += OnPointerExited;
    }

    private static void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not SelectableTextBlock textBlock) return;

        if (FindLink(textBlock, e.GetPosition(textBlock)) is not null)
            textBlock.Cursor = new Cursor(StandardCursorType.Hand);
        else
            textBlock.ClearValue(InputElement.CursorProperty);
    }

    private static void OnPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is SelectableTextBlock textBlock) textBlock.ClearValue(InputElement.CursorProperty);
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not SelectableTextBlock textBlock) return;
        if (!e.GetCurrentPoint(textBlock).Properties.IsLeftButtonPressed) return;

        if (FindLink(textBlock, e.GetPosition(textBlock)) is not { } link) return;

        e.Handled = true;
        _ = ExternalLinkHelper.TryOpenUrlAsync(link.Url, TopLevel.GetTopLevel(textBlock));
    }

    /// <summary>
    ///     Returns the link under the given point, using the text layout's hit testing and
    ///     the flattened-inline offset ranges captured while the inlines were built.
    /// </summary>
    private static LinkRange? FindLink(SelectableTextBlock textBlock, Point point)
    {
        if (!LinkStates.TryGetValue(textBlock, out var state) || state.Links.Count == 0) return null;

        var padding = textBlock.Padding;
        var hit = textBlock.TextLayout.HitTestPoint(new Point(point.X - padding.Left, point.Y - padding.Top));
        if (!hit.IsInside) return null;

        var position = hit.TextPosition;
        foreach (var link in state.Links)
        {
            if (position >= link.Start && position < link.Start + link.Length) return link;
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the help file has been loaded and contains the system.
    /// </summary>
    /// <param name="systemName">The name of the system to check.</param>
    public bool HasSystemDetails(string systemName)
    {
        if (string.IsNullOrEmpty(systemName)) return false;

        var canonicalName = AliasToCanonicalName.GetValueOrDefault(systemName, systemName);
        return _manager.Systems.Any(s => s.SystemName.Contains(canonicalName, StringComparison.OrdinalIgnoreCase));
    }

    private string GetSystemDetails(string systemName)
    {
        // Fetch the system details from the configuration
        var system =
            _manager.Systems.FirstOrDefault(s => s.SystemName.Contains(systemName, StringComparison.OrdinalIgnoreCase));

        // WPF parity: use Noinformationavailableforsystem key without quote wrapping
        var fallback = _localization?.GetString("Noinformationavailableforsystem") ??
                       "No information available for system";
        return system?.SystemHelperText ?? $"{fallback} {systemName}";
    }

    /// <summary>A clickable link's range in the flattened inline text.</summary>
    private readonly record struct LinkRange(int Start, int Length, string Url);

    /// <summary>Per-text-block clickable link ranges and pointer-handler state.</summary>
    private sealed class LinkState
    {
        public bool HandlersAttached { get; set; }

        public List<LinkRange> Links { get; } = [];
    }
}