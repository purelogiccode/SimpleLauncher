namespace SimpleLauncher.Core.Services.UnifiedSettings;

/// <summary>
///     Storage boundary for the unified application database (settings, systems, emulator
///     configurations, favorites, play history, and per-system play times). Services depend on
///     this contract instead of issuing direct SQLite calls, allowing in-memory fakes in tests
///     and future storage backends behind the same operations.
/// </summary>
public interface IAppDataStore
{
    /// <summary>
    ///     Probes (once per process) whether the native SQLite provider can be loaded.
    /// </summary>
    /// <param name="logger">Optional logger for the expected disabled-provider diagnostics.</param>
    /// <returns>True when the unified database backend is usable in this process.</returns>
    bool IsNativeLibraryAvailable(ILogger? logger = null);

    /// <summary>
    ///     Returns whether an exception is caused by the native SQLite provider being unavailable.
    /// </summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>True when the exception chain reports a native library load failure.</returns>
    bool IsNativeLibraryUnavailable(Exception exception);

    /// <summary>
    ///     Returns whether a database exception represents an expected environment condition
    ///     (locked, read-only, unreadable file, newer schema, or unavailable native library)
    ///     rather than an application defect.
    /// </summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>True when the failure should be logged at Information level.</returns>
    bool IsExpectedEnvironmentFailure(Exception exception);

    /// <summary>
    ///     Resolves the database path, honoring portable/AppData precedence.
    /// </summary>
    /// <param name="logger">Optional logger for path-probe diagnostics.</param>
    /// <returns>The resolved database file path.</returns>
    string GetDatabasePath(ILogger? logger = null);

    /// <summary>
    ///     Returns whether the database file exists on disk.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>True when the file exists.</returns>
    bool DatabaseFileExists(string? dbPath = null);

    /// <summary>
    ///     Returns whether the database file is readable and carries a supported schema.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>True when the file is a valid supported database.</returns>
    bool IsValidDatabase(string? dbPath = null);

    /// <summary>
    ///     Deletes SQLite journal sibling files (<c>-wal</c>, <c>-shm</c>, <c>-journal</c>) for
    ///     the given database path.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <param name="logger">Optional logger for cleanup diagnostics.</param>
    void DeleteJournalSiblings(string path, ILogger? logger = null);

    /// <summary>
    ///     Copies an unreadable database aside before a fallback save could overwrite it.
    /// </summary>
    /// <param name="logger">Optional logger for preservation diagnostics.</param>
    void TryPreserveUnreadableDatabase(ILogger? logger = null);

    /// <summary>
    ///     Classifies a database file without modifying it.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <param name="schemaVersion">Receives the stored schema version when readable.</param>
    /// <param name="readError">Receives the read exception for unreadable/corrupt states.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    /// <returns>The classified database file state.</returns>
    UnifiedSettingsDatabase.DatabaseFileState GetFileState(string path, out int? schemaVersion,
        out Exception? readError, ILogger? logger = null);

    /// <summary>
    ///     Creates or upgrades the schema in place, quarantining genuinely corrupt files and
    ///     refusing files created by a newer schema version.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    void EnsureCreated(string? dbPath = null, ILogger? logger = null);

    /// <summary>
    ///     Copies the database to <paramref name="destinationPath" /> using a consistent
    ///     SQLite backup (including WAL-resident transactions).
    /// </summary>
    /// <param name="destinationPath">The destination backup file path.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void BackupDatabase(string destinationPath, string? dbPath = null);

    /// <summary>
    ///     Loads application settings as a key/value dictionary.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored application settings.</returns>
    Dictionary<string, string> LoadAppSettings(string? dbPath = null);

    /// <summary>
    ///     Replaces all application settings in one transaction.
    /// </summary>
    /// <param name="values">The settings key/value pairs.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveAppSettings(IReadOnlyDictionary<string, string> values, string? dbPath = null);

    /// <summary>
    ///     Gets a single application setting value.
    /// </summary>
    /// <param name="key">The setting key.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored value, or null when absent.</returns>
    string? GetAppSetting(string key, string? dbPath = null);

    /// <summary>
    ///     Saves a single application setting value.
    /// </summary>
    /// <param name="key">The setting key.</param>
    /// <param name="value">The setting value.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SetAppSetting(string key, string value, string? dbPath = null);

