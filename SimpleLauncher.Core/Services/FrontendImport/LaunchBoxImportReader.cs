using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SimpleLauncher.Core.Services.FrontendImport;

/// <summary>
///     Reads a LaunchBox library from <c>Data\Platforms.xml</c> and
///     <c>Data\Platforms\&lt;Platform&gt;.xml</c> (the older <c>Data\Games</c> layout is
///     also accepted), resolving relative application paths against the LaunchBox root and
///     box art from <c>Images\&lt;Platform&gt;\Box - Front</c>.
/// </summary>
public sealed class LaunchBoxImportReader : IFrontendImportReader
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd",
        "MM/dd/yyyy hh:mm:ss tt",
        "MM/dd/yyyy"
    ];

    private static readonly char[] InvalidImageNameChars = Path.GetInvalidFileNameChars()
        .Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })
        .Distinct()
        .ToArray();

    private static readonly string[] CoverImageTypes =
        ["Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front"];

    /// <inheritdoc />
    public FrontendImportSource Source => FrontendImportSource.LaunchBox;

    /// <inheritdoc />
    public Task<FrontendImportPreview> ReadAsync(FrontendImportOptions options,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Read(options, cancellationToken), cancellationToken);
    }

    private static FrontendImportPreview Read(FrontendImportOptions options,
        CancellationToken cancellationToken)
    {
        var selected = FrontendImportPathHelper.ExpandHome(options.DataPath);
        var root = ResolveLaunchBoxRoot(selected);
        var data = Path.Combine(root, "Data");
        var gamesDirectory = Directory.Exists(Path.Combine(data, "Platforms"))
            ? Path.Combine(data, "Platforms")
            : Path.Combine(data, "Games");
        if (!Directory.Exists(gamesDirectory))
            throw new DirectoryNotFoundException(
                $"LaunchBox's Data\\Platforms folder was not found under '{root}'.");

        var imagesRoot = Path.Combine(root, "Images");
        var warnings = new List<string>();
        var systems = new List<FrontendImportSystem>();

        foreach (var gamesFile in Directory.EnumerateFiles(gamesDirectory, "*.xml")
                     .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fallbackPlatform = Path.GetFileNameWithoutExtension(gamesFile);
            var fileSystems = new Dictionary<string, FrontendImportSystem>(StringComparer.OrdinalIgnoreCase);
            var coverCache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var coverIndexes = new Dictionary<string, CoverIndex>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var document = LoadXml(gamesFile);
                foreach (var game in document.Root?.Elements("Game") ?? [])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var title = ElementValue(game, "Title");
                    var applicationPath = ElementValue(game, "ApplicationPath");
                    if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(applicationPath))
                        continue;

                    var platform = ElementValue(game, "Platform") ?? fallbackPlatform;
                    if (string.IsNullOrWhiteSpace(platform)) platform = fallbackPlatform;
                    if (!fileSystems.TryGetValue(platform, out var system))
                    {
                        system = new FrontendImportSystem { SystemName = platform };
                        fileSystems[platform] = system;
                    }

                    var resolved = ResolveApplicationPath(root, applicationPath);
                    string? cover = null;
                    if (options.CopyCovers)
                    {
                        try
                        {
                            cover = FindCover(imagesRoot, platform, title, coverIndexes, coverCache);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Art is optional; never skip the game because a folder is unreadable.
                        }
                    }

                    system.Games.Add(new FrontendImportGame
                    {
                        Title = title,
                        FilePath = resolved,
                        IsDirectory = Directory.Exists(resolved),
                        CoverPath = cover,
                        IsFavorite = ParseBool(ElementValue(game, "Favorite")),
                        PlayCount = ParseInt(ElementValue(game, "PlayCount")),
                        PlayTimeSeconds = ParseLong(ElementValue(game, "PlayTime")),
                        LastPlayed = ParseDate(ElementValue(game, "LastPlayedDate") ??
                                              ElementValue(game, "LastPlayed")),
                        Description = ElementValue(game, "Notes"),
                        Genre = ElementValue(game, "Genre"),
                        Developer = ElementValue(game, "Developer"),
                        Publisher = ElementValue(game, "Publisher"),
                        ReleaseDate = ElementValue(game, "ReleaseDate")
                    });
                }
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                warnings.Add($"Could not read LaunchBox games file '{gamesFile}': {ex.Message}");
                continue;
            }

            systems.AddRange(fileSystems.Values.Where(static system => system.Games.Count > 0));
        }

        return new FrontendImportPreview
        {
            Source = FrontendImportSource.LaunchBox,
            DataPath = root,
            Systems = systems,
            Warnings = warnings
        };
    }

    private static string ResolveLaunchBoxRoot(string selected)
    {
        if (Directory.Exists(Path.Combine(selected, "Data", "Platforms")) ||
            Directory.Exists(Path.Combine(selected, "Data", "Games"))) return selected;

        var directory = new DirectoryInfo(selected);

        // LaunchBox\Data: the folder that holds Platforms/Games and Platforms.xml.
        if (directory.Parent is { } launchBoxRoot &&
            string.Equals(directory.Name, "Data", StringComparison.OrdinalIgnoreCase) &&
            (Directory.Exists(Path.Combine(selected, "Platforms")) ||
             Directory.Exists(Path.Combine(selected, "Games"))))
            return launchBoxRoot.FullName;

        // LaunchBox\Data\Platforms or LaunchBox\Data\Games: the folder users naturally
        // pick when they browse to the XML files.
        if (directory.Parent is { } dataDirectory &&
            string.Equals(dataDirectory.Name, "Data", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(directory.Name, "Platforms", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(directory.Name, "Games", StringComparison.OrdinalIgnoreCase)))
            return dataDirectory.Parent?.FullName ?? dataDirectory.FullName;

        throw new DirectoryNotFoundException(
            "No LaunchBox 'Data\\Platforms' folder was found. Select the LaunchBox root folder or its Data folder.");
    }

    private static string ResolveApplicationPath(string root, string applicationPath)
    {
        var expanded = FrontendImportPathHelper.ExpandHome(applicationPath.Trim());
        if (Path.IsPathRooted(expanded)) return expanded;

        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(root, expanded)),
            Path.GetFullPath(Path.Combine(root, "Data", expanded))
        };
        return candidates.FirstOrDefault(static path => File.Exists(path) || Directory.Exists(path)) ??
               candidates[0];
    }

    private static string? FindCover(string imagesRoot, string platform, string title,
        Dictionary<string, CoverIndex> indexes, Dictionary<string, string?> cache)
    {
        var cacheKey = platform + "\0" + title;
        if (cache.TryGetValue(cacheKey, out var cached)) return cached;

        var index = GetCoverIndex(imagesRoot, platform, indexes);
        string? result = null;
        foreach (var variant in BuildTitleVariants(title))
        {
            if (index.Exact.TryGetValue(variant, out var exact))
            {
                result = exact;
                break;
            }

            if (index.Numbered.TryGetValue(variant, out var numbered))
            {
                result = numbered;
                break;
            }
        }

        cache[cacheKey] = result;
        return result;
    }

    /// <summary>
    ///     Normalizes a title the way LaunchBox names its image files. Used as dictionary
    ///     keys, so a lookup is O(1) instead of re-enumerating the art folder per game.
    /// </summary>
    private static IEnumerable<string> BuildTitleVariants(string title)
    {
        var normalized = NormalizeImageName(title);
        var underscored = new string(title.Select(c => InvalidImageNameChars.Contains(c) ? '_' : c).ToArray()).Trim();
        var stripped = new string(title.Where(c => !InvalidImageNameChars.Contains(c)).ToArray()).Trim();
        return new[] { normalized, underscored, stripped }
            .Where(static value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Builds (once per platform) an index of normalized image names to files for the
    ///     box-front folders. Re-enumerating the whole art tree for every game made large
    ///     LaunchBox imports quadratic.
    /// </summary>
    private static CoverIndex GetCoverIndex(string imagesRoot, string platform,
        Dictionary<string, CoverIndex> indexes)
    {
        if (indexes.TryGetValue(platform, out var cached)) return cached;

        var exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var numbered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var imageType in CoverImageTypes)
        {
            foreach (var platformFolder in new[] { platform, NormalizeImageName(platform) }
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var folder = Path.Combine(imagesRoot, platformFolder, imageType);
                if (!Directory.Exists(folder)) continue;

                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                                 .Where(static file => IsImage(file))
                                 .OrderBy(static file => file, StringComparer.OrdinalIgnoreCase))
                    {
                        var key = NormalizeImageName(Path.GetFileNameWithoutExtension(file));
                        if (key.Length == 0) continue;

                        exact.TryAdd(key, file);
                        if (TryGetNumberedBase(key, out var baseKey)) numbered.TryAdd(baseKey, file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Art is optional; keep the entries indexed so far.
                }
            }
        }

        var index = new CoverIndex(exact, numbered);
        indexes[platform] = index;
        return index;
    }

    /// <summary>Splits LaunchBox's duplicate-art suffix (<c>-01</c>, <c>-02</c>) from a title.</summary>
    private static bool TryGetNumberedBase(string key, out string baseKey)
    {
        baseKey = "";
        var dash = key.LastIndexOf('-');
        if (dash <= 0 || dash == key.Length - 1) return false;

        var suffix = key[(dash + 1)..];
        if (suffix.Length > 3 || !suffix.All(char.IsDigit)) return false;

        baseKey = key[..dash];
        return true;
    }

    private static string NormalizeImageName(string value)
    {
        var chars = value.Select(c => InvalidImageNameChars.Contains(c) ? '-' : c).ToArray();
        return new string(chars).Trim();
    }

    private static bool IsImage(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";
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
            : DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed)
                ? parsed
                : null;
    }

    /// <summary>Exact and duplicate-suffixed image names for one LaunchBox platform.</summary>
    private sealed record CoverIndex(Dictionary<string, string> Exact, Dictionary<string, string> Numbered);
}
