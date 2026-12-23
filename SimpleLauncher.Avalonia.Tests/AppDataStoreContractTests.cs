using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.SystemConfiguration;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the <see cref="IAppDataStore" /> persistence boundary using an in-memory fake:
///     settings, favorites, and play history must round-trip through the injected store
///     without touching the real SQLite database.
/// </summary>
public class AppDataStoreContractTests
{
    private sealed class InMemoryAppDataStore : IAppDataStore
    {
        private readonly string _path = Path.Combine(
            Path.GetTempPath(), "SimpleLauncherInMemoryStore", Guid.NewGuid().ToString("N"), "settings.dat");

        public Dictionary<string, string> AppSettings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> EmulatorConfigs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Systems { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<FavoriteRecord> Favorites { get; } = [];
        public List<PlayHistoryRecord> PlayHistory { get; } = [];
        public List<SystemPlayTimeRecord> PlayTimes { get; } = [];
        public int EnsureCreatedCalls { get; private set; }
        public int SaveAppSettingsCalls { get; private set; }

        public bool IsNativeLibraryAvailable(ILogger? logger = null) => true;

        public bool IsNativeLibraryUnavailable(Exception exception) => false;

        public bool IsExpectedEnvironmentFailure(Exception exception) => false;

        public string GetDatabasePath(ILogger? logger = null) => _path;

        public bool DatabaseFileExists(string? dbPath = null) => true;

        public bool IsValidDatabase(string? dbPath = null) => true;

        public UnifiedSettingsDatabase.DatabaseFileState GetFileState(string path, out int? schemaVersion,
            out Exception? readError, ILogger? logger = null)
        {
            schemaVersion = UnifiedSettingsDatabase.CurrentSchemaVersion;
            readError = null;
            return UnifiedSettingsDatabase.DatabaseFileState.Valid;
        }

        public void EnsureCreated(string? dbPath = null, ILogger? logger = null) => EnsureCreatedCalls++;

        public void BackupDatabase(string destinationPath, string? dbPath = null)
        {
        }

        public void DeleteJournalSiblings(string path, ILogger? logger = null)
        {
        }

        public Dictionary<string, string> LoadAppSettings(string? dbPath = null) =>
            new(AppSettings, StringComparer.Ordinal);

        public void SaveAppSettings(IReadOnlyDictionary<string, string> values, string? dbPath = null)
        {
            SaveAppSettingsCalls++;
            AppSettings.Clear();
            foreach (var pair in values) AppSettings[pair.Key] = pair.Value;
        }

        public string? GetAppSetting(string key, string? dbPath = null) =>
            AppSettings.GetValueOrDefault(key);

        public void SetAppSetting(string key, string value, string? dbPath = null) =>
            AppSettings[key] = value;

        public Dictionary<string, string> LoadEmulatorConfigs(string? dbPath = null) =>
            new(EmulatorConfigs, StringComparer.OrdinalIgnoreCase);

        public void SaveEmulatorConfig(string emulatorName, string configJson, string? dbPath = null) =>
            EmulatorConfigs[emulatorName] = configJson;

        public void SaveAllEmulatorConfigs(IReadOnlyDictionary<string, string> configs, string? dbPath = null)
        {
            EmulatorConfigs.Clear();
            foreach (var pair in configs) EmulatorConfigs[pair.Key] = pair.Value;
        }

        public List<FavoriteRecord> LoadFavorites(string? dbPath = null) => [.. Favorites];

        public void SaveFavorites(IReadOnlyList<FavoriteRecord> favorites, string? dbPath = null)
        {
            Favorites.Clear();
            Favorites.AddRange(favorites);
        }

        public List<PlayHistoryRecord> LoadPlayHistory(string? dbPath = null) => [.. PlayHistory];

        public void SavePlayHistory(IReadOnlyList<PlayHistoryRecord> history, string? dbPath = null)
        {
            PlayHistory.Clear();
            PlayHistory.AddRange(history);
        }

        public Dictionary<string, string> LoadSystems(string? dbPath = null) =>
            new(Systems, StringComparer.OrdinalIgnoreCase);

        public void SaveSystem(string systemName, string configJson, string? dbPath = null) =>
            Systems[systemName] = configJson;

        public void SaveAllSystems(IReadOnlyDictionary<string, string> systems, string? dbPath = null)
        {
            Systems.Clear();
            foreach (var pair in systems) Systems[pair.Key] = pair.Value;
        }

        public void DeleteSystem(string systemName, string? dbPath = null) => Systems.Remove(systemName);

        public void RenameSystem(string oldName, string newName, string? dbPath = null)
        {
            if (Systems.Remove(oldName, out var value)) Systems[newName] = value;
        }

        public bool SystemExists(string systemName, string? dbPath = null) => Systems.ContainsKey(systemName);

        public List<SystemPlayTimeRecord> LoadSystemPlayTimes(string? dbPath = null) => [.. PlayTimes];

        public void SaveSystemPlayTimes(IReadOnlyList<SystemPlayTimeRecord> playTimes, string? dbPath = null)
        {
            PlayTimes.Clear();
            PlayTimes.AddRange(playTimes);
        }

        public void SaveAllTables(
            IReadOnlyList<FavoriteRecord> favorites,
            IReadOnlyList<PlayHistoryRecord> history,
            IReadOnlyDictionary<string, string> appSettings,
            IReadOnlyDictionary<string, string> emulatorConfigs,
            IReadOnlyList<SystemPlayTimeRecord> playTimes,
            IReadOnlyDictionary<string, string> systems,
            string? dbPath = null)
        {
            SaveFavorites(favorites);
            SavePlayHistory(history);
            SaveAppSettings(appSettings);
            SaveAllEmulatorConfigs(emulatorConfigs);
            SaveSystemPlayTimes(playTimes);
            SaveAllSystems(systems);
        }

        public void TryPreserveUnreadableDatabase(ILogger? logger = null)
        {
        }
    }

