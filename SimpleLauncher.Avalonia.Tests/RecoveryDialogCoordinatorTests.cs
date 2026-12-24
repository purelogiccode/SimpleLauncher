using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for <see cref="RecoveryDialogCoordinator" /> prompt composition and
///     reinstall/shutdown actions.
/// </summary>
public class RecoveryDialogCoordinatorTests
{
    [Fact]
    public async Task ParametersMdPrompts_ComposeExpectedMessagesAndIgnoreDecline()
    {
        var requests = new List<UserDialogRequest>();
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()))
            .Callback<UserDialogRequest>(requests.Add)
            .ReturnsAsync(MessageBoxResult.No);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.ErrorWhileLoadingParametersMdAsync(recovery.Object);
        await dialogs.Object.NoSystemInParametersMdAsync(recovery.Object);
        await dialogs.Object.FailedToLoadParametersMdAsync(recovery.Object);
        await dialogs.Object.FileParametersMdIsMissingAsync(recovery.Object);
        await dialogs.Object.FileParametersMdIsEmptyAsync(recovery.Object);

        Assert.Collection(requests,
            request => AssertQuestion(request,
                "Unexpectederrorwhileloadingparametersmd\n\nDoyouwanttoautomaticreinstallSimpleLauncher"),
            request => AssertQuestion(request,
                "Novalidsystemsfoundinthefileparametersmd\n\nDoyouwanttoautomaticreinstallSimpleLauncher"),
            request => AssertQuestion(request,
                "Unabletoloadparametersmd\n\nDoyouwanttoautomaticreinstallSimpleLauncher"),
            request => AssertQuestion(request,
                "Thefileparametersmdismissing\n\nDoyouwanttoautomaticreinstallSimpleLauncher"),
            request => AssertQuestion(request,
                "Thefileparametersmdisempty\n\nDoyouwanttoautomaticreinstallSimpleLauncher"));
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
        recovery.Verify(r => r.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ParametersMdPrompt_Accepted_TriggersReinstallAndShutdown()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.ErrorWhileLoadingParametersMdAsync(recovery.Object);

        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ReinstallSimpleLauncherFileCorruptedAsync_Declined_ShutsDownWithoutReinstall()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.ReinstallSimpleLauncherFileCorruptedAsync(recovery.Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            AssertQuestion(r,
                "SimpleLaunchercouldnotloadthefilemamedat\n\n" +
                "DoyouwanttoautomaticallyreinstallSimpleLaunchertofixit"))), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Once);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task ReinstallSimpleLauncherFileCorruptedAsync_NoOwnerCancel_DoesNothing()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Cancel);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.ReinstallSimpleLauncherFileCorruptedAsync(recovery.Object);

        recovery.Verify(r => r.Shutdown(), Times.Never);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task HandleMissingRequiredFilesAsync_Accepted_IncludesFileListAndReinstalls()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.HandleMissingRequiredFilesAsync(recovery.Object, "missing1\nmissing2");

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            AssertQuestion(r,
                "Thefollowingrequiredfilesaremissing\nmissing1\nmissing2\n\n" +
                "DoyouwanttoreinstallSimpleLauncher", "MissingRequiredFiles"))), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task HandleMissingRequiredFilesAsync_Declined_ShowsGuidanceAndShutsDown()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.HandleMissingRequiredFilesAsync(recovery.Object, "missing1");

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "MissingRequiredFiles" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "PleasereinstallSimpleLauncher\n\nTheapplicationwillshutdown")), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Once);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    private static bool AssertQuestion(UserDialogRequest request, string expectedMessage,
        string expectedTitle = "Error")
    {
        Assert.Equal(expectedTitle, request.Title.Resolve(static key => key));
        Assert.Equal(MessageBoxButton.YesNo, request.Buttons);
        Assert.Equal(MessageBoxImage.Question, request.Image);
        Assert.Equal(expectedMessage, request.ResolveMessage(static key => key));
        return true;
    }
}
