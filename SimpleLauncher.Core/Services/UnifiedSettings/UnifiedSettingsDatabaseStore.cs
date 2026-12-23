namespace SimpleLauncher.Core.Services.UnifiedSettings;

/// <summary>
///     Default <see cref="IAppDataStore" /> backed by the unified SQLite database. Delegates
///     each operation to <see cref="UnifiedSettingsDatabase" /> while preserving its
///     transaction, quarantine, schema-version, and native-library behavior.
/// </summary>
public sealed class UnifiedSettingsDatabaseStore : IAppDataStore
{
    /// <inheritdoc />
    public bool IsNativeLibraryAvailable(ILogger? logger = null) =>
        UnifiedSettingsDatabase.IsNativeLibraryAvailable(logger);

    /// <inheritdoc />
    public bool IsNativeLibraryUnavailable(Exception exception) =>
        UnifiedSettingsDatabase.IsNativeLibraryUnavailable(exception);

    /// <inheritdoc />
    public bool IsExpectedEnvironmentFailure(Exception exception) =>
        UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(exception);

    /// <inheritdoc />
    public string GetDatabasePath(ILogger? logger = null) =>
        UnifiedSettingsDatabase.GetDatabasePath(logger);

    /// <inheritdoc />
    public bool DatabaseFileExists(string? dbPath = null) =>
        UnifiedSettingsDatabase.DatabaseFileExists(dbPath);

    /// <inheritdoc />
    public bool IsValidDatabase(string? dbPath = null) =>
        UnifiedSettingsDatabase.IsValidDatabase(dbPath);

    /// <inheritdoc />
    public void DeleteJournalSiblings(string path, ILogger? logger = null) =>
        UnifiedSettingsDatabase.DeleteJournalSiblings(path, logger);

    /// <inheritdoc />
    public void TryPreserveUnreadableDatabase(ILogger? logger = null) =>
        UnifiedSettingsDatabase.TryPreserveUnreadableDatabase(logger);

    /// <inheritdoc />
    public UnifiedSettingsDatabase.DatabaseFileState GetFileState(string path, out int? schemaVersion,
        out Exception? readError, ILogger? logger = null) =>
        UnifiedSettingsDatabase.GetFileState(path, out schemaVersion, out readError, logger);

    /// <inheritdoc />
    public void EnsureCreated(string? dbPath = null, ILogger? logger = null) =>
        UnifiedSettingsDatabase.EnsureCreated(dbPath, logger);

    /// <inheritdoc />
    public void BackupDatabase(string destinationPath, string? dbPath = null) =>
        UnifiedSettingsDatabase.BackupDatabase(destinationPath, dbPath);

    /// <inheritdoc />
    public Dictionary<string, string> LoadAppSettings(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadAppSettings(dbPath);

    /// <inheritdoc />
    public void SaveAppSettings(IReadOnlyDictionary<string, string> values, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveAppSettings(values, dbPath);

    /// <inheritdoc />
    public string? GetAppSetting(string key, string? dbPath = null) =>
        UnifiedSettingsDatabase.GetAppSetting(key, dbPath);

    /// <inheritdoc />
    public void SetAppSetting(string key, string value, string? dbPath = null) =>
        UnifiedSettingsDatabase.SetAppSetting(key, value, dbPath);

    /// <inheritdoc />
    public Dictionary<string, string> LoadEmulatorConfigs(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadEmulatorConfigs(dbPath);

    /// <inheritdoc />
    public void SaveEmulatorConfig(string emulatorName, string configJson, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveEmulatorConfig(emulatorName, configJson, dbPath);

    /// <inheritdoc />
    public void SaveAllEmulatorConfigs(IReadOnlyDictionary<string, string> configs, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveAllEmulatorConfigs(configs, dbPath);

    /// <inheritdoc />
    public List<FavoriteRecord> LoadFavorites(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadFavorites(dbPath);

    /// <inheritdoc />
    public void SaveFavorites(IReadOnlyList<FavoriteRecord> favorites, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveFavorites(favorites, dbPath);

    /// <inheritdoc />
    public List<PlayHistoryRecord> LoadPlayHistory(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadPlayHistory(dbPath);

    /// <inheritdoc />
    public void SavePlayHistory(IReadOnlyList<PlayHistoryRecord> history, string? dbPath = null) =>
        UnifiedSettingsDatabase.SavePlayHistory(history, dbPath);

    /// <inheritdoc />
    public Dictionary<string, string> LoadSystems(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadSystems(dbPath);

    /// <inheritdoc />
    public void SaveSystem(string systemName, string configJson, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveSystem(systemName, configJson, dbPath);

    /// <inheritdoc />
    public void SaveAllSystems(IReadOnlyDictionary<string, string> systems, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveAllSystems(systems, dbPath);

    /// <inheritdoc />
    public void DeleteSystem(string systemName, string? dbPath = null) =>
        UnifiedSettingsDatabase.DeleteSystem(systemName, dbPath);

    /// <inheritdoc />
    public void RenameSystem(string oldName, string newName, string? dbPath = null) =>
        UnifiedSettingsDatabase.RenameSystem(oldName, newName, dbPath);

    /// <inheritdoc />
    public bool SystemExists(string systemName, string? dbPath = null) =>
        UnifiedSettingsDatabase.SystemExists(systemName, dbPath);

    /// <inheritdoc />
    public List<SystemPlayTimeRecord> LoadSystemPlayTimes(string? dbPath = null) =>
        UnifiedSettingsDatabase.LoadSystemPlayTimes(dbPath);

    /// <inheritdoc />
    public void SaveSystemPlayTimes(IReadOnlyList<SystemPlayTimeRecord> playTimes, string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveSystemPlayTimes(playTimes, dbPath);

    /// <inheritdoc />
    public void SaveAllTables(
        IReadOnlyList<FavoriteRecord> favorites,
        IReadOnlyList<PlayHistoryRecord> history,
        IReadOnlyDictionary<string, string> appSettings,
        IReadOnlyDictionary<string, string> emulatorConfigs,
        IReadOnlyList<SystemPlayTimeRecord> playTimes,
        IReadOnlyDictionary<string, string> systems,
        string? dbPath = null) =>
        UnifiedSettingsDatabase.SaveAllTables(favorites, history, appSettings, emulatorConfigs, playTimes,
            systems, dbPath);
}
