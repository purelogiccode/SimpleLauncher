using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Core.Services.RetroAchievements;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for bugs #70628, #70638, #70674, #70677, #70702 and #70707: packaged
///     installs never read the <c>RetroAchievements.dat</c> that ships inside their bundle, and
///     the resulting empty database was logged at Warning, so every affected launch filed a
///     bug report.
/// </summary>
public class RetroAchievementsManagerReportingTests
{
    /// <summary>
    ///     An AppImage/Flatpak/macOS .app install must read the database shipped inside the
    ///     read-only bundle instead of the never-seeded per-user copy.
    /// </summary>
    [Fact]
    public void ReadOnlyInstall_PrefersTheBundledDatabase()
    {
        var workRoot = Path.Combine(Path.GetTempPath(), $"RA_paths_{Guid.NewGuid():N}");
        var applicationDirectory = Path.Combine(workRoot, "app");
        var userDataPath = Path.Combine(workRoot, "user-data", "RetroAchievements.dat");
        var bundledPath = Path.Combine(applicationDirectory, "RetroAchievements.dat");
        Directory.CreateDirectory(applicationDirectory);
        File.WriteAllBytes(bundledPath, [0x01]);
        try
        {
            Assert.Equal(bundledPath,
                RetroAchievementsManager.ResolveDatFilePath(applicationDirectory, userDataPath, true));
        }
        finally
        {
            if (Directory.Exists(workRoot)) Directory.Delete(workRoot, true);
        }
    }

    /// <summary>
    ///     When the bundle does not carry the database, the per-user location remains the
    ///     fallback so a manually supplied file keeps working.
    /// </summary>
    [Fact]
    public void ReadOnlyInstall_WithoutBundledDatabase_FallsBackToUserData()
    {
        var applicationDirectory = Path.Combine(Path.GetTempPath(), $"RA_empty_{Guid.NewGuid():N}");
        var userDataPath = Path.Combine(Path.GetTempPath(), $"RA_user_{Guid.NewGuid():N}.dat");
        Directory.CreateDirectory(applicationDirectory);
        try
        {
            Assert.Equal(userDataPath,
                RetroAchievementsManager.ResolveDatFilePath(applicationDirectory, userDataPath, true));
        }
        finally
        {
            if (Directory.Exists(applicationDirectory)) Directory.Delete(applicationDirectory, true);
        }
    }

    /// <summary>
    ///     Portable installs keep the <see cref="SimpleLauncher.Core.Services.DataFileLocation" />
    ///     decision (including a newer per-user copy), so the bundled preference is limited to
    ///     read-only installs.
    /// </summary>
    [Fact]
    public void PortableInstall_KeepsTheUserDataLocation()
    {
        var applicationDirectory = Path.Combine(Path.GetTempPath(), $"RA_app_{Guid.NewGuid():N}");
        var userDataPath = Path.Combine(Path.GetTempPath(), $"RA_user_{Guid.NewGuid():N}.dat");

        Assert.Equal(userDataPath,
            RetroAchievementsManager.ResolveDatFilePath(applicationDirectory, userDataPath, false));
    }

    /// <summary>
    ///     A newer per-user database (manually updated) must win over an older bundled copy.
    /// </summary>
    [Fact]
    public void ReadOnlyInstall_NewerUserDatabase_Wins()
    {
        var workRoot = Path.Combine(Path.GetTempPath(), $"RA_paths_{Guid.NewGuid():N}");
        var applicationDirectory = Path.Combine(workRoot, "app");
        var userDataPath = Path.Combine(workRoot, "user-data", "RetroAchievements.dat");
        var bundledPath = Path.Combine(applicationDirectory, "RetroAchievements.dat");
        Directory.CreateDirectory(applicationDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(userDataPath)!);
        File.WriteAllBytes(bundledPath, [0x01]);
        File.WriteAllBytes(userDataPath, [0x01, 0x02]);
        File.SetLastWriteTimeUtc(bundledPath, DateTime.UtcNow.AddDays(-1));
        File.SetLastWriteTimeUtc(userDataPath, DateTime.UtcNow);
        try
        {
            Assert.Equal(userDataPath,
                RetroAchievementsManager.ResolveDatFilePath(applicationDirectory, userDataPath, true));
        }
        finally
        {
            if (Directory.Exists(workRoot)) Directory.Delete(workRoot, true);
        }
    }

    /// <summary>
    ///     An empty bundled database must not hide a valid per-user copy.
    /// </summary>
    [Fact]
    public void ReadOnlyInstall_EmptyBundledDatabase_FallsBackToUserData()
    {
        var workRoot = Path.Combine(Path.GetTempPath(), $"RA_paths_{Guid.NewGuid():N}");
        var applicationDirectory = Path.Combine(workRoot, "app");
        var userDataPath = Path.Combine(workRoot, "user-data", "RetroAchievements.dat");
        var bundledPath = Path.Combine(applicationDirectory, "RetroAchievements.dat");
        Directory.CreateDirectory(applicationDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(userDataPath)!);
        File.WriteAllBytes(bundledPath, []);
        File.WriteAllBytes(userDataPath, [0x01]);
        File.SetLastWriteTimeUtc(bundledPath, DateTime.UtcNow);
        File.SetLastWriteTimeUtc(userDataPath, DateTime.UtcNow.AddDays(-1));
        try
        {
            Assert.Equal(userDataPath,
                RetroAchievementsManager.ResolveDatFilePath(applicationDirectory, userDataPath, true));
        }
        finally
        {
            if (Directory.Exists(workRoot)) Directory.Delete(workRoot, true);
        }
    }

    /// <summary>
    ///     A missing data file must be reported at Information only, never Warning/Error.
    /// </summary>
    [Fact]
    public void MissingDatFile_IsLoggedAtInformation_NotAsBug()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var missingPath = Path.Combine(Path.GetTempPath(), $"RA_missing_{Guid.NewGuid():N}.dat");
        Assert.False(File.Exists(missingPath));

        var manager = RetroAchievementsManager.LoadRetroAchievement(logger, logger, missingPath);

        Assert.Empty(manager.AllGames);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information &&
                                                 e.RenderMessage().Contains(
                                                     "RetroAchievements.dat is missing or empty",
                                                     StringComparison.Ordinal));
    }

    /// <summary>
    ///     An empty data file is equivalent to a missing one and must stay out of the
    ///     bug-report sink as well.
    /// </summary>
    [Fact]
    public void EmptyDatFile_IsLoggedAtInformation_NotAsBug()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var emptyPath = Path.Combine(Path.GetTempPath(), $"RA_empty_{Guid.NewGuid():N}.dat");
        File.WriteAllBytes(emptyPath, []);
        try
        {
            var manager = RetroAchievementsManager.LoadRetroAchievement(logger, logger, emptyPath);

            Assert.Empty(manager.AllGames);
            Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
            Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information &&
                                                     e.RenderMessage().Contains(
                                                         "RetroAchievements.dat is missing or empty",
                                                         StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(emptyPath)) File.Delete(emptyPath);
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
