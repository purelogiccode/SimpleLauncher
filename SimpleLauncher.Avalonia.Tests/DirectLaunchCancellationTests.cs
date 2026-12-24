using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.UsageStats;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Verifies direct-launch preparation rejects a cancelled token before creating a process
///     or showing dialogs.
/// </summary>
public class DirectLaunchCancellationTests
{
    [Fact]
    public async Task DirectLaunchMethods_PreCancelled_ThrowWithoutDialog()
    {
        var configuration = TestEnvironment.ConfigurationFromJson("{}");
        var logger = TestDependencies.Logger();
        var dialogs = TestDependencies.MessageBox();
        var settings = TestDependencies.Settings(configuration, dialogs);
        var systemManager = new SystemManagerService(configuration);
        var askAi = new AskAiToFixParameters(
            dialogs.Object,
            new Mock<IParameterResolverService>().Object,
            new Mock<ISystemConfigurationWriterService>().Object,
            systemManager,
            logger.Object,
            new LocalizationService());
        var service = new LauncherService(
            dialogs.Object,
            [],
            configuration,
            new Mock<IExtractionService>().Object,
            new Mock<IMountXisoFiles>().Object,
            new Mock<IMountChdFiles>().Object,
            new Mock<IMountZipFiles>().Object,
            askAi,
            settings,
            [],
            new PlayHistoryManager(),
            new Mock<Stats>(new Mock<IHttpClientFactory>().Object, configuration, logger.Object).Object,
            new Mock<GamePadController>(dialogs.Object, configuration, logger.Object).Object,
            new LocalizationService(),
            logger.Object);
        var emulator = new Emulator { EmulatorName = "Test", EmulatorLocation = "test.exe" };
        var window = new Mock<IWindowContext>().Object;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RunBatchFileAsync("game.bat", emulator, window, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.LaunchShortcutFileAsync("game.lnk", emulator, window, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.LaunchExecutableAsync("game.exe", emulator, window, cts.Token));

        dialogs.Verify(d => d.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }
}
