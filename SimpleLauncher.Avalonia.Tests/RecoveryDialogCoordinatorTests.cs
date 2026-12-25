using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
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
    public async Task ReinstallSimpleLauncherFileCorruptedAsync_CancelWithOwner_ShutsDown()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Cancel);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.ReinstallSimpleLauncherFileCorruptedAsync(recovery.Object);

        recovery.Verify(r => r.Shutdown(), Times.Once);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task ReinstallSimpleLauncherFileCorruptedAsync_NoOwnerCancel_DoesNothing()
    {
        var dialogs = new MessageBoxLibraryService(
            new ThrowingWindowContext(), new LocalizationService());
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.ReinstallSimpleLauncherFileCorruptedAsync(recovery.Object);

        recovery.Verify(r => r.Shutdown(), Times.Never);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task SystemXmlIsCorruptedAsync_Declined_ShutsDownWithoutOpeningLog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.SystemXmlIsCorruptedAsync("C:\\Logs\\error_user.log", recovery.Object);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "systemxmliscorrupted Pleasefixitmanuallyordeleteit\n\n" +
            "Ifyouchoosetodeleteit\n\nTheapplicationwillshutdown" +
            "Wouldyouliketoopentheerroruserlog")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        recovery.Verify(r => r.Shutdown(), Times.Once);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task SystemXmlIsCorruptedAsync_AcceptedMissingLog_ReportsMissingAndShutsDown()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.SystemXmlIsCorruptedAsync(null, recovery.Object);

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.Ok &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) == "Thefileerroruserlog")), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Once);
    }

    [Fact]
    public async Task SystemXmlIsCorruptedAsync_NoWindow_DoesNotShutDown()
    {
        var dialogs = new MessageBoxLibraryService(
            new ThrowingWindowContext(), new LocalizationService());
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.SystemXmlIsCorruptedAsync(null, recovery.Object);

        recovery.Verify(r => r.Shutdown(), Times.Never);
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

    [Fact]
    public async Task HandleMissingRequiredFilesAsync_DismissedWithCancel_ShowsGuidanceAndShutsDown()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Cancel);
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.Object.HandleMissingRequiredFilesAsync(recovery.Object, "missing1");

        dialogs.Verify(d => d.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "MissingRequiredFiles")), Times.Once);
        recovery.Verify(r => r.Shutdown(), Times.Once);
        recovery.Verify(r => r.ReinstallAndShutdownAsync(), Times.Never);
    }

    [Fact]
    public async Task HandleMissingRequiredFilesAsync_NoOwner_DoesNothing()
    {
        var dialogs = new MessageBoxLibraryService(
            new ThrowingWindowContext(), new LocalizationService());
        var recovery = new Mock<IApplicationRecoveryService>();

        await dialogs.HandleMissingRequiredFilesAsync(recovery.Object, "missing1");

        recovery.Verify(r => r.Shutdown(), Times.Never);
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

    private sealed class ThrowingWindowContext : IWindowContext
    {
        public IntPtr Handle => IntPtr.Zero;

        public IDispatcherService Dispatcher => throw new NotSupportedException();

        public object PlatformWindow => throw new InvalidOperationException("No window available");

        public void Show()
        {
        }

        public void Hide()
        {
        }

        public void Activate()
        {
        }
    }
}
