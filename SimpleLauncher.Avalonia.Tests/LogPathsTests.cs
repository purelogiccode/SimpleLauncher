using SimpleLauncher.Diagnostics;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the log-path resolution used by the diagnostics dialogs: base path guarding
///     against traversal and selection of the newest RollingInterval file.
/// </summary>
public sealed class LogPathsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-logpaths-" + Guid.NewGuid().ToString("N"));

    public LogPathsTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveLogFilePath_BlankName_UsesTheDefaultLogFileName(string? configured)
    {
        var path = LogPaths.ResolveLogFilePath(configured);

        Assert.Equal(Path.Combine(AppDataPaths.SimpleLauncherDataFolder, "error_user.log"), path);
    }

    [Fact]
    public void ResolveLogFilePath_CustomName_IsKeptInsideTheDataFolder()
    {
        var path = LogPaths.ResolveLogFilePath("simplelauncher.log");

        Assert.Equal(Path.Combine(AppDataPaths.SimpleLauncherDataFolder, "simplelauncher.log"), path);
    }

    [Theory]
    [InlineData("../escape.log", "escape.log")]
    [InlineData("../../escape.log", "escape.log")]
    [InlineData("/tmp/absolute.log", "absolute.log")]
    [InlineData("subdir/nested.log", "nested.log")]
    [InlineData("  spaced.log  ", "spaced.log")]
    public void ResolveLogFilePath_StripsDirectoryComponents(string configured, string expectedName)
    {
        var path = LogPaths.ResolveLogFilePath(configured);

        Assert.Equal(Path.Combine(AppDataPaths.SimpleLauncherDataFolder, expectedName), path);
    }

    [Fact]
    public void ResolveActualLogFile_NullPreferred_ReturnsEmpty()
    {
        Assert.Equal("", LogPaths.ResolveActualLogFile(null));
    }

    [Fact]
    public void ResolveActualLogFile_MissingDirectory_ReturnsThePreferredPath()
    {
        var preferred = Path.Combine(_tempRoot, "missing", "error_user.log");

        Assert.Equal(preferred, LogPaths.ResolveActualLogFile(preferred));
    }

    [Fact]
    public void ResolveActualLogFile_NoFiles_ReturnsThePreferredPath()
    {
        var preferred = Path.Combine(_tempRoot, "error_user.log");

        Assert.Equal(preferred, LogPaths.ResolveActualLogFile(preferred));
    }

    [Fact]
    public void ResolveActualLogFile_OnlyBaseFile_ReturnsTheBaseFile()
    {
        var preferred = Path.Combine(_tempRoot, "error_user.log");
        File.WriteAllText(preferred, "base");

        Assert.Equal(preferred, LogPaths.ResolveActualLogFile(preferred));
    }

    [Fact]
    public void ResolveActualLogFile_PrefersTheRollingFileEvenWhenTheBaseFileIsNewer()
    {
        var preferred = Path.Combine(_tempRoot, "error_user.log");
        var rolling = Path.Combine(_tempRoot, "error_user20260101.log");
        File.WriteAllText(preferred, "base");
        File.WriteAllText(rolling, "rolling");
        File.SetLastWriteTimeUtc(preferred, new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(rolling, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(rolling, LogPaths.ResolveActualLogFile(preferred));
    }

    [Fact]
    public void ResolveActualLogFile_MultipleRollingFiles_ReturnsTheMostRecentlyWritten()
    {
        var preferred = Path.Combine(_tempRoot, "error_user.log");
        var older = Path.Combine(_tempRoot, "error_user20251231.log");
        var newer = Path.Combine(_tempRoot, "error_user20260101.log");
        File.WriteAllText(older, "older");
        File.WriteAllText(newer, "newer");
        File.SetLastWriteTimeUtc(older, new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newer, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(newer, LogPaths.ResolveActualLogFile(preferred));
    }

    [Fact]
    public void ResolveActualLogFile_IgnoresFilesWithOtherExtensions()
    {
        var preferred = Path.Combine(_tempRoot, "error_user.log");
        var unrelated = Path.Combine(_tempRoot, "error_user20260101.txt");
        File.WriteAllText(unrelated, "not a log");

        Assert.Equal(preferred, LogPaths.ResolveActualLogFile(preferred));
    }
}
