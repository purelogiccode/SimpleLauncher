using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for <see cref="MountDialogCoordinator" /> prompt composition, exit-code
///     reasons, configured Dokan links, and browser-failure feedback.
/// </summary>
public class MountDialogCoordinatorTests
{
    [Theory]
    [InlineData(null, "ThismaybeduetoDokannotbeinginstalled2")]
    [InlineData(-1073741510, "ThisDokanVersionIncompatible")]
    [InlineData(-1073741515, "Dokannotinstalled")]
    public async Task ThereWasAnErrorMountingTheFileAsync_ComposesExpectedQuestion(int? exitCode,
        string expectedReasonKey)
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.No);

        await dialogs.Object.ThereWasAnErrorMountingTheFileAsync(exitCode: exitCode);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "SimpleLaunchercouldnotmount\n\n" + expectedReasonKey +
            "\n\nDoyouwanttoopenyourbrowsertodownloadDokan")), Times.Once);
    }

    [Fact]
    public async Task ThereWasAnErrorMountingTheFileAsync_Accepted_OpensConfiguredDokanPage()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync("https://example.test/dokan")).ReturnsAsync(true);
        var configuration = TestEnvironment.ConfigurationFromJson(
            """{ "Urls": { "DokanyWebsite": "https://example.test/dokan" } }""");

        await dialogs.Object.ThereWasAnErrorMountingTheFileAsync(links.Object, configuration);

        links.Verify(l => l.TryOpenUrlAsync("https://example.test/dokan"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task ThereWasAnErrorMountingTheFileAsync_LinkFailure_LogsInformationAndShowsBrowserError()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string?>())).ReturnsAsync(false);
        var logger = TestDependencies.Logger();

        await dialogs.Object.ThereWasAnErrorMountingTheFileAsync(links.Object, configuration: null, logger: logger.Object);

        links.Verify(l => l.TryOpenUrlAsync("https://github.com/dokan-dev/dokany"), Times.Once);
        logger.Verify(l => l.Information("Could not open the Dokan website"), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) == "Anerroroccurredwhileopeningyourbrowser")), Times.Once);
    }

    [Fact]
    public async Task DokanDriverNotInstalledAsync_Declined_DoesNotOpenLink()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.No);
        var links = new Mock<IExternalLinkService>();

        await dialogs.Object.DokanDriverNotInstalledAsync(links.Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Question &&
            r.ResolveMessage(static key => key) ==
            "DokanDriverNotFound\n\nDoyouwanttoopenyourbrowsertodownloadDokan")), Times.Once);
        links.Verify(l => l.TryOpenUrlAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task DokanDriverNotInstalledAsync_Accepted_OpensDefaultWhenConfigurationMissingUrl()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .ReturnsAsync(MessageBoxResult.Yes);
        var links = new Mock<IExternalLinkService>();
        links.Setup(l => l.TryOpenUrlAsync(It.IsAny<string?>())).ReturnsAsync(true);
        var configuration = TestEnvironment.ConfigurationFromJson("{}");

        await dialogs.Object.DokanDriverNotInstalledAsync(links.Object, configuration);

        links.Verify(l => l.TryOpenUrlAsync("https://github.com/dokan-dev/dokany"), Times.Once);
    }
}