    [Fact]
    public async Task SettingsManagerService_RoundTripsThroughInjectedAppDataStore()
    {
        TestEnvironment.EnsurePortableSettings();
        var store = new InMemoryAppDataStore();
        var configuration = new ConfigurationBuilder().Build();

        using (var writer = new SettingsManagerService(
                   configuration, TestDependencies.Logger().Object,
                   TestDependencies.IdentityCredentialProtector(), TestDependencies.MessageBox().Object,
                   useUnifiedDatabase: true, appDataStore: store))
        {
            writer.GamesPerPage = 500;
            writer.ThumbnailSize = 300;
            await writer.SaveAsync();
        }

        using var reader = new SettingsManagerService(
            configuration, TestDependencies.Logger().Object,
            TestDependencies.IdentityCredentialProtector(), TestDependencies.MessageBox().Object,
            useUnifiedDatabase: true, appDataStore: store);
        reader.Load();

        Assert.Equal(500, reader.GamesPerPage);
        Assert.Equal(300, reader.ThumbnailSize);
        Assert.True(store.EnsureCreatedCalls > 0);
        Assert.True(store.SaveAppSettingsCalls > 0);
    }

    [Fact]
    public async Task FavoritesManager_RoundTripsThroughInjectedAppDataStore()
    {
        TestEnvironment.EnsurePortableSettings();
        var store = new InMemoryAppDataStore();
        store.Favorites.Add(new FavoriteRecord("mario.nes", "NES"));

        var manager = FavoritesManager.LoadFavorites(TestDependencies.Logger().Object, store);
        Assert.Single(manager.FavoriteList);
        Assert.Equal("mario.nes", manager.FavoriteList[0].FileName);

        await manager.AddFavoriteAsync("zelda.nes", "NES");

        Assert.Contains(store.Favorites, f =>
            string.Equals(f.FileName, "zelda.nes", StringComparison.Ordinal) &&
            string.Equals(f.SystemName, "NES", StringComparison.Ordinal));
        Assert.Contains(store.Favorites, f =>
            string.Equals(f.FileName, "mario.nes", StringComparison.Ordinal) &&
            string.Equals(f.SystemName, "NES", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SystemWriterAndManager_RoundTripThroughInjectedAppDataStore()
    {
        TestEnvironment.EnsurePortableSettings();
        var store = new InMemoryAppDataStore();
        var configuration = new ConfigurationBuilder().Build();
        var writer = new SystemConfigurationWriterService(
            configuration, TestDependencies.Logger().Object, useUnifiedDatabase: true, appDataStore: store);
        var config = new SystemManagerConfig
        {
            SystemName = "NES",
            SystemFolders = [Path.Combine(Path.GetTempPath(), "roms", "nes")],
            SystemImageFolder = Path.Combine(Path.GetTempPath(), "images", "NES"),
            FileFormatsToSearch = [".zip"],
            FileFormatsToLaunch = [".zip"]
        };

        await writer.SaveSystemAsync(config);
        Assert.True(store.Systems.ContainsKey("NES"));

        var manager = new SystemManagerService(configuration, appDataStore: store);
        var loaded = Assert.Single(manager.LoadSystems());
        Assert.Equal("NES", loaded.SystemName);
    }

    [Fact]
    public async Task PlayHistoryManager_RoundTripsThroughInjectedAppDataStore()
    {
        TestEnvironment.EnsurePortableSettings();
        var store = new InMemoryAppDataStore();
        store.PlayHistory.Add(new PlayHistoryRecord("mario.nes", "NES", 2, 90, "2026-01-01", "10:00:00"));

        var manager = PlayHistoryManager.LoadPlayHistory(TestDependencies.Logger().Object, store);
        Assert.Single(manager.PlayHistoryList);

        await manager.RecordPlayAsync("zelda.nes", "NES", 120);

        Assert.Contains(store.PlayHistory, r =>
            string.Equals(r.FileName, "zelda.nes", StringComparison.Ordinal) &&
            string.Equals(r.SystemName, "NES", StringComparison.Ordinal) && r.TotalPlayTime == 120);
        Assert.Contains(store.PlayHistory, r =>
            string.Equals(r.FileName, "mario.nes", StringComparison.Ordinal));
    }
}
