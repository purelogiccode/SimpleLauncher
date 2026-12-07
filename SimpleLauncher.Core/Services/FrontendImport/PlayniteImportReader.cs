using LiteDB;

namespace SimpleLauncher.Core.Services.FrontendImport;

/// <summary>
///     Reads a Playnite 10.x library. Playnite stores each collection in a LiteDB 4 file
///     under <c>%AppData%\Playnite\library</c>; this reader opens them read-only and only
///     inspects BSON values (never LiteDB's <c>_type</c> object deserialization).
/// </summary>
public sealed class PlayniteImportReader : IFrontendImportReader
{
    /// <inheritdoc />
    public FrontendImportSource Source => FrontendImportSource.Playnite;

    /// <inheritdoc />
    public Task<FrontendImportPreview> ReadAsync(FrontendImportOptions options,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Read(options, cancellationToken), cancellationToken);
    }

    private static FrontendImportPreview Read(FrontendImportOptions options,
        CancellationToken cancellationToken)
    {
        var libraryDir = ResolveLibraryDirectory(options.DataPath);
        var gamesPath = Path.Combine(libraryDir, "games.db");
        if (!File.Exists(gamesPath))
            throw new FileNotFoundException(
                "Playnite's games.db was not found. Select the Playnite data folder or its library folder.",
                gamesPath);

        var warnings = new List<string>();
        var platformNames = ReadPlatforms(Path.Combine(libraryDir, "platforms.db"), warnings);
        using var gamesDb = OpenReadOnly(gamesPath);
        var games = gamesDb.GetCollection("Game").FindAll();
        var systems = new Dictionary<string, FrontendImportSystem>(StringComparer.OrdinalIgnoreCase);
        var skippedNoRom = 0;
        var skippedNoPlatform = 0;

        foreach (var game in games)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var title = GetString(game, "Name");
            if (string.IsNullOrWhiteSpace(title)) continue;

            var platformId = GetGuids(game, "PlatformIds").FirstOrDefault();
            string? platformName = null;
            if (platformId != Guid.Empty) platformNames.TryGetValue(platformId, out platformName);
            if (string.IsNullOrWhiteSpace(platformName))
                platformName = GetString(game, "Platform");
            if (string.IsNullOrWhiteSpace(platformName))
            {
                skippedNoPlatform++;
                continue;
            }

            var romPath = ResolveRomPath(libraryDir, game);
            if (string.IsNullOrWhiteSpace(romPath))
            {
                skippedNoRom++;
                continue;
            }

            if (!systems.TryGetValue(platformName, out var system))
            {
                system = new FrontendImportSystem { SystemName = platformName };
                systems[platformName] = system;
            }

            system.Games.Add(new FrontendImportGame
            {
                Title = title,
                FilePath = romPath,
                IsDirectory = Directory.Exists(romPath),
                CoverPath = ResolveMediaPath(libraryDir, GetString(game, "CoverImage")),
                IsFavorite = GetBoolean(game, "Favorite"),
                PlayCount = ClampToInt(GetInt64(game, "PlayCount")),
                PlayTimeSeconds = GetInt64(game, "Playtime"),
                LastPlayed = GetDateTime(game, "LastActivity") ?? GetDateTime(game, "Added"),
                Description = GetString(game, "Description"),
                ReleaseDate = GetString(game, "ReleaseDate")
            });
        }

        if (skippedNoRom > 0)
        {
            warnings.Add(
                $"{skippedNoRom} Playnite game(s) without a ROM path were skipped. " +
                "PC store games are covered by Simple Launcher's store scanners.");
        }

        if (skippedNoPlatform > 0)
            warnings.Add($"{skippedNoPlatform} Playnite game(s) without a platform were skipped.");

        return new FrontendImportPreview
        {
            Source = FrontendImportSource.Playnite,
            DataPath = libraryDir,
            Systems = systems.Values.OrderBy(static system => system.SystemName,
                StringComparer.OrdinalIgnoreCase).ToList(),
            Warnings = warnings
        };
    }

    private static string ResolveLibraryDirectory(string dataPath)
    {
        if (string.IsNullOrWhiteSpace(dataPath))
            throw new ArgumentException("A Playnite data folder is required.", nameof(dataPath));

        var root = ExpandHome(dataPath.Trim());
        if (File.Exists(Path.Combine(root, "games.db"))) return root;

        var library = Path.Combine(root, "library");
        if (File.Exists(Path.Combine(library, "games.db"))) return library;

        return root;
    }

    private static Dictionary<Guid, string> ReadPlatforms(string platformsPath, List<string> warnings)
    {
        var result = new Dictionary<Guid, string>();
        if (!File.Exists(platformsPath)) return result;

        try
        {
            using var platformsDb = OpenReadOnly(platformsPath);
            foreach (var platform in platformsDb.GetCollection("Platform").FindAll())
            {
                var id = GetGuid(platform, "_id");
                var name = GetString(platform, "Name");
                if (id != Guid.Empty && !string.IsNullOrWhiteSpace(name)) result[id] = name;
            }
        }
        catch (Exception ex) when (ex is IOException or LiteException)
        {
            warnings.Add($"Could not read Playnite platforms.db: {ex.Message}");
        }

        return result;
    }

    private static LiteDatabase OpenReadOnly(string path)
    {
        try
        {
            return new LiteDatabase(new ConnectionString
            {
                Filename = path,
                Mode = LiteDB.FileMode.ReadOnly,
                CacheSize = 0
            });
        }
        catch (Exception ex) when (ex is IOException or LiteException)
        {
            throw new IOException(
                $"Playnite's library is locked ('{path}'). Close Playnite and try the import again.", ex);
        }
    }

    private static string? ResolveRomPath(string libraryDir, BsonDocument game)
    {
        var roms = GetDocuments(game, "Roms").ToList();
        if (roms.Count == 0) return null;

        var paths = roms
            .Select(static rom => GetString(rom, "Path"))
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(path => ExpandHome(path!))
            .ToList();
        if (paths.Count == 0) return null;

        // Prefer a path that actually exists; otherwise keep the first so a disconnected
        // drive still shows up in the preview with a useful warning.
        var selected = paths.FirstOrDefault(static path => File.Exists(path) || Directory.Exists(path))
                       ?? paths[0];
        if (Path.IsPathRooted(selected)) return selected;
        return ExpandHome(Path.Combine(libraryDir, selected));
    }

    private static string? ResolveMediaPath(string libraryDir, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;

        var normalized = value.Replace('\\', Path.DirectorySeparatorChar);
        var path = Path.IsPathRooted(normalized)
            ? normalized
            : Path.Combine(libraryDir, "files", normalized);
        path = ExpandHome(path);
        return File.Exists(path) ? path : null;
    }

    private static string ExpandHome(string path)
    {
        if (string.Equals(path, "~", StringComparison.Ordinal)) return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (path.StartsWith("~/", StringComparison.Ordinal) ||
            path.StartsWith("~\\", StringComparison.Ordinal))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                path[2..]);
        }

        return Path.GetFullPath(path);
    }

    private static string? GetString(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsString ? value.AsString : null;
    }

    private static bool GetBoolean(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsBoolean && value.AsBoolean;
    }

    private static long GetInt64(BsonDocument document, string name)
    {
        if (!document.TryGetValue(name, out var value)) return 0;
        if (value.IsInt64) return value.AsInt64;
        if (value.IsInt32) return value.AsInt32;
        return 0;
    }

    private static int ClampToInt(long value)
    {
        return value > int.MaxValue ? int.MaxValue : value < 0 ? 0 : (int)value;
    }

    private static DateTime? GetDateTime(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsDateTime ? value.AsDateTime : null;
    }

    private static Guid GetGuid(BsonDocument document, string name)
    {
        return document.TryGetValue(name, out var value) && value.IsGuid ? value.AsGuid : Guid.Empty;
    }

    private static IEnumerable<Guid> GetGuids(BsonDocument document, string name)
    {
        if (!document.TryGetValue(name, out var value) || !value.IsArray) yield break;

        foreach (var item in value.AsArray)
        {
            if (item.IsGuid) yield return item.AsGuid;
            else if (item.IsString && Guid.TryParse(item.AsString, out var parsed)) yield return parsed;
        }
    }

    private static IEnumerable<BsonDocument> GetDocuments(BsonDocument document, string name)
    {
        if (!document.TryGetValue(name, out var value) || !value.IsArray) yield break;

        foreach (var item in value.AsArray)
            if (item.IsDocument)
                yield return item.AsDocument;
    }
}
