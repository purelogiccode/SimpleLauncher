using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     A settings database that exists but cannot be read right now (antivirus/cloud-sync
///     lock, sharing violation, I/O error) must never be treated as "no settings": doing so
///     resets defaults and the next save DELETEs every AppSettings/EmulatorSettings/
///     SystemPlayTimes row (CORE-SETTINGS-01).
/// </summary>
[Collection(nameof(UsesDatabasePathOverride))]
public sealed class SettingsManagerUnreadableDatabaseTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dbPath;

    public SettingsManagerUnreadableDatabaseTests()
    {
        TestEnvironment.EnsurePortableSettings();
        _tempRoot = Path.Combine(Path.GetTempPath(), "sl-settings-unreadable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        _dbPath = Path.Combine(_tempRoot, "settings.dat");
        UnifiedSettingsDatabase.DatabasePathOverride = _dbPath;
        UnifiedSettingsDatabase.EnsureCreated(_dbPath);
    }

    [Fact]
    public async Task Load_UnreadableDatabase_DoesNotLetDefaultsSaveReplaceIt()
    {
        // FileShare.None blocks SQLite's file open on Windows (on Unix the native SQLite
        // library ignores .NET sharing flags, so this scenario cannot be simulated there).
        if (!OperatingSystem.IsWindows()) return;

        UnifiedSettingsDatabase.SetAppSetting("LoadMarker", "keep-me", _dbPath);

        var settings = new SettingsManagerService(
            new ConfigurationBuilder().Build(),
            TestDependencies.Logger().Object,
            TestDependencies.CredentialProtector().Object,
            useUnifiedDatabase: true);

        using (new FileStream(_dbPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            settings.Load();
        }

        // The session runs with defaults because the read failed, but persisting that
        // snapshot must be suppressed until a launch that can read the real data.
        await settings.SaveAsync();

        Assert.Equal("keep-me", UnifiedSettingsDatabase.GetAppSetting("LoadMarker", _dbPath));
        Assert.True(UnifiedSettingsDatabase.IsValidDatabase(_dbPath));
        Assert.Empty(Directory.GetFiles(_tempRoot, "settings.dat.corrupt.*.bak"));
    }

    public void Dispose()
    {
        UnifiedSettingsDatabase.DatabasePathOverride = null;
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
