using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.GameLauncher.Strategies;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Cancellation contract tests for launch preparation: mount services reject a
///     pre-cancelled token before touching processes or dialogs, and launch strategies forward
///     the context token into mount calls.
/// </summary>
public class MountCancellationTests
{
    [Fact]
    public async Task MountChdFiles_PreCancelled_ThrowsWithoutDialog()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var mount = new MountChdFiles(logger.Object, CreateCapabilities().Object);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountAsync("game.chd", null, logger.Object, dialogs.Object, cts.Token));

        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task MountXisoFiles_PreCancelled_ThrowsWithoutDialog()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var mount = new MountXisoFiles(logger.Object, CreateCapabilities().Object);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountAsync("game.iso", logger.Object, dialogs.Object, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountImageIsoAsync("game.cso", logger.Object, dialogs.Object, cts.Token));

        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task MountIsoFiles_PreCancelled_ThrowsWithoutDialog()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var mount = new MountIsoFiles(logger.Object);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mount.MountIsoFileAsync(
            "game.iso", "PlayStation 2", "PCSX2", new Mock<ISystemManager>().Object,
            new Emulator { EmulatorName = "PCSX2" }, string.Empty, new Mock<IWindowContext>().Object,
            "error_user.log", new Mock<ILauncherService>().Object, logger.Object, dialogs.Object, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.WaitForDirectoryToExistAsync("game-drive", 10000, 200, logger.Object, cts.Token));

        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task MountZipFiles_PreCancelled_ThrowsWithoutDialog()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var configuration = TestEnvironment.ConfigurationFromJson("{}");
        var mount = new MountZipFiles(configuration, logger.Object, CreateCapabilities().Object);
        var systemManager = new Mock<ISystemManager>().Object;
        var emulator = new Emulator { EmulatorName = "RPCS3" };
        var launcher = new Mock<ILauncherService>().Object;
        var window = new Mock<IWindowContext>().Object;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountZipFileAndLoadEbootBinAsync("game.zip", "PlayStation 3", "RPCS3", systemManager,
                emulator, string.Empty, window, "error_user.log", launcher, logger.Object, dialogs.Object,
                cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountZipFileAndSearchForFileToLoadAsync("game.zip", "Xbox 360 XBLA", "Xenia", systemManager,
                emulator, string.Empty, window, "error_user.log", launcher, logger.Object, dialogs.Object,
                cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mount.MountZipFileAndLoadWithScummVmAsync("game.zip", "ScummVM", "ScummVM", systemManager,
                emulator, string.Empty, "error_user.log", logger.Object, dialogs.Object, launcher,
                cts.Token));

        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task XisoMountStrategy_ForwardsContextTokenToMount()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var mount = new Mock<IMountXisoFiles>();
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        mount.Setup(m => m.MountAsync("game.iso", logger.Object, dialogs.Object, token))
            .ReturnsAsync(new MountXisoDrive(logger.Object, logger.Object));
        var strategy = new XisoMountStrategy(logger.Object, dialogs.Object, mount.Object,
            CreateCapabilities().Object);
        var context = new LaunchContext
        {
            ResolvedFilePath = "game.iso",
            EmulatorName = "Cxbx-Reloaded",
            CancellationToken = token
        };

        await strategy.ExecuteAsync(context, new Mock<ILauncherService>().Object);

        mount.Verify(m => m.MountAsync("game.iso", logger.Object, dialogs.Object, token), Times.Once);
    }

    [Fact]
    public async Task XemuMountStrategy_ForwardsContextTokenToMount()
    {
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var mount = new Mock<IMountXisoFiles>();
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        mount.Setup(m => m.MountImageIsoAsync("game.cso", logger.Object, dialogs.Object, token))
            .ReturnsAsync(new MountXisoDrive(logger.Object, logger.Object));
        var strategy = new XemuMountStrategy(logger.Object, dialogs.Object, mount.Object,
            CreateCapabilities().Object);
        var context = new LaunchContext
        {
            ResolvedFilePath = "game.cso",
            EmulatorName = "Xemu",
            CancellationToken = token
        };

        await strategy.ExecuteAsync(context, new Mock<ILauncherService>().Object);

        mount.Verify(m => m.MountImageIsoAsync("game.cso", logger.Object, dialogs.Object, token), Times.Once);
    }

    private static Mock<IPlatformCapabilities> CreateCapabilities()
    {
        var capabilities = new Mock<IPlatformCapabilities>();
        capabilities.SetupGet(c => c.IsWindows).Returns(true);
        capabilities.SetupGet(c => c.IsLinux).Returns(false);
        capabilities.SetupGet(c => c.IsMacOs).Returns(false);
        capabilities.SetupGet(c => c.SupportsDokanMounts).Returns(true);
        capabilities.SetupGet(c => c.SupportsFuseMounts).Returns(false);
        capabilities.SetupGet(c => c.IsFileSystemCaseInsensitive).Returns(true);
        return capabilities;
    }
}
