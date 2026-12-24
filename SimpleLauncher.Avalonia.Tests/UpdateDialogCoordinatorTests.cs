using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for <see cref="UpdateDialogCoordinator" /> composition and external-link
///     behavior.
/// </summary>
public class UpdateDialogCoordinatorTests
{
    [Fact]
    public async Task InstallUpdateManuallyAsync_Accepted_OpensConfiguredReleasesPage()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string>())).ReturnsAsync(true);
        var configuration = TestEnvironment.ConfigurationFromJson(
            """{"Urls":{"GitHubReleases":"https://example.test/releases"}}""");

        await dialogs.Object.InstallUpdateManuallyAsync(links.Object, configuration);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "Therewasanerrorinstallingorupdating\n\nWouldyouliketoberedirectedtothedownloadpage")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://example.test/releases"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task InstallUpdateManuallyAsync_LinkOpenFails_LogsInformationAndShowsBrowserFailure()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string>())).ReturnsAsync(false);
        var logger = TestDependencies.Logger();

        await dialogs.Object.InstallUpdateManuallyAsync(links.Object, TestEnvironment.ConfigurationFromJson("{}"),
            logger.Object);

        logger.Verify(l => l.Information("Error in method InstallUpdateManuallyMessageBoxAsync"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "Anerroroccurredwhileopeningthebrowser\n\nTheerrorwasreportedtothedeveloper")), Times.Once);
    }

    [Fact]
    public async Task UpdaterLaunchFailedAsync_Accepted_OpensFallbackReleasesPage()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string>())).ReturnsAsync(true);

        await dialogs.Object.UpdaterLaunchFailedAsync(links.Object, TestEnvironment.ConfigurationFromJson("{}"));

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "UpdaterLaunchFailed\n\nAccessDeniedExplanation\n\nWouldyouliketoberedirectedtothedownloadpage")),
            Times.Once);
        links.Verify(l => l.TryOpenUrlAsync("https://github.com/purelogiccode/SimpleLauncher/releases/latest/"),
            Times.Once);
    }

    [Fact]
    public async Task UpdaterLaunchFailedAsync_Declined_DoesNotOpenUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.UpdaterLaunchFailedAsync(links.Object, TestEnvironment.ConfigurationFromJson("{}"));

        links.Verify(l => l.TryOpenUrlAsync(It.IsAny<string>()), Times.Never);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }
}