    /// <summary>
    ///     Loads emulator configuration JSON blobs keyed by emulator name.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored emulator configuration map.</returns>
    Dictionary<string, string> LoadEmulatorConfigs(string? dbPath = null);

    /// <summary>
    ///     Saves one emulator configuration JSON blob.
    /// </summary>
    /// <param name="emulatorName">The emulator name/key.</param>
    /// <param name="configJson">The serialized configuration JSON.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveEmulatorConfig(string emulatorName, string configJson, string? dbPath = null);

    /// <summary>
    ///     Replaces all emulator configuration blobs in one transaction.
    /// </summary>
    /// <param name="configs">The emulator configuration map.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveAllEmulatorConfigs(IReadOnlyDictionary<string, string> configs, string? dbPath = null);

    /// <summary>
    ///     Loads favorite records.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored favorite records.</returns>
    List<FavoriteRecord> LoadFavorites(string? dbPath = null);

    /// <summary>
    ///     Replaces all favorite records in one transaction.
    /// </summary>
    /// <param name="favorites">The favorite records to persist.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveFavorites(IReadOnlyList<FavoriteRecord> favorites, string? dbPath = null);

    /// <summary>
    ///     Loads play-history records.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored play-history records.</returns>
    List<PlayHistoryRecord> LoadPlayHistory(string? dbPath = null);

    /// <summary>
    ///     Replaces all play-history records in one transaction.
    /// </summary>
    /// <param name="history">The play-history records to persist.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SavePlayHistory(IReadOnlyList<PlayHistoryRecord> history, string? dbPath = null);

    /// <summary>
    ///     Loads system configuration JSON blobs keyed by system name.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored system configuration map.</returns>
    Dictionary<string, string> LoadSystems(string? dbPath = null);

    /// <summary>
    ///     Saves one system configuration JSON blob.
    /// </summary>
    /// <param name="systemName">The system name/key.</param>
    /// <param name="configJson">The serialized configuration JSON.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveSystem(string systemName, string configJson, string? dbPath = null);

    /// <summary>
    ///     Replaces all system configuration blobs in one transaction.
    /// </summary>
    /// <param name="systems">The system configuration map.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveAllSystems(IReadOnlyDictionary<string, string> systems, string? dbPath = null);

    /// <summary>
    ///     Deletes one system configuration row.
    /// </summary>
    /// <param name="systemName">The system name/key.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void DeleteSystem(string systemName, string? dbPath = null);

    /// <summary>
    ///     Renames one system configuration row in place.
    /// </summary>
    /// <param name="oldName">The existing system name.</param>
    /// <param name="newName">The new system name.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void RenameSystem(string oldName, string newName, string? dbPath = null);

    /// <summary>
    ///     Returns whether a system configuration row exists.
    /// </summary>
    /// <param name="systemName">The system name/key.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>True when the system exists.</returns>
    bool SystemExists(string systemName, string? dbPath = null);

    /// <summary>
    ///     Loads per-system play-time records.
    /// </summary>
    /// <param name="dbPath">Optional explicit database path.</param>
    /// <returns>The stored play-time records.</returns>
    List<SystemPlayTimeRecord> LoadSystemPlayTimes(string? dbPath = null);

    /// <summary>
    ///     Replaces all per-system play-time records in one transaction.
    /// </summary>
    /// <param name="playTimes">The play-time records to persist.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveSystemPlayTimes(IReadOnlyList<SystemPlayTimeRecord> playTimes, string? dbPath = null);

    /// <summary>
    ///     Replaces all tables in a single connection and transaction.
    /// </summary>
    /// <param name="favorites">Favorite records.</param>
    /// <param name="history">Play-history records.</param>
    /// <param name="appSettings">Application settings.</param>
    /// <param name="emulatorConfigs">Emulator configuration blobs.</param>
    /// <param name="playTimes">Per-system play-time records.</param>
    /// <param name="systems">System configuration blobs.</param>
    /// <param name="dbPath">Optional explicit database path.</param>
    void SaveAllTables(
        IReadOnlyList<FavoriteRecord> favorites,
        IReadOnlyList<PlayHistoryRecord> history,
        IReadOnlyDictionary<string, string> appSettings,
        IReadOnlyDictionary<string, string> emulatorConfigs,
        IReadOnlyList<SystemPlayTimeRecord> playTimes,
        IReadOnlyDictionary<string, string> systems,
        string? dbPath = null);
}
