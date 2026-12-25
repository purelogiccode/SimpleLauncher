using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Avalonia.Services.SettingsDatabase;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.SystemConfiguration;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Bugs 71022-71040: an application-control policy blocked the native SQLite library
///     (<c>e_sqlite3</c>), so every settings/favorites/play-history/database touch threw a
///     <see cref="TypeInitializationException" /> wrapping a <see cref="DllNotFoundException" />
///     and was reported as an error on each attempt. The blocked native library is an expected
///     environment condition: it must be logged at Information level (never reach the
///     bug-report API), the unified database must be skipped for the rest of the session, and
///     settings/system configurations must still persist through the legacy XML files.
/// </summary>
public sealed class UnifiedSettingsNativeLibraryTests : IDisposable
{
    private readonly string _tempRoot =
        Path.Combine(Path.GetTempPath(), "SL_NativeLib_" + Guid.NewGuid().ToString("N"));

    private readonly string _dbPath;

    /// <summary>Creates the isolated temp folder and redirects the unified database into it.</summary>
    public UnifiedSettingsNativeLibraryTests()
    {
        Directory.CreateDirectory(_tempRoot);
        _dbPath = Path.Combine(_tempRoot, "settings.dat");
        UnifiedSettingsDatabase.DatabasePathOverride = _dbPath;
    }

    [Fact]
    public void NativeLoaderFailures_AreRecognizedThroughWrappers()
    {
        // The exact chain observed in bugs 71022-71040:
        // TypeInitializationException -> TargetInvocationException -> DllNotFoundException.
        var blocked = new TypeInitializationException(
            "Microsoft.Data.Sqlite.SqliteConnection",
            new TargetInvocationException(
                new DllNotFoundException("Unable to load DLL 'e_sqlite3' or one of its dependencies")));

        Assert.True(UnifiedSettingsDatabase.IsNativeLibraryUnavailable(blocked));
        Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(blocked));
        Assert.True(UnifiedSettingsDatabase.IsNativeLibraryUnavailable(new BadImageFormatException()));
        Assert.True(UnifiedSettingsDatabase.IsNativeLibraryUnavailable(new EntryPointNotFoundException()));
    }

    [Fact]
    public void StaticInitializerDefect_IsNotAnEnvironmentCondition()
    {
        var defect = new TypeInitializationException(
            "Microsoft.Data.Sqlite.SqliteConnection",
            new NullReferenceException("static-initializer defect"));

        Assert.False(UnifiedSettingsDatabase.IsNativeLibraryUnavailable(defect));
        Assert.False(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(defect));
    }

    [Fact]
    public void ExpectedEnvironmentFailures_IncludeLockedAndReadOnlyFiles()
    {
        Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(new IOException("locked")));
        Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(new UnauthorizedAccessException()));
        Assert.False(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(new InvalidOperationException()));
    }

    [Fact]
    public void ExpectedEnvironmentFailures_ClassifySqliteErrorsByKind()
    {
        // Locks, busy, read-only, I/O, corruption, full disk, unreadable files and auth failures
        // are expected environment conditions.
        foreach (var code in new[] { 3, 5, 6, 8, 10, 11, 13, 14, 23, 26 })
            Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(
                new SqliteException("expected environment condition", code)), $"code {code}");

        // SQL/schema defects (constraint/mismatch/range/error) are application bugs, not
        // expected environment failures, so they must stay at Error.
        foreach (var code in new[] { 1, 19, 20, 25 })
            Assert.False(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(
                new SqliteException("application defect", code)), $"code {code}");
    }

    [Fact]
    public void ExpectedEnvironmentFailures_IncludeWrappedIoFailures()
    {
        Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(
            new InvalidOperationException("wrapped", new IOException("locked"))));
        Assert.True(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(
            new InvalidOperationException("wrapped", new UnauthorizedAccessException())));
        Assert.False(UnifiedSettingsDatabase.IsExpectedEnvironmentFailure(
            new InvalidOperationException("wrapped", new NullReferenceException())));
    }

    [Fact]
    public async Task SaveAsync_WhenNativeLibraryUnavailable_WritesSettingsXmlInstead()
    {
        var settingsXmlPath = Path.Combine(_tempRoot, "settings.xml");
        SettingsManagerService.SettingsFilePathOverride = settingsXmlPath;
        UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = false;

        var sink = new CaptureSink();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();

        try
        {
            using var settings = new SettingsManagerService(
                new ConfigurationBuilder().Build(), logger,
                TestDependencies.IdentityCredentialProtector(), useUnifiedDatabase: true);

            settings.GamesPerPage = 137;
            await settings.SaveAsync();

            // The settings must still persist — through the legacy XML file, never the database.
            Assert.True(File.Exists(settingsXmlPath));
            Assert.Contains("<GamesPerPage>137</GamesPerPage>", await File.ReadAllTextAsync(settingsXmlPath));
            Assert.False(File.Exists(_dbPath));

            // No warning/error is reported: the blocked native library is an expected condition.
            Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        }
        finally
        {
            SettingsManagerService.SettingsFilePathOverride = null;
        }
    }

    [Fact]
    public async Task SaveSystemAsync_WhenNativeLibraryUnavailable_WritesSystemXmlInstead()
    {
        var systemXmlPath = Path.Combine(_tempRoot, "system.xml");
        UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = false;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["SystemXmlPath"] = systemXmlPath
            })
            .Build();

        var sink = new CaptureSink();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();

        var writer = new SystemConfigurationWriterService(configuration, logger, useUnifiedDatabase: true);
        await writer.SaveSystemAsync(new SystemManagerConfig
        {
            SystemName = "NES",
            SystemFolders = [Path.Combine(_tempRoot, "roms", "nes")],
            FileFormatsToSearch = [".zip"],
            FileFormatsToLaunch = [".zip"]
        });

        Assert.True(File.Exists(systemXmlPath));
        Assert.Contains("NES", await File.ReadAllTextAsync(systemXmlPath), StringComparison.Ordinal);
        Assert.False(File.Exists(_dbPath));
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    [Fact]
    public void LegacyMigrator_WhenNativeLibraryUnavailable_KeepsLegacyFilesAndLogsInformation()
    {
        UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = false;
        AvaloniaLegacyMigrator.ResetForTests(_dbPath);

        var legacyFolder = Path.Combine(_tempRoot, "legacy");
        Directory.CreateDirectory(legacyFolder);
        var settingsXmlPath = Path.Combine(legacyFolder, "settings.xml");
        File.WriteAllText(settingsXmlPath, "<Settings />");

        var sink = new CaptureSink();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();

        var result = AvaloniaLegacyMigrator.EnsureMigrated(
            new ConfigurationBuilder().Build(), logger,
            TestDependencies.IdentityCredentialProtector(),
            _dbPath, legacyFolder);

        Assert.Equal(MigrationStatus.Failed, result.Status);
        Assert.True(File.Exists(settingsXmlPath));
        Assert.False(File.Exists(_dbPath));
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Information && e.RenderMessage().Contains("native SQLite library", StringComparison.Ordinal));
    }

    /// <summary>Clears the process-global overrides and removes the temporary folder.</summary>
    public void Dispose()
    {
        UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = null;
        UnifiedSettingsDatabase.DatabasePathOverride = null;
        SettingsManagerService.SettingsFilePathOverride = null;

        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    /// <summary>Serilog sink that records every emitted event for level assertions.</summary>
    private sealed class CaptureSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent)
        {
            lock (Events)
            {
                Events.Add(logEvent);
            }
        }
    }
}
