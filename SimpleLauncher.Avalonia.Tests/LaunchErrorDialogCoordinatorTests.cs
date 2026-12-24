using Moq;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the launch-error/log-open workflow extracted out of
///     <c>MessageBoxLibraryService</c> into <see cref="LaunchErrorDialogCoordinator" />.
/// </summary>
public class LaunchErrorDialogCoordinatorTests
{
    [Fact]
    public async Task CouldNotLaunchGameAsync_Declined_ShowsExactPromptWithoutOpeningLog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);

        await dialogs.Object.CouldNotLaunchGameAsync(MissingLogPath());

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "SimpleLaunchercouldnotlaunch\n\n" +
            "MakesuretheROMorISOyouretrying\n" +
            "IfyouaretryingtorunRetroarchensurethattheBIOS\n" +
            "Alsomakesureyouarecallingtheemulator\n\n" +
            "YoucanturnoffthiserrormessageinExpertmode\n\n" +
            "Doyouwanttoopenthefile")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task CouldNotLaunchThisGameAsync_AcceptedWithMissingLog_ReportsMissingLog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);

        await dialogs.Object.CouldNotLaunchThisGameAsync(MissingLogPath());

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(static key => key) ==
            "SimpleLaunchercouldnotlaunchthisgame\n\nDowanttoopenthefileerroruserlog")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(UserDialogRequest.Error("Thefileerroruserlogwasnotfound", "Error")),
            Times.Once);
    }

    [Fact]
    public async Task RetroArchParameterIssueAsync_Declined_DoesNotOpenLogOrShowMissingError()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);

        await dialogs.Object.RetroArchParameterIssueAsync(MissingLogPath());

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(static key => key) ==
            "RetroArchParameterIssue\n\nRetroArchParameterIssue2\n\nRetroArchParameterIssue3\n\n" +
            "RetroArchParameterIssue4\n\nDoyouwanttoopenthefileerroruserlog")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task ThereWasAnErrorLaunchingThisGameAsync_AcceptedWithMissingLog_ReportsMissingLog()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.Yes);

        await dialogs.Object.ThereWasAnErrorLaunchingThisGameAsync(MissingLogPath());

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(static key => key) ==
            "Therewasanerrorlaunchingthisgame\n\nYoucanturnoffthiserrormessageinExpertmode\n\n" +
            "Doyouwanttoopenthefile")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(UserDialogRequest.Error("Thefileerroruserlog", "Error")), Times.Once);
    }

    [Fact]
    public async Task BatchFileFailedAsync_WithNegativeExitCode_ComposesRuntimeDetailsAndExplanation()
    {
        var dialogs = TestDependencies.MessageBox();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);

        await dialogs.Object.BatchFileFailedAsync(@"C:\Games\run.bat", "boom", MissingLogPath(), -1);

        dialogs.Verify(d => d.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.Title.Resolve(static key => key) == "Error" &&
            r.Image == MessageBoxImage.Error &&
            r.ResolveMessage(static key => key) ==
            "Batchfilefailed\n\nrun.bat\n\nExit code: -1\n\nError: boom\n\n" +
            "Theprogramlaunchedbythisbatch\n\nYoucanturnoffthiserrormessageinExpertmode\n\n" +
            "Doyouwanttoopenthefile")), Times.Once);
        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    private static string MissingLogPath()
    {
        return Path.Combine(Path.GetTempPath(), "sl-missing-log-" + Guid.NewGuid().ToString("N"),
            "error_user.log");
    }
}
