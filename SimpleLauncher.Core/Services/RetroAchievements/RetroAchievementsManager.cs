using MessagePack;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.RetroAchievements;

/// <summary>
///     Manages the local RetroAchievements game database, providing hash-to-game lookups loaded from a MessagePack file.
/// </summary>
[MessagePackObject]
public class RetroAchievementsManager
{
    private static readonly DataFileLocation FileLocation = new("RetroAchievements.dat");

    private Dictionary<string, RaGameInfo> _hashToGameInfoLookup = null!;
    private ILogger _logger = null!;

    /// <summary>
    ///     Gets or sets the complete list of RetroAchievements game info entries.
    /// </summary>
    [Key(0)]
    public IList<RaGameInfo> AllGames { get; set; } = [];

    private static string DatFilePath => ResolveDatFilePath(
        AppContext.BaseDirectory,
        FileLocation.FilePath,
        PackagingEnvironment.HasReadOnlyInstall);

    /// <summary>
    ///     Resolves the database path. The database is a read-only resource that ships inside
    ///     the application bundle, but <see cref="DataFileLocation" /> redirects every packaged
    ///     install (AppImage, Flatpak, macOS <c>.app</c>) to the per-user data folder, where
    ///     this file is never copied. Prefer the bundled copy on those installs and keep the
    ///     per-user path as the fallback (bugs #70628, #70638, #70674, #70677, #70702, #70707).
    /// </summary>
    /// <param name="applicationDirectory">The directory that contains the application binaries.</param>
    /// <param name="userDataFilePath">The per-user data file path resolved by <see cref="DataFileLocation" />.</param>
    /// <param name="preferBundledResource">Whether the install runs from a read-only package.</param>
    /// <returns>The full path of the database to load.</returns>
    internal static string ResolveDatFilePath(string applicationDirectory, string userDataFilePath,
        bool preferBundledResource)
    {
        if (!preferBundledResource) return userDataFilePath;

        var bundledPath = Path.Combine(applicationDirectory, "RetroAchievements.dat");
        if (!File.Exists(bundledPath)) return userDataFilePath;
        if (!File.Exists(userDataFilePath)) return bundledPath;

        // A manually updated per-user database is newer than the read-only bundle resource;
        // keep it usable instead of silently falling back to an older shipped copy. An empty
        // bundled file (truncated package) never wins over a populated user file.
        var bundled = new FileInfo(bundledPath);
        var userData = new FileInfo(userDataFilePath);
        if (bundled.Length == 0 && userData.Length > 0) return userDataFilePath;
        return userData.LastWriteTimeUtc > bundled.LastWriteTimeUtc ? userDataFilePath : bundledPath;
    }

    /// <summary>
    ///     Loads the RetroAchievements game database from the MessagePack .dat file.
    /// </summary>
    /// <param name="logErrors">Logger for expected environment/load failures.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="filePath">Optional override path (tests); null uses the shared app data file.</param>
    public static RetroAchievementsManager LoadRetroAchievement(ILogger logErrors, ILogger logger,
        string? filePath = null)
    {
        var datFilePath = string.IsNullOrWhiteSpace(filePath) ? DatFilePath : filePath;
        var manager = new RetroAchievementsManager { _logger = logger };
        if (File.Exists(datFilePath))
        {
            try
            {
                var bytes = File.ReadAllBytes(datFilePath);
                if (bytes.Length > 0)
                {
                    // The root object in the .dat file is a List<RaGameInfo>,
                    // so we deserialize that directly and wrap it in our manager.
                    // A nil root (version skew) deserializes to null — fall back to empty (CORE-24).
                    manager.AllGames =
                        MessagePackSerializer.Deserialize<List<RaGameInfo>>(bytes) ?? [];
                }
            }
            catch (Exception ex)
            {
                // Notify developer
                const string contextMessage =
                    "Error loading RetroAchievements.dat. The file might be corrupted or invalid. A new empty file will be created.";
                logErrors.Error(ex, contextMessage);

                logger.Debug($"[RA Manager] Failed to load RetroAchievements.dat: {ex.Message}");
            }
        }

        // Populate the hash lookup dictionary after loading AllGames
        manager.PopulateHashLookup();

        // If the file doesn't exist, is empty, or fails to load, log it for debugging
        if (manager.AllGames.Count == 0)
        {
            // Expected first-run/environment condition (the data file has not been
            // downloaded yet): Information keeps it out of the bug-report sink.
            const string contextMessage = "RetroAchievements.dat is missing or empty. Starting with an empty database.";
            logErrors.Information(contextMessage);

            logger.Debug("[RA Manager] Starting with empty RetroAchievements database");
        }

        return manager;
    }

    /// <summary>
    ///     Populates the internal dictionary for fast hash-to-gameinfo lookups.
    /// </summary>
    private void PopulateHashLookup()
    {
        _hashToGameInfoLookup = new Dictionary<string, RaGameInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in AllGames ?? [])
        {
            // Entries from a skewed .dat version may be null or carry a null hash list (CORE-24).
            if (game?.Hashes == null) continue;

            foreach (var hash in game.Hashes)
            {
                if (string.IsNullOrEmpty(hash)) continue;

                // Add the hash to the dictionary. If a hash maps to multiple games,
                // we'll just take the first one encountered. This is a simplification.
                // RetroAchievements API usually handles this by returning the primary game.
                _hashToGameInfoLookup.TryAdd(hash, game);
            }
        }

        _logger.Debug($"[RA Manager] Populated hash lookup with {_hashToGameInfoLookup.Count} entries.");
    }

    /// <summary>
    ///     Retrieves RaGameInfo by a given hash from the in-memory lookup.
    /// </summary>
    /// <param name="hash">The hash to look up.</param>
    /// <returns>The matching RaGameInfo, or null if not found.</returns>
    public RaGameInfo? GetGameInfoByHash(string hash)
    {
        if (string.IsNullOrEmpty(hash)) return null;

        _hashToGameInfoLookup ??=
            new Dictionary<string, RaGameInfo>(StringComparer.OrdinalIgnoreCase); // Ensure initialized
        _hashToGameInfoLookup.TryGetValue(hash, out var gameInfo);
        return gameInfo;
    }
}