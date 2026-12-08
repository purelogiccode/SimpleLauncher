using SimpleLauncher.Core.Services.GameLauncher.MountFiles;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the cross-platform parts of the FUSE mount helper: mount-point creation,
///     readiness detection and cleanup. Actual FUSE sessions require Linux and are not
///     started here.
/// </summary>
public sealed class FuseMountHelperTests : IDisposable
{
    private readonly List<string> _mountPoints = [];
    private readonly ILogger _logger = TestDependencies.Logger().Object;

    public void Dispose()
    {
        foreach (var mountPoint in _mountPoints)
        {
            try
            {
                if (Directory.Exists(mountPoint)) Directory.Delete(mountPoint);
            }
            catch
            {
                // best effort
            }
        }
    }

    [Fact]
    public void CreateMountPoint_CreatesAUniqueEmptyDirectory()
    {
        var first = FuseMountHelper.CreateMountPoint("simplezip-");
        var second = FuseMountHelper.CreateMountPoint("simplezip-");
        _mountPoints.Add(first);
        _mountPoints.Add(second);

        Assert.True(Directory.Exists(first));
        Assert.True(Directory.Exists(second));
        Assert.False(string.Equals(first, second, StringComparison.Ordinal));
        Assert.StartsWith("simplezip-", Path.GetFileName(first), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(first));
    }

    [Fact]
    public void CreateMountPoint_UsesThePerUserTempFolder()
    {
        var mountPoint = FuseMountHelper.CreateMountPoint("xiso-");
        _mountPoints.Add(mountPoint);

        Assert.StartsWith(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "SimpleLauncher")),
            Path.GetFullPath(mountPoint), StringComparison.Ordinal);
    }

    [Fact]
    public void IsFuseMountReady_EmptyDirectory_IsNotReady()
    {
        var mountPoint = FuseMountHelper.CreateMountPoint("ready-");
        _mountPoints.Add(mountPoint);

        Assert.False(FuseMountHelper.IsFuseMountReady(mountPoint));
    }

    [Fact]
    public void IsFuseMountReady_NonEmptyDirectory_IsReady()
    {
        var mountPoint = FuseMountHelper.CreateMountPoint("ready-");
        _mountPoints.Add(mountPoint);
        File.WriteAllText(Path.Combine(mountPoint, "any.bin"), "x");

        Assert.True(FuseMountHelper.IsFuseMountReady(mountPoint));
    }

    [Fact]
    public void IsFuseMountReady_ExpectedEntry_RequiresThatEntry()
    {
        var mountPoint = FuseMountHelper.CreateMountPoint("ready-");
        _mountPoints.Add(mountPoint);
        File.WriteAllText(Path.Combine(mountPoint, "other.bin"), "x");

        Assert.False(FuseMountHelper.IsFuseMountReady(mountPoint, "default.xbe"));

        File.WriteAllText(Path.Combine(mountPoint, "default.xbe"), "x");
        Assert.True(FuseMountHelper.IsFuseMountReady(mountPoint, "default.xbe"));
    }

    [Fact]
    public void IsFuseMountReady_MissingDirectory_IsNotReady()
    {
        Assert.False(FuseMountHelper.IsFuseMountReady(
            Path.Combine(Path.GetTempPath(), "sl-missing-" + Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public async Task ReleaseAsync_WithoutProcess_RemovesTheMountPoint()
    {
        var mountPoint = FuseMountHelper.CreateMountPoint("release-");
        _mountPoints.Add(mountPoint);

        await FuseMountHelper.ReleaseAsync(null, mountPoint, _logger);

        Assert.False(Directory.Exists(mountPoint));
    }

    [Fact]
    public void StartFuseMountTool_MissingTool_ReportsNotStarted()
    {
        var missingTool = Path.Combine(Path.GetTempPath(), "sl-missing-tool-" + Guid.NewGuid().ToString("N"));

        var (process, started) = FuseMountHelper.StartFuseMountTool(missingTool, "", "Test tool", _logger,
            out var errorOutput);

        Assert.False(started);
        Assert.Null(process);
        Assert.Empty(errorOutput);
    }
}
