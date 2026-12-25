using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SimpleLauncher.Avalonia.Composition;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.ContextMenus;
using SimpleLauncher.Avalonia.Services.TakeScreenshot;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     LB-04 regression tests: taking a screenshot is a Windows-only feature (the Win32 capture
///     code only exists in the net11.0-windows target). In the portable net11.0 build the handler
///     must return quietly with an Information log instead of creating an empty images folder
///     and showing the misleading "error was reported to the developer" dialog.
/// </summary>
public class TakeScreenshotPlatformTests
{
    [Fact]
    public async Task TakeScreenshot_OutsideWindows_LogsInformationWithoutDialogs()
    {
        var logger = TestDependencies.Logger();
        var messageBox = TestDependencies.MessageBox();
        var configuration = TestEnvironment.ConfigurationFromJson("{}");

        var screenshotService = new UnsupportedSelectedWindowScreenshotService(logger.Object);
        var functions = new AvaloniaContextMenuFunctions(
            logger.Object,
            messageBox.Object,
            TestDependencies.PlaySound(TestDependencies.Settings(configuration)),
            new Mock<IMameDataService>().Object,
            configuration,
            new Mock<IFindCoverImageService>().Object,
            new LocalizationService(),
            screenshotService);

        // In the non-Windows build the guard returns before the context is dereferenced.
        await functions.TakeScreenshotOfSelectedWindowAsync(null!);

        logger.Verify(
            l => l.Information(It.Is<string>(s => s.Contains("only supported on Windows", StringComparison.Ordinal))),
            Times.Once);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);

        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Therewasanerror", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Never);
        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Info("PressPrintScreentocaptureascreenshot", "Screenshot")), Times.Never);
        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Never);
    }

    [Fact]
    public async Task UnsupportedPlatformAdapters_AreSafeNoOps()
    {
        using var hotkey = new UnsupportedGlobalHotkeyService();
        var invoked = false;
        hotkey.F8Pressed = () =>
        {
            invoked = true;
            return Task.CompletedTask;
        };

        hotkey.Initialize();

        Assert.False(hotkey.IsSupported);
        Assert.False(hotkey.IsRegistered);
        Assert.False(invoked);

        var screenshot = new UnsupportedActiveWindowScreenshotService();
        await screenshot.CaptureActiveWindowAsync();

        var logger = TestDependencies.Logger();
        var selectedWindowScreenshot = new UnsupportedSelectedWindowScreenshotService(logger.Object);
        Assert.False(selectedWindowScreenshot.IsSupported);
        await selectedWindowScreenshot.CaptureAsync(null!);
        logger.Verify(
            l => l.Information(It.Is<string>(s => s.Contains("only supported on Windows", StringComparison.Ordinal))),
            Times.Once);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void PortableRegistration_ResolvesUnsupportedHotkeyAndScreenshotAdapters()
    {
        var services = new ServiceCollection();
        AvaloniaServiceRegistration.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var hotkey = Assert.IsType<UnsupportedGlobalHotkeyService>(
            provider.GetRequiredService<IGlobalHotkeyService>());
        var screenshot = Assert.IsType<UnsupportedActiveWindowScreenshotService>(
            provider.GetRequiredService<IActiveWindowScreenshotService>());
        var selectedWindowScreenshot = Assert.IsType<UnsupportedSelectedWindowScreenshotService>(
            provider.GetRequiredService<ISelectedWindowScreenshotService>());

        Assert.False(hotkey.IsSupported);
        Assert.False(hotkey.IsRegistered);
        Assert.NotNull(screenshot);
        Assert.False(selectedWindowScreenshot.IsSupported);
    }
}
