using Moq;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for the DOSBox Pure pass-through: Pure loads ZIP/DOSZ content
///     natively, so the launcher must not extract it into a temporary folder first.
/// </summary>
public class DosBoxPureLaunchTests
{
    [Theory]
    [InlineData("DOSBox Pure", "", "")]
    [InlineData("DOSBox Pure Unleashed", "", "")]
    [InlineData("RetroArch dosbox_pure", "", "")]
    [InlineData("DOSBox", @"C:\Emulators\DOSBoxPure\DOSBoxPure.exe", "")]
    [InlineData("RetroArch", @"C:\Emulators\RetroArch\retroarch.exe",
        "-L \"C:\\Emulators\\RetroArch\\cores\\dosbox_pure_libretro.dll\" -f")]
    public void DosBoxPure_MatchesZipAndDosz(string emulatorName, string emulatorLocation, string parameters)
    {
        var strategy = CreateStrategy(new Mock<IExtractionService>(MockBehavior.Strict).Object);

        Assert.True(strategy.IsMatch(Context(@"C:\games\doom.zip", emulatorName, emulatorLocation, parameters)));
        Assert.True(strategy.IsMatch(Context(@"C:\games\doom.dosz", emulatorName, emulatorLocation, parameters)));
    }

    [Fact]
    public void ClassicDosBox_DoesNotClaimDosz()
    {
        var strategy = CreateStrategy(new Mock<IExtractionService>(MockBehavior.Strict).Object);

        Assert.True(strategy.IsMatch(Context(@"C:\games\doom.zip", "DOSBox-X")));
        Assert.False(strategy.IsMatch(Context(@"C:\games\doom.dosz", "DOSBox-X")));
    }

    [Theory]
    [InlineData(true, "DOSBox Pure", "", "", false)]
    [InlineData(true, "RetroArch", @"C:\RetroArch\retroarch.exe",
        "-L \"C:\\RetroArch\\cores\\dosbox_pure_libretro.dll\" -f", false)]
    [InlineData(true, "DOSBox-X", "", "", true)]
    [InlineData(false, "DuckStation", "", "", true)]
    [InlineData(false, "RetroArch", @"C:\RetroArch\retroarch.exe", "-L \"C:\\cores\\snes9x_libretro.dll\"",
        false)]
    public void ArchiveExtraction_IsSkippedOnlyForDosBoxPure(bool extractFileBeforeLaunch, string emulatorName,
        string emulatorLocation, string parameters, bool expected)
    {
        Assert.Equal(expected, LauncherService.RequiresRealArchiveFiles(extractFileBeforeLaunch, emulatorName,
            emulatorLocation, parameters));
    }

    [Fact]
    public async Task DosBoxPure_Zip_IsPassedThroughWithoutExtraction()
    {
        var extraction = new Mock<IExtractionService>(MockBehavior.Strict);
        var launcher = new Mock<ILauncherService>();
        var launched = CaptureLaunch(launcher);

        var strategy = CreateStrategy(extraction.Object);
        const string zipPath = @"C:\games\doom.zip";

        await strategy.ExecuteAsync(Context(zipPath, "DOSBox Pure Unleashed"), launcher.Object);

        Assert.Equal(zipPath, launched.Path);
        Assert.Equal("", launched.Parameters);
        extraction.Verify(
            e => e.ExtractToTempAndGetLaunchFileAsync(It.IsAny<string>(), It.IsAny<IList<string>>()),
            Times.Never);
    }

    [Fact]
    public async Task DosBoxPure_Dosz_IsPassedThroughWithoutExtraction()
    {
        var extraction = new Mock<IExtractionService>(MockBehavior.Strict);
        var launcher = new Mock<ILauncherService>();
        var launched = CaptureLaunch(launcher);

        var strategy = CreateStrategy(extraction.Object);
        const string doszPath = @"C:\games\doom.dosz";

        await strategy.ExecuteAsync(Context(doszPath, "DOSBox Pure"), launcher.Object);

        Assert.Equal(doszPath, launched.Path);
        extraction.Verify(
            e => e.ExtractToTempAndGetLaunchFileAsync(It.IsAny<string>(), It.IsAny<IList<string>>()),
            Times.Never);
    }

