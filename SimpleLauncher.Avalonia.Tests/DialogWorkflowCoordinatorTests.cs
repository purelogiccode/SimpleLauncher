using Moq;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the configuration-injection and download/extraction dialog coordinators
///     extracted from <c>MessageBoxLibraryService</c>.
/// </summary>
public class DialogWorkflowCoordinatorTests
{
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

        await dialogs.Object.DownloadedFileExtractionFailedAsync("temp-folder", TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "ExtractionFailedTitle" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "ExtractionFailedMessage\n\nOpenTempFolderQuestion")), Times.Once);
    }

    [Fact]
    public async Task DownloadFileLockedAsync_ComposesExpectedQuestion()
    {
        var dialogs = TestDependencies.MessageBox();

        await dialogs.Object.DownloadFileLockedAsync("temp-folder", TestDependencies.Logger().Object);

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "DownloadFailedTitle" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "DownloadFileLockedMessage\n\nOpenTempFolderQuestion")), Times.Once);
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
