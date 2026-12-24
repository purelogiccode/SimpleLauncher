using System.IO.Compression;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the extracted-archive fallback launcher split out of
///     <see cref="MountZipFiles" />.
/// </summary>
public class ZipExtractedArchiveLauncherTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "sl-zip-extracted-launcher-" + Guid.NewGuid().ToString("N"));

    public ZipExtractedArchiveLauncherTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort cleanup
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task LaunchEbootFromExtractedArchiveAsync_LaunchesEbootAndCleansExtraction()
    {
        var zipPath = CreateZip(("PS3_GAME/USRDIR/EBOOT.BIN", "fake eboot"));
        var logger = TestDependencies.Logger().Object;
        var launcher = new Mock<ILauncherService>();
        string? launchedPath = null;
        string? displayOriginalPath = null;
        launcher.Setup(l => l.LaunchRegularEmulatorAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ISystemManager>(), It.IsAny<Emulator>(),
                It.IsAny<string>(), It.IsAny<IWindowContext>(), It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .Callback<string, string, ISystemManager, Emulator, string, IWindowContext, ILoadingState?, string?, CancellationToken>(
                (path, _, _, _, _, _, _, originalPath, _) =>
                {
                    launchedPath = path;
                    displayOriginalPath = originalPath;
                })
            .Returns(Task.CompletedTask);
        var messageBox = TestDependencies.MessageBox();
        messageBox.Setup(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);

        var extractedLauncher = new ZipExtractedArchiveLauncher(new ZipArchiveInspector(logger, new SystemPlatformCapabilities()), logger);
        await extractedLauncher.LaunchEbootFromExtractedArchiveAsync(
            zipPath, "RPCS3", new Mock<ISystemManager>().Object, new Emulator(), "-g",
            new Mock<IWindowContext>().Object, "log.txt", launcher.Object, logger, messageBox.Object);

        Assert.NotNull(launchedPath);
        Assert.EndsWith("EBOOT.BIN", launchedPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(zipPath, displayOriginalPath);
        var extractedDir = Path.GetDirectoryName(launchedPath!);
        Assert.NotNull(extractedDir);
        Assert.False(Directory.Exists(extractedDir), "The temporary extraction directory must be cleaned up.");
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunch\n\n", StringComparison.Ordinal))), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorlaunchingthisgame", StringComparison.Ordinal))), Times.Never);
    }

    [Fact]
    public async Task LaunchEbootFromExtractedArchiveAsync_MissingArchive_NotifiesUser()
    {
        var missingZip = Path.Combine(_tempRoot, "missing.zip");
        var logger = TestDependencies.Logger().Object;
        var gameLauncher = new Mock<ILauncherService>();
        var messageBox = TestDependencies.MessageBox();
        messageBox.Setup(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);

        var extractedLauncher = new ZipExtractedArchiveLauncher(new ZipArchiveInspector(logger, new SystemPlatformCapabilities()), logger);
        await extractedLauncher.LaunchEbootFromExtractedArchiveAsync(
            missingZip, "RPCS3", new Mock<ISystemManager>().Object, new Emulator(), "-g",
            new Mock<IWindowContext>().Object, "log.txt", gameLauncher.Object, logger, messageBox.Object);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunch\n\n", StringComparison.Ordinal))), Times.Once);
        gameLauncher.VerifyNoOtherCalls();
    }

    private string CreateZip(params (string Name, string Content)[] entries)
    {
        var zipPath = Path.Combine(_tempRoot, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write(content);
        }

        return zipPath;
    }
}
