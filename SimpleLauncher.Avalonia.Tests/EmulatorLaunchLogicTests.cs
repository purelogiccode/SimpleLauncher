using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the launch argument builder and emulator pre-flight validator extracted from
///     <see cref="LauncherService.LaunchRegularEmulatorAsync" />.
/// </summary>
public class EmulatorLaunchLogicTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "SimpleLauncherEmulatorLaunchTests", Guid.NewGuid().ToString("N"));

    public EmulatorLaunchLogicTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Temp cleanup best-effort.
        }
    }

    private ISystemManager CreateSystem()
    {
        var system = new Mock<ISystemManager>();
        system.SetupGet(s => s.SystemName).Returns("NES");
        system.SetupGet(s => s.SystemFolders).Returns(new List<string> { _tempRoot });
        system.SetupGet(s => s.PrimarySystemFolder).Returns(_tempRoot);
        return system.Object;
    }

    private static AskAiToFixParameters CreateAskAi(IMessageBoxLibraryService messageBox, ILogger logger)
    {
        return new AskAiToFixParameters(
            messageBox,
            new Mock<IParameterResolverService>().Object,
            new Mock<ISystemConfigurationWriterService>().Object,
            new SystemManagerService(new ConfigurationBuilder().Build()),
            logger,
            new LocalizationService());
    }

    [Fact]
    public void QuoteArgumentWrapsAndEscapesEmbeddedQuotes()
    {
        Assert.Equal("\"game.bin\"", EmulatorArgumentBuilder.QuoteArgument("game.bin"));
        Assert.Equal("\"a\\\"b\"", EmulatorArgumentBuilder.QuoteArgument("a\"b"));
    }

    [Fact]
    public void BuildArgumentsAppendsQuotedRomPathWhenNoPlaceholderIsPresent()
    {
        var romPath = Path.Combine(_tempRoot, "game.zip");
        File.WriteAllText(romPath, "");

        var arguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "-f --fullscreen", CreateSystem(), _tempRoot,
            isMame: false, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);

        Assert.Equal($"-f --fullscreen \"{romPath}\"", arguments);
    }

    [Fact]
    public void BuildArgumentsPreservesExplicitRomPlaceholderWithoutAppendingAgain()
    {
        var romPath = Path.Combine(_tempRoot, "game.zip");
        File.WriteAllText(romPath, "");

        var arguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "-rom \"%ROM%\"", CreateSystem(), _tempRoot,
            isMame: false, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);

        Assert.Contains(romPath, arguments, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(arguments, romPath));
    }

    [Fact]
    public void BuildArgumentsPreservesNamePlaceholderWithoutAppendingPath()
    {
        var romPath = Path.Combine(_tempRoot, "My Game.zip");
        File.WriteAllText(romPath, "");

        var arguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "\"%NAME%\"", CreateSystem(), _tempRoot,
            isMame: false, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);

        Assert.Equal("\"My Game\"", arguments);
    }

    [Fact]
    public void BuildArgumentsUsesBareRomNameForMameAndRaineFallback()
    {
        var romPath = Path.Combine(_tempRoot, "Game.ZIP");
        File.WriteAllText(romPath, "");

        var mameArguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "-rompath", CreateSystem(), _tempRoot,
            isMame: true, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);
        var raineArguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "", CreateSystem(), _tempRoot,
            isMame: false, isRaine: true, actualExtension: ".zip", TestDependencies.Logger().Object);

        Assert.Equal("-rompath \"Game\"", mameArguments);
        Assert.Equal("\"Game\"", raineArguments);
    }

    [Fact]
    public void BuildArgumentsUsesFullPathForNeoGeoCdEvenForMame()
    {
        var romPath = Path.Combine(_tempRoot, "disc.cue");
        File.WriteAllText(romPath, "");

        var arguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "-rompath", CreateSystem(), _tempRoot,
            isMame: true, isRaine: false, actualExtension: ".cue", TestDependencies.Logger().Object);

        Assert.Equal($"-rompath \"{romPath}\"", arguments);
    }

    [Fact]
    public void BuildArgumentsDoesNotAddSpaceAfterTrailingEqualsOrEmptyParameters()
    {
        var romPath = Path.Combine(_tempRoot, "game.zip");
        File.WriteAllText(romPath, "");

        var equalsArguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "--rom=", CreateSystem(), _tempRoot,
            isMame: false, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);
        var emptyArguments = EmulatorArgumentBuilder.BuildArguments(
            romPath, "   ", CreateSystem(), _tempRoot,
            isMame: false, isRaine: false, actualExtension: ".zip", TestDependencies.Logger().Object);

        Assert.Equal($"--rom=\"{romPath}\"", equalsArguments);
        Assert.Equal($"\"{romPath}\"", emptyArguments);
    }

    [Fact]
    public async Task ValidateAsyncBlocksOotakeImageFormatsAndShowsDialog()
    {
        var messageBox = new Mock<IMessageBoxLibraryService>();
        var logger = TestDependencies.Logger();
        var validator = new EmulatorPreflightValidator(
            messageBox.Object, CreateAskAi(messageBox.Object, logger.Object), logger.Object,
            new Mock<IExternalLinkService>().Object);
        var emulator = new Emulator { EmulatorName = "Ootake", EmulatorLocation = "/usr/bin/ootake.exe" };

        var blocked = await validator.ValidateAsync(CreateSystem(), emulator, "Ootake", "/usr/bin/ootake.exe",
            Path.Combine(_tempRoot, "game.chd"), "", null);
        var allowed = await validator.ValidateAsync(CreateSystem(), emulator, "Ootake", "/usr/bin/ootake.exe",
            Path.Combine(_tempRoot, "game.zip"), "", null);

        Assert.False(blocked.Allowed);
        Assert.True(allowed.Allowed);
        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("OotakeemulatordoesnotsupportCHD", "Error")), Times.Once);
    }

    [Fact]
    public async Task ValidateAsyncBlocksGeolithArchiveFormatsAndShowsDialog()
    {
        var messageBox = new Mock<IMessageBoxLibraryService>();
        var logger = TestDependencies.Logger();
        var validator = new EmulatorPreflightValidator(
            messageBox.Object, CreateAskAi(messageBox.Object, logger.Object), logger.Object,
            new Mock<IExternalLinkService>().Object);
        var emulator = new Emulator
        {
            EmulatorName = "RetroArch",
            EmulatorLocation = "/usr/bin/retroarch",
            EmulatorParameters = "-L geolith_libretro.so"
        };

        var blocked = await validator.ValidateAsync(CreateSystem(), emulator, "RetroArch",
            "/usr/bin/retroarch", Path.Combine(_tempRoot, "game.zip"), "-L geolith_libretro.so", null);
        var allowed = await validator.ValidateAsync(CreateSystem(), emulator, "RetroArch",
            "/usr/bin/retroarch", Path.Combine(_tempRoot, "game.neo"), "-L geolith_libretro.so", null);

        Assert.False(blocked.Allowed);
        Assert.True(allowed.Allowed);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveTitle(k => k) == "Error" &&
            r.Buttons == MessageBoxButton.YesNo &&
            r.Image == MessageBoxImage.Warning &&
            r.ResolveMessage(k => k).StartsWith("GeolithLibretroDllDoesNotSupportZIP1",
                StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task ValidateAsyncGeolithWarning_UserAccepts_OpensWikiHelpPage()
    {
        var messageBox = new Mock<IMessageBoxLibraryService>();
        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
                r.ResolveMessage(k => k).StartsWith("GeolithLibretroDllDoesNotSupportZIP1", StringComparison.Ordinal))))
            .ReturnsAsync(MessageBoxResult.Yes);
        var externalLinks = new Mock<IExternalLinkService>();
        externalLinks.Setup(e => e.TryOpenUrlAsync("https://wiki.terraonion.com/index.php/Neobuilder_Guide"))
            .ReturnsAsync(true);
        var logger = TestDependencies.Logger();
        var validator = new EmulatorPreflightValidator(
            messageBox.Object, CreateAskAi(messageBox.Object, logger.Object), logger.Object,
            externalLinks.Object);
        var emulator = new Emulator
        {
            EmulatorName = "RetroArch",
            EmulatorLocation = "/usr/bin/retroarch",
            EmulatorParameters = "-L geolith_libretro.so"
        };

        var blocked = await validator.ValidateAsync(CreateSystem(), emulator, "RetroArch",
            "/usr/bin/retroarch", Path.Combine(_tempRoot, "game.zip"), "-L geolith_libretro.so", null);

        Assert.False(blocked.Allowed);
        externalLinks.Verify(e => e.TryOpenUrlAsync("https://wiki.terraonion.com/index.php/Neobuilder_Guide"),
            Times.Once);
    }

    [Fact]
    public async Task ValidateAsyncBlocksRetroArchWithoutStandaloneCoreFlag()
    {
        var messageBox = new Mock<IMessageBoxLibraryService>();
        messageBox.Setup(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var logger = TestDependencies.Logger();
        var validator = new EmulatorPreflightValidator(
            messageBox.Object, CreateAskAi(messageBox.Object, logger.Object), logger.Object,
            new Mock<IExternalLinkService>().Object);
        var emulator = new Emulator { EmulatorName = "RetroArch", EmulatorLocation = "/usr/bin/retroarch" };

        var blocked = await validator.ValidateAsync(CreateSystem(), emulator, "RetroArch",
            "/usr/bin/retroarch", Path.Combine(_tempRoot, "game.zip"), "v-L core.so", null);
        var allowed = await validator.ValidateAsync(CreateSystem(), emulator, "RetroArch",
            "/usr/bin/retroarch", Path.Combine(_tempRoot, "game.zip"), "-L core.so", null);

        Assert.False(blocked.Allowed);
        Assert.True(allowed.Allowed);
        messageBox.Verify(m => m.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(k => k).Contains("must contain \"-L\"", StringComparison.Ordinal) &&
            r.ResolveTitle(k => k) == "RetroArch Parameter Issue")), Times.Once);
    }

    [Fact]
    public async Task ValidateAsyncBlocksXemuWithoutDvdPathAndReportsEmulatorFlags()
    {
        var messageBox = new Mock<IMessageBoxLibraryService>();
        messageBox.Setup(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var logger = TestDependencies.Logger();
        var validator = new EmulatorPreflightValidator(
            messageBox.Object, CreateAskAi(messageBox.Object, logger.Object), logger.Object,
            new Mock<IExternalLinkService>().Object);
        var xemu = new Emulator { EmulatorName = "Xemu", EmulatorLocation = "/usr/bin/xemu" };

        var blocked = await validator.ValidateAsync(CreateSystem(), xemu, "Xemu", "/usr/bin/xemu",
            Path.Combine(_tempRoot, "game.iso"), "-fullscreen", null);
        var allowed = await validator.ValidateAsync(CreateSystem(), xemu, "Xemu", "/usr/bin/xemu",
            Path.Combine(_tempRoot, "game.iso"), "-dvd_path \"%ROM%\"", null);

        Assert.False(blocked.Allowed);
        Assert.True(allowed.Allowed);
        messageBox.Verify(m => m.ShowAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(k => k).Contains("must contain \"-dvd_path\"", StringComparison.Ordinal) &&
            r.ResolveTitle(k => k) == "Xemu Parameter Issue")), Times.Once);

        var mame = new Emulator { EmulatorName = "MAME", EmulatorLocation = "/usr/bin/mame" };
        var mameResult = await validator.ValidateAsync(CreateSystem(), mame, "MAME", "/usr/bin/mame",
            Path.Combine(_tempRoot, "game.zip"), "", null);
        Assert.True(mameResult.IsMame);
        Assert.False(mameResult.IsRaine);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