    [Fact]
    public async Task DosBoxPure_RetroArchParameters_AreNotRewrittenForConf()
    {
        var launcher = new Mock<ILauncherService>();
        var launched = CaptureLaunch(launcher);

        var strategy = CreateStrategy(new Mock<IExtractionService>(MockBehavior.Strict).Object);
        const string parameters = "-L \"C:\\cores\\dosbox_pure_libretro.dll\" -f";

        await strategy.ExecuteAsync(
            Context(@"C:\games\doom.zip", "RetroArch", parameters: parameters),
            launcher.Object);

        Assert.Equal(@"C:\games\doom.zip", launched.Path);
        Assert.Equal(parameters, launched.Parameters);
        Assert.DoesNotContain("-conf", launched.Parameters, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ClassicDosBox_Zip_IsStillExtractedAndWrappedInAConf()
    {
        using var temp = new TempDirectory();
        var executablePath = Path.Combine(temp.Path, "GAME.EXE");
        File.WriteAllText(executablePath, "MZ");

        var extraction = new Mock<IExtractionService>();
        extraction
            .Setup(e => e.ExtractToTempAndGetLaunchFileAsync(It.IsAny<string>(), It.IsAny<IList<string>>()))
            .ReturnsAsync((executablePath, temp.Path));

        var launcher = new Mock<ILauncherService>();
        var launched = CaptureLaunch(launcher);

        var strategy = CreateStrategy(extraction.Object);
        await strategy.ExecuteAsync(Context(@"C:\games\doom.zip", "DOSBox-X"), launcher.Object);

        Assert.NotNull(launched.Path);
        Assert.EndsWith(".conf", launched.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GAME.EXE", launched.ConfContent ?? "");
    }

    private static LaunchCapture CaptureLaunch(Mock<ILauncherService> launcher)
    {
        var capture = new LaunchCapture();

        launcher
            .Setup(l => l.LaunchRegularEmulatorAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ISystemManager>(), It.IsAny<Emulator>(),
                It.IsAny<string>(), It.IsAny<IWindowContext>(), It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .Callback<string, string, ISystemManager, Emulator, string, IWindowContext, ILoadingState?, string?, CancellationToken>(
                (path, _, _, _, parameters, _, _, _, _) =>
                {
                    capture.Path = path;
                    capture.Parameters = parameters;
                    try
                    {
                        capture.ConfContent = File.Exists(path) ? File.ReadAllText(path) : null;
                    }
                    catch (IOException)
                    {
                        // The conf is read while the strategy is still running; ignore races.
                    }
                })
            .Returns(Task.CompletedTask);

        return capture;
    }

    private sealed class LaunchCapture
    {
        public string? Path { get; set; }
        public string? Parameters { get; set; }
        public string? ConfContent { get; set; }
    }

    private static DosBoxLaunchStrategy CreateStrategy(IExtractionService extraction)
    {
        return new DosBoxLaunchStrategy(
            extraction,
            TestEnvironment.ConfigurationFromJson("{}"),
            TestDependencies.MessageBox().Object,
            new Mock<IMountChdFiles>().Object,
            new Mock<IMountIsoFiles>().Object,
            new Mock<IDiscConverter>().Object,
            TestDependencies.Logger().Object);
    }

    private static LaunchContext Context(string filePath, string emulatorName, string emulatorLocation = "",
        string parameters = "")
    {
        return new LaunchContext
        {
            FilePath = filePath,
            ResolvedFilePath = filePath,
            EmulatorName = emulatorName,
            Parameters = parameters,
            SystemName = "Microsoft DOS",
            SystemManagerService = new SystemManagerConfig { SystemName = "Microsoft DOS" },
            EmulatorManager = new Emulator
            {
                EmulatorName = emulatorName,
                EmulatorLocation = emulatorLocation
            },
            WindowContext = new Mock<IWindowContext>().Object
        };
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sl_dosbox_pure_" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }
}
