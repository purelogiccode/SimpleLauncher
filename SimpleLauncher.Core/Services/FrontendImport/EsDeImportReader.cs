using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SimpleLauncher.Core.Services.FrontendImport;

/// <summary>
///     Reads an ES-DE library from its <c>gamelists\&lt;system&gt;\gamelist.xml</c> files.
///     The gamelist stores ROM and media paths relative to the system's ROM folder, so the
///     reader resolves them against the ES-DE settings ROM directory and the standard
///     <c>ROMs\&lt;system&gt;</c> layout.
/// </summary>
public sealed class EsDeImportReader : IFrontendImportReader
{
    private static readonly string[] DateFormats =
    [
        "yyyyMMdd'T'HHmmss",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd",
        "yyyyMMdd"
    ];

    /// <inheritdoc />
    public FrontendImportSource Source => FrontendImportSource.EsDe;

    /// <inheritdoc />
    public Task<FrontendImportPreview> ReadAsync(FrontendImportOptions options,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Read(options, cancellationToken), cancellationToken);
    }

    private static FrontendImportPreview Read(FrontendImportOptions options,
        CancellationToken cancellationToken)
    {
        var input = FrontendImportPathHelper.ExpandHome(options.DataPath);
        var (gamelists, isLegacyRomRoot) = ResolveGamelistsDirectory(input);
        var configRoot = Path.GetDirectoryName(gamelists) ?? input;
        var settings = ReadEsDeSettings(configRoot);
        var primaryRomRoot = ResolvePrimaryRomRoot(options, settings.RomDirectory);
        var customSystems = ReadCustomSystems(configRoot, primaryRomRoot);
        var romRoots = ResolveRomRoots(options, configRoot, gamelists, isLegacyRomRoot, settings.RomDirectory);
        var mediaRoots = ResolveMediaRoots(configRoot, settings.MediaDirectory);
        var warnings = new List<string>();
        var systems = new List<FrontendImportSystem>();

        foreach (var systemDirectory in Directory.EnumerateDirectories(gamelists)
                     .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var gamelistPath = Path.Combine(systemDirectory, "gamelist.xml");
            if (!File.Exists(gamelistPath)) continue;

            var systemId = Path.GetFileName(systemDirectory);
            customSystems.TryGetValue(systemId, out var customSystem);

            // A custom system may point at its own ROM folder (custom_systems/es_systems.xml),
            // otherwise the conventional ROMs/<system> layout applies.
            var systemRomFolder = customSystem?.StartPath is { } customStart && Directory.Exists(customStart)
                ? customStart
                : romRoots.Select(root => Path.Combine(root, systemId)).FirstOrDefault(Directory.Exists);
            var system = new FrontendImportSystem { SystemName = systemId };
            if (systemRomFolder is not null) system.RomFolders.Add(systemRomFolder);
            if (customSystem is not null) system.FileExtensions.AddRange(customSystem.Extensions);
            var mediaIndex = BuildMediaIndex(mediaRoots, systemId);

            try
            {
                var document = LoadXml(gamelistPath);
                var missing = 0;
                var hidden = 0;
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var element in document.Root?.Elements()
                             .Where(static element => element.Name.LocalName is "game" or "folder") ?? [])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relativePath = ElementValue(element, "path");
                    if (string.IsNullOrWhiteSpace(relativePath)) continue;

                    // ES-DE hides hidden entries only when ShowHiddenGames is disabled
                    // (default: true). Mirror that setting instead of always dropping them.
                    if (!settings.ShowHiddenGames && ParseBool(ElementValue(element, "hidden")))
                    {
                        hidden++;
                        continue;
                    }

                    // ES-DE falls back to the ROM/folder name when <name> is absent (minimal
                    // or hand-edited gamelists).
                    var title = ElementValue(element, "name");
                    if (string.IsNullOrWhiteSpace(title))
                        title = DisplayNameFromPath(relativePath,
                            string.Equals(element.Name.LocalName, "folder", StringComparison.Ordinal));
                    if (string.IsNullOrWhiteSpace(title)) continue;

                    var gamePath = ResolveGamePath(relativePath, systemRomFolder, romRoots);
                    if (gamePath is null) continue;

                    // ES-DE normally skips entries whose file is missing, but a disconnected
                    // drive must not abort the import; keep the best-effort path and warn.
                    if (!File.Exists(gamePath) && !Directory.Exists(gamePath)) missing++;

                    // ES-DE merges duplicate entries for the same path; only the first one is
                    // imported so preview counts and imported history stay free of duplicates.
                    if (!seenPaths.Add(gamePath)) continue;

                    var cover = ResolveMediaPath(ElementValue(element, "image"),
                                    systemRomFolder, romRoots, configRoot)
                                ?? ResolveMediaPath(ElementValue(element, "thumbnail"),
                                    systemRomFolder, romRoots, configRoot);
                    if (cover is null)
                    {
                        var stem = Path.GetFileNameWithoutExtension(gamePath);
                        if (!string.IsNullOrWhiteSpace(stem))
                            mediaIndex.TryGetValue(stem, out cover);
                    }

                    var lastPlayed = ParseDate(ElementValue(element, "lastplayed"));

                    system.Games.Add(new FrontendImportGame
                    {
                        Title = title,
                        FilePath = gamePath,
                        IsDirectory = Directory.Exists(gamePath),
                        CoverPath = cover,
                        IsFavorite = ParseBool(ElementValue(element, "favorite")),
                        PlayCount = ParseInt(ElementValue(element, "playcount")),
                        PlayTimeSeconds = ParseLong(ElementValue(element, "playtime")),
                        LastPlayed = lastPlayed,
                        Description = ElementValue(element, "desc"),
                        Genre = ElementValue(element, "genre"),
                        Developer = ElementValue(element, "developer"),
                        Publisher = ElementValue(element, "publisher"),
                        ReleaseDate = ElementValue(element, "releasedate")
                    });
                }

                if (missing > 0)
                    warnings.Add(
                        $"{missing} ES-DE game(s) in '{systemId}' reference files that were not found on disk.");
                if (hidden > 0)
                    warnings.Add(
                        $"{hidden} hidden ES-DE game(s) in '{systemId}' were skipped (ShowHiddenGames is disabled).");
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                warnings.Add($"Could not read ES-DE gamelist '{gamelistPath}': {ex.Message}");
                continue;
            }

            if (system.Games.Count > 0) systems.Add(system);
        }

        return new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = gamelists,
            Systems = systems,
            Warnings = warnings
        };
    }

    private static (string Path, bool IsRomRoot) ResolveGamelistsDirectory(string input)
    {
        if (Directory.Exists(Path.Combine(input, "gamelists")))
            return (Path.Combine(input, "gamelists"), false);
        if (string.Equals(Path.GetFileName(input), "gamelists", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(input))
            return (input, false);

        var nested = Path.Combine(input, "ES-DE", "gamelists");
        if (Directory.Exists(nested)) return (nested, false);

        var parent = Path.GetDirectoryName(input);
        if (parent is not null && Directory.Exists(Path.Combine(parent, "gamelists")))
            return (Path.Combine(parent, "gamelists"), false);

        // Legacy ES-DE / EmulationStation layout (LegacyGamelistFileLocation): the selected
        // folder is the ROM root and every system folder contains its own gamelist.xml.
        if (HasPerSystemGamelists(input)) return (input, true);

        throw new DirectoryNotFoundException(
            "No ES-DE 'gamelists' folder was found. Select the ES-DE configuration folder or its gamelists folder.");
    }

    private static bool HasPerSystemGamelists(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path)
                .Any(static directory => File.Exists(Path.Combine(directory, "gamelist.xml")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static List<string> ResolveRomRoots(FrontendImportOptions options, string configRoot,
        string gamelistsDirectory, bool gamelistsIsRomRoot, string? configuredRomDirectory)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.RomRoot))
            roots.Add(FrontendImportPathHelper.ExpandHome(options.RomRoot));
        if (!string.IsNullOrWhiteSpace(configuredRomDirectory))
            roots.Add(FrontendImportPathHelper.ExpandHome(configuredRomDirectory));

        var parent = Path.GetDirectoryName(configRoot) ?? configRoot;

        // configRoot covers a ROM root selected through its "gamelists" folder; the gamelists
        // directory itself is only a ROM root in the legacy per-system gamelist layout.
        roots.Add(configRoot);
        if (gamelistsIsRomRoot) roots.Add(gamelistsDirectory);
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ROMs"));
        roots.Add(Path.Combine(parent, "ROMs"));
        roots.Add(Path.Combine(configRoot, "ROMs"));
        roots.Add(Path.Combine(parent, "roms"));

        return roots
            // Unresolved placeholders (e.g. %ESPATH% in es_settings.xml) cannot be
            // expanded without the ES-DE installation folder; skip them instead of
            // resolving them against the process working directory.
            .Where(static root => !string.IsNullOrWhiteSpace(root) && !root.Contains('%'))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static EsDeSettings ReadEsDeSettings(string configRoot)
    {
        var candidates = new[]
        {
            Path.Combine(configRoot, "settings", "es_settings.xml"),
            Path.Combine(configRoot, "es_settings.xml"),
            Path.Combine(configRoot, "settings.xml"),
            Path.Combine(configRoot, "ES-DE", "settings", "es_settings.xml")
        };

        foreach (var settingsPath in candidates)
        {
            if (!File.Exists(settingsPath)) continue;
            try
            {
                // ES-DE writes a flat, non-standard XML document whose settings are siblings
                // (<bool name="..."/><string name="..."/> with no single root element).
                // XDocument.Load rejects that, which silently discarded ROMDirectory and
                // MediaDirectory from every real ES-DE 3.x settings file.
                var elements = LoadSettingsElements(settingsPath);
                if (elements.Count == 0) continue;

                return new EsDeSettings(
                    FindSetting(elements, "ROMDirectory"),
                    FindSetting(elements, "MediaDirectory"),
                    FindBoolSetting(elements, "ShowHiddenGames") ?? true);
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                // Try the next candidate; the reader can still derive the default layout.
            }
        }

        return new EsDeSettings(null, null, true);
    }

    /// <summary>
    ///     Resolves the %ROMPATH% root: the explicit selection, then the ROMDirectory setting,
    ///     then ES-DE's default <c>~/ROMs</c>.
    /// </summary>
    private static string ResolvePrimaryRomRoot(FrontendImportOptions options, string? romDirectory)
    {
        if (!string.IsNullOrWhiteSpace(options.RomRoot))
            return Path.GetFullPath(FrontendImportPathHelper.ExpandHome(options.RomRoot));

        if (!string.IsNullOrWhiteSpace(romDirectory) && !romDirectory.Contains('%'))
            return Path.GetFullPath(FrontendImportPathHelper.ExpandHome(romDirectory));

        return Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ROMs"));
    }

    /// <summary>
    ///     Reads <c>custom_systems/es_systems.xml</c>, which defines user systems with their own
    ///     ROM folder (<c>&lt;path&gt;</c>) and extension list. The bundled es_systems.xml is not
    ///     part of the ES-DE data folder, so only the custom definitions are available.
    /// </summary>
    private static Dictionary<string, EsSystemDefinition> ReadCustomSystems(string configRoot,
        string romRoot)
    {
        var result = new Dictionary<string, EsSystemDefinition>(StringComparer.OrdinalIgnoreCase);
        var configPath = Path.Combine(configRoot, "custom_systems", "es_systems.xml");
        if (!File.Exists(configPath)) return result;

        try
        {
            var document = LoadXml(configPath);
            foreach (var systemElement in document.Root?.Elements()
                         .Where(static element => string.Equals(element.Name.LocalName, "system",
                             StringComparison.Ordinal)) ?? [])
            {
                var name = ElementValue(systemElement, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                var startPath = ResolveSystemStartPath(ElementValue(systemElement, "path"), romRoot);
                var extensions = ParseExtensions(ElementValue(systemElement, "extension"));
                result[name] = new EsSystemDefinition(startPath, extensions);
            }
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            // Custom system definitions are optional; the standard layout remains usable.
        }

        return result;
    }

    private static string? ResolveSystemStartPath(string? value, string romRoot)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var expanded = value.Replace("%ROMPATH%", romRoot, StringComparison.OrdinalIgnoreCase);
        expanded = FrontendImportPathHelper.ExpandHome(expanded);
        return Path.IsPathRooted(expanded) ? Path.GetFullPath(expanded) : null;
    }

    private static List<string> ParseExtensions(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];

        return value.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(static extension => extension.Trim().TrimStart('.').ToLowerInvariant())
            .Where(static extension => extension.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    ///     Reads the setting elements of an ES-DE settings file. Both the flat legacy layout
    ///     (multiple top-level elements) and the forward-compatible &lt;settings&gt; root are
    ///     accepted.
    /// </summary>
    private static List<XElement> LoadSettingsElements(string path)
    {
        var readerSettings = new XmlReaderSettings
        {
            ConformanceLevel = ConformanceLevel.Fragment,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };

        var elements = new List<XElement>();
        using var reader = XmlReader.Create(path, readerSettings);
        if (!reader.Read()) return elements;

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (XNode.ReadFrom(reader) is XElement element)
                {
                    if (string.Equals(element.Name.LocalName, "settings", StringComparison.Ordinal))
                        elements.AddRange(element.Elements());
                    else
                        elements.Add(element);
                }

                // XNode.ReadFrom leaves the reader positioned after the element.
                continue;
            }

            if (!reader.Read()) break;
        }

        return elements;
    }

    private static string? FindSetting(IReadOnlyList<XElement> elements, string settingName)
    {
        foreach (var element in elements)
        {
            var name = element.Attribute("name")?.Value;
            if (name is null || !string.Equals(name, settingName, StringComparison.OrdinalIgnoreCase))
                continue;

            var value = element.Attribute("value")?.Value ?? element.Value;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    private static bool? FindBoolSetting(IReadOnlyList<XElement> elements, string settingName)
    {
        var value = FindSetting(elements, settingName);
        if (value is null) return null;
        return bool.TryParse(value, out var parsed) ? parsed : null;
    }

    private static List<string> ResolveMediaRoots(string configRoot, string? configuredMediaDirectory)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredMediaDirectory))
            candidates.Add(FrontendImportPathHelper.ExpandHome(configuredMediaDirectory));
        candidates.Add(Path.Combine(configRoot, "downloaded_media"));
        candidates.Add(Path.Combine(configRoot, "ES-DE", "downloaded_media"));
        candidates.Add(Path.Combine(userProfile, "ES-DE", "downloaded_media"));
        candidates.Add(Path.Combine(userProfile, ".emulationstation", "downloaded_media"));

        return candidates
            .Where(static path => !string.IsNullOrWhiteSpace(path) && !path.Contains('%'))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, string> BuildMediaIndex(IReadOnlyList<string> mediaRoots,
        string systemId)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in new[]
                 {
                     "covers", "3dboxes", "miximages", "screenshots", "titlescreens", "fanart",
                     "marquees", "backcovers"
                 })
        {
            foreach (var root in mediaRoots)
            {
                var folder = Path.Combine(root, systemId, type);
                if (!Directory.Exists(folder)) continue;

                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                                 .Where(static file => IsImage(file)))
                    {
                        var stem = Path.GetFileNameWithoutExtension(file);
                        if (!string.IsNullOrWhiteSpace(stem)) index.TryAdd(stem, file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An unreadable media folder must not abort the whole import.
                }
            }
        }

        return index;
    }

    private static bool IsImage(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";
    }

    private static string? ResolveGamePath(string relativePath, string? systemRomFolder,
        IReadOnlyList<string> romRoots)
    {
        var expanded = FrontendImportPathHelper.ExpandHome(relativePath);
        if (Path.IsPathRooted(expanded)) return expanded;

        foreach (var candidate in CandidatePaths(expanded, systemRomFolder, romRoots))
            if (File.Exists(candidate) || Directory.Exists(candidate))
                return Path.GetFullPath(candidate);

        return CandidatePaths(expanded, systemRomFolder, romRoots)
            .Select(Path.GetFullPath)
            .FirstOrDefault();
    }

    private static string? ResolveMediaPath(string? relativePath, string? systemRomFolder,
        IReadOnlyList<string> romRoots, string configRoot)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var expanded = FrontendImportPathHelper.ExpandHome(relativePath);
        if (Path.IsPathRooted(expanded)) return File.Exists(expanded) ? expanded : null;

        var candidates = CandidatePaths(expanded, systemRomFolder, romRoots)
            .Concat([Path.Combine(configRoot, expanded)]);
        var found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : Path.GetFullPath(found);
    }

    private static IEnumerable<string> CandidatePaths(string relativePath, string? systemRomFolder,
        IReadOnlyList<string> romRoots)
    {
        var normalized = NormalizeRelativePath(relativePath);
        if (systemRomFolder is not null)
            yield return Path.Combine(systemRomFolder, normalized);
        foreach (var root in romRoots)
        {
            yield return Path.Combine(root, normalized);
            yield return Path.Combine(root, relativePath);
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        while (path.StartsWith("./", StringComparison.Ordinal) ||
               path.StartsWith(".\\", StringComparison.Ordinal))
            path = path[2..];
        return path.TrimStart('/', '\\');
    }

    /// <summary>
    ///     Derives the name ES-DE displays for a gamelist entry without a &lt;name&gt; element:
    ///     the ROM file stem, or the folder name for &lt;folder&gt; entries.
    /// </summary>
    private static string DisplayNameFromPath(string relativePath, bool isFolder)
    {
        var normalized = NormalizeRelativePath(relativePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/', '\\');
        if (normalized.Length == 0) return "";

        return isFolder
            ? Path.GetFileName(normalized)
            : Path.GetFileNameWithoutExtension(normalized);
    }

    private static XDocument LoadXml(string path)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };
        using var reader = XmlReader.Create(path, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static string? ElementValue(XElement parent, string name)
    {
        var value = parent.Elements()
            .FirstOrDefault(element => string.Equals(element.Name.LocalName, name,
                StringComparison.OrdinalIgnoreCase))?.Value.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static bool ParseBool(string? value)
    {
        return bool.TryParse(value, out var parsed) && parsed;
    }

    private static int ParseInt(string? value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
               parsed > 0
            ? parsed
            : 0;
    }

    private static long ParseLong(string? value)
    {
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
               parsed > 0
            ? parsed
            : 0;
    }

    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        // ES-DE uses "19700101T000000" (and occasionally "0") for "never"; both must map
        // to no last-played date instead of a 1970 history entry.
        if (value is "0" or "19700101T000000") return null;

        if (!DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var parsed))
            return null;

        return parsed.Year <= 1970 ? null : parsed;
    }

    private sealed record EsDeSettings(string? RomDirectory, string? MediaDirectory, bool ShowHiddenGames);

    private sealed record EsSystemDefinition(string? StartPath, List<string> Extensions);
}
