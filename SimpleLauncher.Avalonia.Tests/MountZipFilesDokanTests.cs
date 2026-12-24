using System.IO.Compression;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Fast tests for the shared MountZipFiles validation and Dokan pre-flight paths used by all
///     three ZIP launch flows.
/// </summary>
public class MountZipFilesDokanTests
{
    [Theory]
    [InlineData("eboot")]
    [InlineData("nested")]
    [InlineData("scummvm")]
    public async Task WindowsMount_WhenDokanMissing_ShowsDokanDialogWithoutLaunch(string mode)
    {
        var zipPath = CreateZip("game.iso");
        try
        {
            var logger = TestDependencies.Logger();
            var logErrors = TestDependencies.Logger();
            var dialogs = TestDependencies.MessageBox();
            var launcher = new Mock<ILauncherService>();
            var mount = new MountZipFiles(TestEnvironment.ConfigurationFromJson("{}"), logger.Object,
                CreateCapabilities(supportsDokan: false).Object);
            var systemManager = new Mock<ISystemManager>().Object;
            var emulator = new Emulator { EmulatorName = "RPCS3" };
            var window = new Mock<IWindowContext>().Object;

            switch (mode)
            {
                case "eboot":
                    await mount.MountZipFileAndLoadEbootBinAsync(zipPath, "PlayStation 3", "RPCS3",
                        systemManager, emulator, string.Empty, window, "error_user.log", launcher.Object,
                        logErrors.Object, dialogs.Object);
                    break;
                case "nested":
                    await mount.MountZipFileAndSearchForFileToLoadAsync(zipPath, "Xbox 360 XBLA", "Xenia",
                        systemManager, emulator, string.Empty, window, "error_user.log", launcher.Object,
                        logErrors.Object, dialogs.Object);
                    break;
                default:
                    await mount.MountZipFileAndLoadWithScummVmAsync(zipPath, "ScummVM", "ScummVM",
                        systemManager, emulator, string.Empty, "error_user.log", logErrors.Object,
                        dialogs.Object, launcher.Object);
                    break;
            }

            dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
                r.ResolveMessage(static key => key).StartsWith("DokanDriverNotFound",
                    StringComparison.Ordinal))), Times.Once);
            launcher.Verify(l => l.LaunchRegularEmulatorAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ISystemManager>(), It.IsAny<Emulator>(),
                It.IsAny<string>(), It.IsAny<IWindowContext>(), It.IsAny<ILoadingState?>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    [Theory]
    [InlineData("eboot")]
    [InlineData("nested")]
    [InlineData("scummvm")]
    public async Task WindowsMount_WhenArchivePathTraversalDetected_ReportsFailureWithoutLaunch(string mode)
    {
        var zipPath = CreateZip("../evil.exe");
        try
        {
            var logger = TestDependencies.Logger();
            var logErrors = TestDependencies.Logger();
            var dialogs = TestDependencies.MessageBox();
            var launcher = new Mock<ILauncherService>();
            var mount = new MountZipFiles(TestEnvironment.ConfigurationFromJson("{}"), logger.Object,
                CreateCapabilities(supportsDokan: true).Object);
            var systemManager = new Mock<ISystemManager>().Object;
            var emulator = new Emulator { EmulatorName = "RPCS3" };
            var window = new Mock<IWindowContext>().Object;

            switch (mode)
            {
                case "eboot":
                    await mount.MountZipFileAndLoadEbootBinAsync(zipPath, "PlayStation 3", "RPCS3",
                        systemManager, emulator, string.Empty, window, "error_user.log", launcher.Object,
                        logErrors.Object, dialogs.Object);
                    break;
                case "nested":
                    await mount.MountZipFileAndSearchForFileToLoadAsync(zipPath, "Xbox 360 XBLA", "Xenia",
                        systemManager, emulator, string.Empty, window, "error_user.log", launcher.Object,
                        logErrors.Object, dialogs.Object);
                    break;
                default:
                    await mount.MountZipFileAndLoadWithScummVmAsync(zipPath, "ScummVM", "ScummVM",
                        systemManager, emulator, string.Empty, "error_user.log", logErrors.Object,
                        dialogs.Object, launcher.Object);
                    break;
            }

            dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
                r.ResolveMessage(static key => key).StartsWith("SimpleLaunchercouldnotlaunch",
                    StringComparison.Ordinal))), Times.Once);
            launcher.Verify(l => l.LaunchRegularEmulatorAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ISystemManager>(), It.IsAny<Emulator>(),
                It.IsAny<string>(), It.IsAny<IWindowContext>(), It.IsAny<ILoadingState?>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    private static string CreateZip(string entryName)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"sl-mountzip-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(tempFile, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write("content");
        return tempFile;
    }

    private static Mock<IPlatformCapabilities> CreateCapabilities(bool supportsDokan)
    {
        var capabilities = new Mock<IPlatformCapabilities>();
        capabilities.SetupGet(c => c.IsWindows).Returns(true);
        capabilities.SetupGet(c => c.IsLinux).Returns(false);
        capabilities.SetupGet(c => c.IsMacOs).Returns(false);
        capabilities.SetupGet(c => c.SupportsDokanMounts).Returns(supportsDokan);
        capabilities.SetupGet(c => c.SupportsFuseMounts).Returns(false);
        capabilities.SetupGet(c => c.IsFileSystemCaseInsensitive).Returns(true);
        return capabilities;
    }
}
