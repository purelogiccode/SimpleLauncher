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
        var gamelists = ResolveGamelistsDirectory(input);
        var configRoot = Path.GetDirectoryName(gamelists) ?? input;
        var settings = ReadEsDeSettings(configRoot);
        var romRoots = ResolveRomRoots(options, configRoot, settings.RomDirectory);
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
            var systemRomFolder = romRoots
                .Select(root => Path.Combine(root, systemId))
                .FirstOrDefault(Directory.Exists);
            var system = new FrontendImportSystem { SystemName = systemId };
            if (systemRomFolder is not null) system.RomFolders.Add(systemRomFolder);
            var mediaIndex = BuildMediaIndex(mediaRoots, systemId);

            try
            {
                var document = LoadXml(gamelistPath);
                var unresolved = 0;
                foreach (var element in document.Root?.Elements()
                             .Where(static element => element.Name.LocalName is "game" or "folder") ?? [])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var title = ElementValue(element, "name");
                    var relativePath = ElementValue(element, "path");
                    if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(relativePath)) continue;

                    var gamePath = ResolveGamePath(relativePath, systemRomFolder, romRoots);
                    if (gamePath is null)
                    {
                        unresolved++;
                        continue;
                    }

                    var cover = ResolveMediaPath(ElementValue(element, "image") ??
                                                 ElementValue(element, "thumbnail"),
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

                if (unresolved > 0)
                    warnings.Add($"{unresolved} ES-DE game(s) in '{systemId}' have paths outside the ROM folder.");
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

    private static string ResolveGamelistsDirectory(string input)
    {
        if (Directory.Exists(Path.Combine(input, "gamelists")))
            return Path.Combine(input, "gamelists");
        if (string.Equals(Path.GetFileName(input), "gamelists", StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(input))
            return input;

        var nested = Path.Combine(input, "ES-DE", "gamelists");
        if (Directory.Exists(nested)) return nested;

        var parent = Path.GetDirectoryName(input);
        if (parent is not null && Directory.Exists(Path.Combine(parent, "gamelists")))
            return Path.Combine(parent, "gamelists");

        throw new DirectoryNotFoundException(
            "No ES-DE 'gamelists' folder was found. Select the ES-DE configuration folder or its gamelists folder.");
    }

    private static List<string> ResolveRomRoots(FrontendImportOptions options, string configRoot,
        string? configuredRomDirectory)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.RomRoot))
            roots.Add(FrontendImportPathHelper.ExpandHome(options.RomRoot));
        if (!string.IsNullOrWhiteSpace(configuredRomDirectory))
            roots.Add(FrontendImportPathHelper.ExpandHome(configuredRomDirectory));

        var parent = Path.GetDirectoryName(configRoot) ?? configRoot;
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ROMs"));
        roots.Add(Path.Combine(parent, "ROMs"));
        roots.Add(Path.Combine(configRoot, "ROMs"));
        roots.Add(Path.Combine(parent, "roms"));

        return roots
            .Where(static root => !string.IsNullOrWhiteSpace(root))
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
                var document = LoadXml(settingsPath);
                var root = document.Root;
                if (root is null) continue;

                return new EsDeSettings(FindSetting(root, "ROMDirectory"),
                    FindSetting(root, "MediaDirectory"));
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                // Try the next candidate; the reader can still derive the default layout.
            }
        }

        return new EsDeSettings(null, null);
    }

    private static string? FindSetting(XElement root, string settingName)
    {
        foreach (var element in root.Elements())
        {
            var name = element.Attribute("name")?.Value;
            if (name is not null && string.Equals(name, settingName, StringComparison.OrdinalIgnoreCase))
            {
                var value = element.Attribute("value")?.Value ?? element.Value;
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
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
            .Where(static path => !string.IsNullOrWhiteSpace(path))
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
        return DateTime.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed
            : null;
    }

    private sealed record EsDeSettings(string? RomDirectory, string? MediaDirectory);
}
