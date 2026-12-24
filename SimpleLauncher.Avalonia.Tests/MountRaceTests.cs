using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Moq;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Race/failure tests for the bounded mount waits: early process exit, missing mount
///     surface/timeout diagnostics, cancellation, and process start failure. Uses real short-lived
///     child processes but no privileged mounts, keeping the tests fast and cross-platform.
/// </summary>
public sealed class MountRaceTests : IDisposable
{
    private readonly List<string> _tempDirectories = [];

    public void Dispose()
    {
        foreach (var directory in _tempDirectories)
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            catch
            {
                // best effort
            }
        }
    }

    [Fact]
    public async Task WaitForFuseMountReadyAsync_BecomesReady_ReturnsTrueBeforeTimeout()
    {
        using var child = ChildProcess.StartLongRunning();
        var mountPoint = CreateTempDirectory("sl-fuse-ready-");
        var logErrors = TestDependencies.Logger();
        var writer = Task.Run(async () =>
        {
            await Task.Delay(30);
            await File.WriteAllTextAsync(Path.Combine(mountPoint, "default.xbe"), "x");
        });

        var ready = await FuseMountHelper.WaitForFuseMountReadyAsync(mountPoint, "default.xbe",
            child.Process, "SimpleXisoDrive", "game.iso", logErrors.Object, new ConcurrentQueue<string>(),
            TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(10));
        await writer;

        Assert.True(ready);
    }

    [Fact]
    public async Task WaitForFuseMountReadyAsync_EarlyProcessExit_LogsInformationAndReturnsFalse()
    {
        using var child = ChildProcess.StartImmediateExit(7);
        var mountPoint = CreateTempDirectory("sl-fuse-exit-");
        var logErrors = TestDependencies.Logger();
        var errorOutput = new ConcurrentQueue<string>();
        errorOutput.Enqueue("boom");

        var ready = await FuseMountHelper.WaitForFuseMountReadyAsync(mountPoint, null, child.Process,
            "SimpleZipDrive", "game.zip", logErrors.Object, errorOutput,
            TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));

        Assert.False(ready);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("exited prematurely with code 7", StringComparison.Ordinal) &&
            message.Contains("boom", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task WaitForFuseMountReadyAsync_Timeout_LogsInformationAndReturnsFalse()
    {
        using var child = ChildProcess.StartLongRunning();
        var mountPoint = CreateTempDirectory("sl-fuse-timeout-");
        var logErrors = TestDependencies.Logger();

        var ready = await FuseMountHelper.WaitForFuseMountReadyAsync(mountPoint, "default.xbe", child.Process,
            "SimpleXisoDrive", "game.iso", logErrors.Object, new ConcurrentQueue<string>(),
            TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        Assert.False(ready);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("timed out after", StringComparison.Ordinal) &&
            !message.Contains("exited prematurely", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task WaitForFuseMountReadyAsync_Cancelled_ThrowsOperationCanceledException()
    {
        using var child = ChildProcess.StartLongRunning();
        var mountPoint = CreateTempDirectory("sl-fuse-cancel-");
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FuseMountHelper.WaitForFuseMountReadyAsync(mountPoint, null, child.Process, "SimpleZipDrive",
                "game.zip", TestDependencies.Logger().Object, new ConcurrentQueue<string>(),
                TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10), cts.Token));
    }

    [Fact]
    public async Task ReleaseAsync_ProcessAlreadyExited_DisposesProcessAndRemovesMountPoint()
    {
        var child = ChildProcess.StartImmediateExit(0);
        var mountPoint = CreateTempDirectory("sl-fuse-release-exit-");
        var logErrors = TestDependencies.Logger();

        await FuseMountHelper.ReleaseAsync(child.Process, mountPoint, logErrors.Object);
        child.Dispose();

        Assert.False(Directory.Exists(mountPoint));
        logErrors.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task MountXisoDrive_DisposeAsync_WhenProcessAlreadyExited_RemovesUnixMountPoint()
    {
        var child = ChildProcess.StartImmediateExit(0);
        var mountPoint = CreateTempDirectory("sl-xiso-drive-exit-");
        var mountedPath = Path.Combine(mountPoint, "default.xbe");
        var drive = new MountXisoDrive(child.Process, mountedPath, TestDependencies.Logger().Object,
            TestDependencies.Logger().Object, isUnixFuseMount: true);

        await drive.DisposeAsync();
        child.Dispose();

        Assert.False(Directory.Exists(mountPoint));
    }

    [Fact]
    public async Task MountChdDrive_DisposeAsync_WhenProcessAlreadyExited_RemovesUnixMountPoint()
    {
        var child = ChildProcess.StartImmediateExit(0);
        var mountPoint = CreateTempDirectory("sl-chd-drive-exit-");
        var drive = new MountChdDrive(child.Process, mountPoint, "", TestDependencies.Logger().Object,
            TestDependencies.Logger().Object);

        await drive.DisposeAsync();
        child.Dispose();

        Assert.False(Directory.Exists(mountPoint));
    }

    [Fact]
    public void StartFuseMountTool_ExistingNonExecutableFile_ReportsNotStartedAtInformation()
    {
        var toolPath = Path.Combine(Path.GetTempPath(), $"sl-not-a-tool-{Guid.NewGuid():N}.txt");
        File.WriteAllText(toolPath, "not executable");
        var logErrors = TestDependencies.Logger();
        try
        {
            var (process, started) = FuseMountHelper.StartFuseMountTool(toolPath, "", "Test tool",
                logErrors.Object, out var errorOutput);

            Assert.False(started);
            Assert.Null(process);
            Assert.Empty(errorOutput);
            logErrors.Verify(l => l.Information(It.Is<string>(message =>
                message.Contains("Could not start Test tool", StringComparison.Ordinal))), Times.Once);
        }
        finally
        {
            File.Delete(toolPath);
        }
    }

    [Fact]
    public async Task WaitForDriveMountAsync_PathAppears_ReturnsSuccess()
    {
        using var child = ChildProcess.StartLongRunning();
        var directory = CreateTempDirectory("sl-xiso-path-");
        var expectedPath = Path.Combine(directory, "default.xbe");
        await File.WriteAllTextAsync(expectedPath, "x");
        var mount = new MountXisoFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var result = await mount.WaitForDriveMountAsync(expectedPath, @"Z:\", child.Process, "SimpleXisoDrive",
            child.Process.Id, TestDependencies.Logger().Object, new StringBuilder(), new StringBuilder(),
            new object(), TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10));

        Assert.True(result.MountSuccessful);
        Assert.Null(result.ExitCode);
    }

    [Fact]
    public async Task WaitForDriveMountAsync_EarlyExit_ReturnsExitCodeAndDiagnostics()
    {
        using var child = ChildProcess.StartImmediateExit(7);
        var directory = CreateTempDirectory("sl-xiso-exit-");
        var missingPath = Path.Combine(directory, "missing.xbe");
        var logErrors = TestDependencies.Logger();
        var stderr = new StringBuilder("tool boom");
        var mount = new MountXisoFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var result = await mount.WaitForDriveMountAsync(missingPath, @"Z:\", child.Process, "SimpleXisoDrive",
            child.Process.Id, logErrors.Object, new StringBuilder(), stderr, new object(),
            TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));

        Assert.False(result.MountSuccessful);
        Assert.Equal(7, result.ExitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("exited prematurely with code 7", StringComparison.Ordinal) &&
            message.Contains("tool boom", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task WaitForDriveMountAsync_MissingPath_TimesOutAndLogsDiagnostics()
    {
        using var child = ChildProcess.StartLongRunning();
        var directory = CreateTempDirectory("sl-xiso-timeout-");
        var missingPath = Path.Combine(directory, "missing.xbe");
        var logErrors = TestDependencies.Logger();
        var stderr = new StringBuilder("late output");
        var mount = new MountXisoFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var result = await mount.WaitForDriveMountAsync(missingPath, @"Z:\", child.Process, "SimpleXisoDrive",
            child.Process.Id, logErrors.Object, new StringBuilder(), stderr, new object(),
            TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        Assert.False(result.MountSuccessful);
        Assert.Null(result.ExitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("Timed out waiting for the ISO to mount", StringComparison.Ordinal) &&
            message.Contains("late output", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task WaitForDriveMountAsync_Cancelled_ThrowsOperationCanceledException()
    {
        using var child = ChildProcess.StartLongRunning();
        var directory = CreateTempDirectory("sl-xiso-cancel-");
        var missingPath = Path.Combine(directory, "missing.xbe");
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(30));
        var mount = new MountXisoFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mount.WaitForDriveMountAsync(missingPath,
            @"Z:\", child.Process, "SimpleXisoDrive", child.Process.Id, TestDependencies.Logger().Object,
            new StringBuilder(), new StringBuilder(), new object(), TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(10), cts.Token));
    }

    [Fact]
    public async Task MountChd_WaitForDriveMountAndDetectAsync_Timeout_LogsInformationWithErrorOutput()
    {
        using var child = ChildProcess.StartLongRunning();
        var logErrors = TestDependencies.Logger();
        var errorOutput = new ConcurrentQueue<string>();
        errorOutput.Enqueue("chd boom");
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var (success, driveLetter, exitCode) = await mount.WaitForDriveMountAndDetectAsync(
            GetCurrentDriveLetters(), child.Process, child.Process.Id, logErrors.Object, errorOutput,
            "game.chd", TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        Assert.False(success);
        Assert.Null(driveLetter);
        Assert.Null(exitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("Timed out waiting for the CHD to mount 'game.chd'", StringComparison.Ordinal) &&
            message.Contains("chd boom", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task MountChd_WaitForDriveMountAndDetectAsync_EarlyExit_ReturnsExitCode()
    {
        using var child = ChildProcess.StartImmediateExit(7);
        var logErrors = TestDependencies.Logger();
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var (success, driveLetter, exitCode) = await mount.WaitForDriveMountAndDetectAsync(
            GetCurrentDriveLetters(), child.Process, child.Process.Id, logErrors.Object,
            new ConcurrentQueue<string>(), "game.chd", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));

        Assert.False(success);
        Assert.Null(driveLetter);
        Assert.Equal(7, exitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("exited prematurely with code 7", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task MountChd_WaitForDriveMountAndDetectAsync_Cancelled_ThrowsOperationCanceledException()
    {
        using var child = ChildProcess.StartLongRunning();
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(30));
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mount.WaitForDriveMountAndDetectAsync(
            GetCurrentDriveLetters(), child.Process, child.Process.Id, TestDependencies.Logger().Object,
            new ConcurrentQueue<string>(), "game.chd", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10),
            cts.Token));
    }

    [Fact]
    public async Task MountChd_WaitForFuseMountAndDetectAsync_Ready_ReturnsSuccess()
    {
        using var child = ChildProcess.StartLongRunning();
        var mountPoint = CreateTempDirectory("sl-chd-fuse-ready-");
        await File.WriteAllTextAsync(Path.Combine(mountPoint, "game.chd"), "x");
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var (success, exitCode) = await mount.WaitForFuseMountAndDetectAsync(mountPoint, child.Process,
            child.Process.Id, TestDependencies.Logger().Object, new ConcurrentQueue<string>(), "game.chd",
            TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10));

        Assert.True(success);
        Assert.Null(exitCode);
    }

    [Fact]
    public async Task MountChd_WaitForFuseMountAndDetectAsync_Timeout_LogsInformation()
    {
        using var child = ChildProcess.StartLongRunning();
        var mountPoint = CreateTempDirectory("sl-chd-fuse-timeout-");
        var logErrors = TestDependencies.Logger();
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var (success, exitCode) = await mount.WaitForFuseMountAndDetectAsync(mountPoint, child.Process,
            child.Process.Id, logErrors.Object, new ConcurrentQueue<string>(), "game.chd",
            TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10));

        Assert.False(success);
        Assert.Null(exitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("Timed out waiting for the CHD to mount 'game.chd'", StringComparison.Ordinal) &&
            message.Contains(mountPoint, StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task MountChd_WaitForFuseMountAndDetectAsync_EarlyExit_ReturnsExitCode()
    {
        using var child = ChildProcess.StartImmediateExit(7);
        var mountPoint = CreateTempDirectory("sl-chd-fuse-exit-");
        var logErrors = TestDependencies.Logger();
        var mount = new MountChdFiles(TestDependencies.Logger().Object, new SystemPlatformCapabilities());

        var (success, exitCode) = await mount.WaitForFuseMountAndDetectAsync(mountPoint, child.Process,
            child.Process.Id, logErrors.Object, new ConcurrentQueue<string>(), "game.chd",
            TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));

        Assert.False(success);
        Assert.Equal(7, exitCode);
        logErrors.Verify(l => l.Information(It.Is<string>(message =>
            message.Contains("exited prematurely with code 7", StringComparison.Ordinal))), Times.Once);
    }

    private string CreateTempDirectory(string prefix)
    {
        var directory = Directory.CreateTempSubdirectory(prefix).FullName;
        _tempDirectories.Add(directory);
        return directory;
    }

    private static HashSet<char> GetCurrentDriveLetters()
    {
        return Environment.GetLogicalDrives()
            .Select(static drive => char.ToUpper(drive[0], System.Globalization.CultureInfo.InvariantCulture))
            .ToHashSet();
    }

    private sealed class ChildProcess : IDisposable
    {
        private ChildProcess(ProcessStartInfo startInfo)
        {
            Process = new Process { StartInfo = startInfo };
            Assert.True(Process.Start(), $"Failed to start child process '{startInfo.FileName}'.");
        }

        public Process Process { get; }

        public static ChildProcess StartLongRunning()
        {
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 > nul")
                : new ProcessStartInfo("/bin/sh", "-c \"sleep 60\"");
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            return new ChildProcess(startInfo);
        }

        public static ChildProcess StartImmediateExit(int exitCode)
        {
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo("cmd.exe", $"/c exit {exitCode}")
                : new ProcessStartInfo("/bin/sh", $"-c \"exit {exitCode}\"");
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            var child = new ChildProcess(startInfo);
            Assert.True(child.Process.WaitForExit(5000), "Immediate-exit child process did not exit.");
            return child;
        }

        public void Dispose()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(true);
                    Process.WaitForExit(5000);
                }
            }
            catch
            {
                // best effort
            }
            finally
            {
                Process.Dispose();
            }
        }
    }
}
