using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the configuration-injection, download, and extraction dialog
///     coordinators extracted from <c>MessageBoxLibraryService</c>.
/// </summary>
public class DialogWorkflowCoordinatorTests
{
    [Fact]
    public async Task ExtractionFileLockedAsync_ComposesTroubleshootingQuestion()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.No);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.ExtractionFileLockedAsync(links.Object, "C:\\Temp\\SimpleLauncher",
            TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "Downloadedfileislocked\n\nGrantSimpleLauncheradministrative\n\n" +
            "Youcanalsotemporarilydisableyourantivirussoftware\n\n" +
            "EnsuretheSimpleLauncher\n\nOpenTempFolderQuestion")), Times.Once);
        links.Verify(l => l.TryOpenFolderAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task ExtractionFileLockedAsync_Accepted_OpensFolderWithoutError()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenFolderAsync("C:\\Temp\\SimpleLauncher")).ReturnsAsync(true);

        await dialogs.Object.ExtractionFileLockedAsync(links.Object, "C:\\Temp\\SimpleLauncher");

        links.Verify(l => l.TryOpenFolderAsync("C:\\Temp\\SimpleLauncher"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task ExtractionFileLockedAsync_FolderOpenFails_ShowsFolderError()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenFolderAsync(It.IsAny<string?>())).ReturnsAsync(false);

        await dialogs.Object.ExtractionFileLockedAsync(links.Object, "C:\\Temp\\SimpleLauncher");

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "ErrorOpeningFolderTitle" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) == "ErrorOpeningFolderMessage")), Times.Once);
    }

    [Fact]
    public async Task AzaharConfigurationPermissionErrorAsync_ComposesExpectedWarning()
    {
        var dialogs = TestDependencies.MessageBox();

        await dialogs.Object.AzaharConfigurationPermissionErrorAsync();

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "InjectionFailed" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(static key => key) ==
            "AzaharConfigPermissionError1\n\nAzaharConfigPermissionError2\n\n" +
            "AzaharConfigPermissionError3\nAzaharConfigPermissionError4\nAzaharConfigPermissionError5\n\n" +
            "AzaharConfigPermissionError6")), Times.Once);
    }

    [Fact]
    public async Task Pcsx2ConfigurationPermissionErrorAsync_ComposesExpectedWarning()
    {
        var dialogs = TestDependencies.MessageBox();

        await dialogs.Object.Pcsx2ConfigurationPermissionErrorAsync();

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "InjectionFailed" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(static key => key) ==
            "Pcsx2ConfigPermissionError1\n\nPcsx2ConfigPermissionError2\n\n" +
            "Pcsx2ConfigPermissionError3\nPcsx2ConfigPermissionError4\nPcsx2ConfigPermissionError5\n\n" +
            "Pcsx2ConfigPermissionError6")), Times.Once);
    }

    [Fact]
    public async Task ExtractionFailedAsync_ComposesExpectedError()
    {
        var dialogs = TestDependencies.MessageBox();

        await dialogs.Object.ExtractionFailedAsync();

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "Extractionfailed\n\nEnsurethefileisnotcorrupted\nEnsureyouhaveenoughspaceintheHDD\n" +
            "GrantSimpleLauncheradministrative\nEnsuretheSimpleLauncherfolder\n" +
            "Temporarilydisableyourantivirus")), Times.Once);
    }

    [Fact]
    public async Task DownloadedFileExtractionFailedAsync_ComposesExpectedQuestion()
    {
        var dialogs = TestDependencies.MessageBox();
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.DownloadedFileExtractionFailedAsync(links.Object, "temp-folder",
            TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "ExtractionFailedTitle" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "ExtractionFailedMessage\n\nOpenTempFolderQuestion")), Times.Once);
        links.Verify(l => l.TryOpenFolderAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task DownloadedFileExtractionFailedAsync_Yes_OpensTempFolder()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenFolderAsync("temp-folder")).ReturnsAsync(true);

        await dialogs.Object.DownloadedFileExtractionFailedAsync(links.Object, "temp-folder");

        links.Verify(l => l.TryOpenFolderAsync("temp-folder"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task DownloadFileLockedAsync_ComposesExpectedQuestion()
    {
        var dialogs = TestDependencies.MessageBox();
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.DownloadFileLockedAsync(links.Object, "temp-folder", TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "DownloadFailedTitle" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "DownloadFileLockedMessage\n\nOpenTempFolderQuestion")), Times.Once);
        links.Verify(l => l.TryOpenFolderAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task DownloadFileLockedAsync_YesOpenFails_ShowsFolderError()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenFolderAsync("temp-folder")).ReturnsAsync(false);

        await dialogs.Object.DownloadFileLockedAsync(links.Object, "temp-folder");

        links.Verify(l => l.TryOpenFolderAsync("temp-folder"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "ErrorOpeningFolderTitle")), Times.Once);
    }

    [Fact]
    public async Task ImagePackDownloadErrorAsync_ComposesExpectedError()
    {
        var dialogs = TestDependencies.MessageBox();

        await dialogs.Object.ImagePackDownloadErrorAsync(new EasyModeSystemConfig { SystemName = "PlayStation" },
            TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "Erroropeningthedownloadlink\n\nTheerrorwasreportedtothedeveloper")), Times.Once);
    }
}
