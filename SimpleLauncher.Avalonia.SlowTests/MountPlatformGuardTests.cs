using Moq;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.SlowTests;

/// <summary>
///     LB-14 regression tests: on Linux/macOS the mount services must stay quiet (Information
///     level, no message boxes, no missing-tool Warning/bug-report noise) for the tools that are
///     not shipped or not usable there. MountChdFiles additionally falls back to the managed
///     CHDSharp conversion on Linux when the CHDMounter/FUSE mount is unavailable. On Linux with
///     FUSE available, MountXisoFiles attempts the bundled SimpleXisoDrive FUSE mount and reports
///     failures at Information level only (callers fall back or show the dialog themselves).
/// </summary>
public class MountPlatformGuardTests
{
    [Fact]
    public async Task MountChdFiles_OnUnix_SkipsMountWithoutWarningOrMessageBoxes()
    {
        if (OperatingSystem.IsWindows()) return;

        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();

        var mount = new MountChdFiles(logger.Object, new SystemPlatformCapabilities());
        await using var drive = await mount.MountAsync("game.chd", null, logger.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Information(It.IsAny<string>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task MountXisoFiles_OnUnix_ReportsPlatformSupportInsteadOfMissingTool()
    {
        if (OperatingSystem.IsWindows()) return;

        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();

        var mount = new MountXisoFiles(logger.Object, new SystemPlatformCapabilities());
        await using var drive = await mount.MountAsync("game.iso", logger.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);

        if (FuseValidation.IsFuseAvailable())
        {
            // FUSE available: the service attempts the bundled SimpleXisoDrive mount; the bogus
            // relative path must fail quietly so callers can fall back / report it themselves.
            logger.Verify(l => l.Information(It.IsAny<string>()), Times.AtLeastOnce);
            messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Never);
            messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
            return;
        }

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
        logger.Verify(l => l.Information("Mounting XISO is not supported on this platform."), Times.Once);
    }

    [Fact]
    public async Task MountXisoFiles_MountImageIsoAsync_OnUnix_ReportsPlatformSupportInsteadOfMissingTool()
    {
        if (OperatingSystem.IsWindows()) return;

        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();

        var mount = new MountXisoFiles(logger.Object, new SystemPlatformCapabilities());
        await using var drive = await mount.MountImageIsoAsync("game.cso", logger.Object, messageBox.Object);

        Assert.False(drive.IsMounted);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);

        if (FuseValidation.IsFuseAvailable())
        {
            logger.Verify(l => l.Information(It.IsAny<string>()), Times.AtLeastOnce);
            messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Never);
            messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
            return;
        }

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsDokanDialog(r))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => IsMountErrorDialog(r))), Times.Never);
        logger.Verify(l => l.Information("Mounting XISO is not supported on this platform."), Times.Once);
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
}
