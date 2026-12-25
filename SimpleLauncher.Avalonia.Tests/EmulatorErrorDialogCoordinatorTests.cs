using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for <see cref="EmulatorErrorDialogCoordinator" /> and the download-error
///     link prompts in <see cref="DownloadDialogCoordinator" />.
/// </summary>
public class EmulatorErrorDialogCoordinatorTests
{
    [Fact]
    public async Task GeolithCompressedFilesWarning_UserAccepts_OpensWikiUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.GeolithCompressedFilesWarningAsync(links.Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(static key => key) ==
            "GeolithLibretroDllDoesNotSupportZIP1\n\nGeolithLibretroDllDoesNotSupportZIP2\n\n" +
            "GeolithLibretroDllDoesNotSupportZIP3\n\nGeolithLibretroDllDoesNotSupportZIP4")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://wiki.terraonion.com/index.php/Neobuilder_Guide"),
            Times.Once);
    }

    [Fact]
    public async Task GeolithCompressedFilesWarning_LinkOpenFails_LogsInformationAndShowsFailureDialog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string>())).ReturnsAsync(false);
        var logger = TestDependencies.Logger();

        await dialogs.Object.GeolithCompressedFilesWarningAsync(links.Object, logger.Object);

        logger.Verify(l => l.Information("Could not open browser"), Times.Once);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.ResolveMessage(static key => key) ==
            "Couldnotopenbrowser https://wiki.terraonion.com/index.php/Neobuilder_Guide")),
            Times.Once);
    }

    [Fact]
    public async Task MameRomSetError_UserAccepts_OpensConfiguredPleasureDomeUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        var configuration = TestEnvironment.ConfigurationFromJson(
            """{"Urls":{"PleasureDomeWebsite":"https://example.test/pleasuredome"}}""");

        await dialogs.Object.MameRomSetErrorAsync(links.Object, configuration);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "ROMFilesNotFound" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(static key => key) ==
            "MameRomSetError1\n\nMameRomSetError2x\n\nMameRomSetError3\n\nMameRomSetError4")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://example.test/pleasuredome"), Times.Once);
    }

    [Fact]
    public async Task MameUnknownSystemError_UserDeclines_DoesNotOpenUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.MameUnknownSystemErrorAsync(links.Object,
            TestEnvironment.ConfigurationFromJson("{}"));

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "UnknownSystemError" &&
            r.ResolveMessage(static key => key) ==
            "MameUnknownSystemError1\n\nMameUnknownSystemError2\n\nMameUnknownSystemError3\n\n" +
            "MameUnknownSystemError4\n\nMameUnknownSystemError5")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task MameUnableToLoadImage_UserAccepts_OpensFallbackPleasureDomeUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.MameUnableToLoadImageAsync(links.Object, TestEnvironment.ConfigurationFromJson("{}"));

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "UnableToLoadImage" &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(static key => key) ==
            "MameUnableToLoadImageError1\n\nMameUnableToLoadImageError2\n\nMameUnableToLoadImageError3\n\n" +
            "MameUnableToLoadImageError4\n\nMameUnableToLoadImageError5")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://pleasuredome.github.io/pleasuredome/index.html"),
            Times.Once);
    }

    [Fact]
    public async Task EmulatorDownloadError_UserAccepts_OpensEmulatorDownloadLink()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        var system = CreateSystem("https://example.test/emulator.zip", "https://example.test/core.zip");

        await dialogs.Object.EmulatorDownloadErrorAsync(links.Object, system);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) == "Downloaderror\n\nWouldyouliketoberedirected")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://example.test/emulator.zip"), Times.Once);
    }

    [Fact]
    public async Task CoreDownloadError_UserAcceptsAndLinkFails_LogsInformationAndShowsFailureDialog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string>())).ReturnsAsync(false);
        var logger = TestDependencies.Logger();
        var system = CreateSystem("https://example.test/emulator.zip", "https://example.test/core.zip");

        await dialogs.Object.CoreDownloadErrorAsync(links.Object, system, logger.Object);

        links.Verify(l => l.TryOpenUrlAsync("https://example.test/core.zip"), Times.Once);
        logger.Verify(l => l.Information("Error opening the core download link"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(
            UserDialogRequest.Error("SimpleLaunchercouldnotopenthedownloadlink", "Error")), Times.Once);
    }

    private static EasyModeSystemConfig CreateSystem(string emulatorLink, string coreLink)
    {
        return new EasyModeSystemConfig
        {
            SystemName = "Test System",
            Emulators = new EmulatorsConfig
            {
                Emulator = new EmulatorConfig
                {
                    EmulatorDownloadLink = emulatorLink,
                    CoreDownloadLink = coreLink
                }
            }
        };
    }
}
