using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for <see cref="IPlatformCapabilities" /> and the mount services migrated to
///     consume it. Fake capabilities let the Windows test host exercise the Unix/unsupported mount
///     branches and prove backend selection no longer probes the operating system directly.
/// </summary>
public class SystemPlatformCapabilitiesTests
{
    [Fact]
    public void DefaultCapabilities_MatchRunningOperatingSystem()
    {
        var capabilities = new SystemPlatformCapabilities();

        Assert.Equal(OperatingSystem.IsWindows(), capabilities.IsWindows);
        Assert.Equal(OperatingSystem.IsLinux(), capabilities.IsLinux);
        Assert.Equal(OperatingSystem.IsMacOS(), capabilities.IsMacOs);
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(),
            capabilities.IsFileSystemCaseInsensitive);
        Assert.Equal(FuseValidation.IsFuseAvailable(), capabilities.SupportsFuseMounts);
        if (!OperatingSystem.IsWindows()) Assert.False(capabilities.SupportsDokanMounts);
    }

    [Fact]
    public void MountXisoFiles_BackendAvailabilityUsesCapabilities()
    {
        var capabilities = CreateCapabilities(isWindows: true, dokan: true);
        var mount = new MountXisoFiles(TestDependencies.Logger().Object, capabilities.Object);

        Assert.True(mount.IsMountBackendAvailable);

        capabilities.SetupGet(c => c.SupportsDokanMounts).Returns(false);
        capabilities.SetupGet(c => c.SupportsFuseMounts).Returns(true);
        Assert.True(mount.IsMountBackendAvailable);

        capabilities.SetupGet(c => c.SupportsFuseMounts).Returns(false);
        Assert.False(mount.IsMountBackendAvailable);
    }

    [Fact]
    public async Task MountXisoFiles_OnUnixWithoutFuse_ReportsUnsupportedPlatform()
    {
        var capabilities = CreateCapabilities(isWindows: false, fuse: false);
        var logger = TestDependencies.Logger();
        var logErrors = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var mount = new MountXisoFiles(logger.Object, capabilities.Object);

        await using var drive = await mount.MountAsync("game.iso", logErrors.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Once);
        logErrors.Verify(l => l.Information("Mounting XISO is not supported on this platform."), Times.Once);
    }

    [Fact]
    public async Task MountXisoFiles_OnWindowsWithoutDokan_ReportsMissingDriver()
    {
        var capabilities = CreateCapabilities(isWindows: true, dokan: false, fuse: false);
        var logger = TestDependencies.Logger();
        var logErrors = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var mount = new MountXisoFiles(logger.Object, capabilities.Object);

        await using var drive = await mount.MountAsync("game.iso", logErrors.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Once);
        logErrors.Verify(l => l.Information("Dokan driver not found. Cannot mount ISO."), Times.Once);
    }

    [Fact]
    public async Task MountChdFiles_OnUnixWithoutFuse_ReturnsQuietUnmountedDrive()
    {
        var capabilities = CreateCapabilities(isWindows: false, dokan: false, fuse: false);
        var logger = TestDependencies.Logger();
        var logErrors = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var mount = new MountChdFiles(logger.Object, capabilities.Object);

        await using var drive = await mount.MountAsync("game.chd", null, logErrors.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logErrors.Verify(
            l => l.Information("FUSE is not available on this system; skipping the CHDMounter mount."),
            Times.Once);
    }

    [Fact]
    public async Task XemuMountStrategy_OnUnixMountFailure_ShowsMountErrorDialog()
    {
        var capabilities = CreateCapabilities(isWindows: false, fuse: true);
        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var mountXisoFiles = new Mock<IMountXisoFiles>();
        mountXisoFiles
            .Setup(m => m.MountImageIsoAsync(It.IsAny<string>(), It.IsAny<ILogger>(),
                It.IsAny<IUserDialogService>()))
            .ReturnsAsync(new MountXisoDrive(logger.Object, logger.Object));
        var strategy = new XemuMountStrategy(logger.Object, messageBox.Object, mountXisoFiles.Object,
            capabilities.Object);

        await strategy.ExecuteAsync(CreateXboxContext("game.cso", "Xemu"), new Mock<ILauncherService>().Object);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Once);
    }

    [Fact]
    public async Task XemuMountStrategy_OnWindowsMountFailure_DoesNotDuplicateErrorDialog()
    {
        var capabilities = CreateCapabilities(isWindows: true, dokan: true);
        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var mountXisoFiles = new Mock<IMountXisoFiles>();
        mountXisoFiles
            .Setup(m => m.MountImageIsoAsync(It.IsAny<string>(), It.IsAny<ILogger>(),
                It.IsAny<IUserDialogService>()))
            .ReturnsAsync(new MountXisoDrive(logger.Object, logger.Object));
        var strategy = new XemuMountStrategy(logger.Object, messageBox.Object, mountXisoFiles.Object,
            capabilities.Object);

        await strategy.ExecuteAsync(CreateXboxContext("game.cso", "Xemu"), new Mock<ILauncherService>().Object);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
    }

    private static bool IsDokanDialog(UserDialogRequest request)
    {
        return request.ResolveMessage(static key => key).StartsWith("DokanDriverNotFound",
            StringComparison.Ordinal);
    }

    private static bool IsMountErrorDialog(UserDialogRequest request)
    {
        return request.ResolveMessage(static key => key).StartsWith("SimpleLaunchercouldnotmount",
            StringComparison.Ordinal);
    }

    private static Mock<IPlatformCapabilities> CreateCapabilities(bool isWindows, bool dokan = false,
        bool fuse = false)
    {
        var capabilities = new Mock<IPlatformCapabilities>();
        capabilities.SetupGet(c => c.IsWindows).Returns(isWindows);
        capabilities.SetupGet(c => c.IsLinux).Returns(!isWindows);
        capabilities.SetupGet(c => c.SupportsDokanMounts).Returns(dokan);
        capabilities.SetupGet(c => c.SupportsFuseMounts).Returns(fuse);
        capabilities.SetupGet(c => c.IsFileSystemCaseInsensitive).Returns(isWindows);
        return capabilities;
    }

    private static LaunchContext CreateXboxContext(string fileName, string emulatorName)
    {
        return new LaunchContext
        {
            ResolvedFilePath = Path.Combine(@"C:\xbox", fileName),
            EmulatorName = emulatorName,
            SystemName = "Microsoft Xbox",
            SystemManagerService = new SystemManagerConfig { SystemName = "Microsoft Xbox" },
            EmulatorManager = new Emulator
            {
                EmulatorName = emulatorName,
                EmulatorLocation = @"C:\Emulators\Xemu\xemu.exe",
                EmulatorParameters = "-full-screen -dvd_path"
            },
            Parameters = "-full-screen -dvd_path",
            WindowContext = new Mock<IWindowContext>().Object
        };
    }
}
