using Moq;
using SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Verifies that conversion and DOSBox launch strategies release their temporary artifacts
///     through <see cref="SimpleLauncher.Core.Services.Lifecycle.LaunchSession" /> when a launch
///     completes, fails, or is cancelled.
/// </summary>
public sealed class ConversionStrategyCleanupTests : IDisposable
{
    private readonly List<string> _tempDirectories = [];

    public void Dispose()
    {
        foreach (var directory in _tempDirectories)
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            catch
            {
                // best effort
            }
        }
    }

    private string CreateTempDirectory(string prefix)
    {
        var directory = Directory.CreateTempSubdirectory(prefix).FullName;
        _tempDirectories.Add(directory);
        return directory;
    }

    private static LaunchContext CreateContext(string path, string emulatorName)
    {
        return new LaunchContext
        {
            FilePath = path,
            ResolvedFilePath = path,
            EmulatorName = emulatorName,
            SystemName = "TestSystem",
            SystemManagerService = Mock.Of<ISystemManager>(),
            EmulatorManager = new Emulator { EmulatorName = emulatorName },
            WindowContext = Mock.Of<IWindowContext>()
        };
    }

    [Fact]
    public async Task ChdToCue_LaunchFailure_DeletesConvertedFiles()
    {
        var directory = CreateTempDirectory("sl-chdtocue-");
        var cuePath = Path.Combine(directory, "converted.cue");
        var binPath = Path.ChangeExtension(cuePath, ".bin");
        await File.WriteAllTextAsync(cuePath, "cue");
        await File.WriteAllTextAsync(binPath, "bin");

        var converter = new Mock<IDiscConverter>();
        converter.Setup(c => c.ConvertChdToCueBinAsync(It.IsAny<string>())).ReturnsAsync(cuePath);
        var messageBox = TestDependencies.MessageBox();
        var strategy = new ChdToCueStrategy(messageBox.Object, TestDependencies.Logger().Object, converter.Object,
            TestEnvironment.ConfigurationFromJson("{}"));
        var launcher = new Mock<ILauncherService>();
        launcher
            .Setup(l => l.LaunchRegularEmulatorAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<ISystemManager>(), It.IsAny<Emulator>(), It.IsAny<string>(), It.IsAny<IWindowContext>(),
                It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .ThrowsAsync(new InvalidOperationException("launch failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            strategy.ExecuteAsync(CreateContext("game.chd", "4DO"), launcher.Object));

        Assert.False(File.Exists(cuePath));
        Assert.False(File.Exists(binPath));
    }

    [Fact]
    public async Task PbpToCue_LaunchCancellation_DeletesConvertedFiles()
    {
        var directory = CreateTempDirectory("sl-pbptocue-");
        var cuePath = Path.Combine(directory, "converted.cue");
        var binPath = Path.ChangeExtension(cuePath, ".bin");
        await File.WriteAllTextAsync(cuePath, "cue");
        await File.WriteAllTextAsync(binPath, "bin");

        var converter = new Mock<IDiscConverter>();
        converter.Setup(c => c.ConvertPbpToCueBinAsync(It.IsAny<string>())).ReturnsAsync(cuePath);
        var messageBox = TestDependencies.MessageBox();
        var strategy = new PbpToCueStrategy(messageBox.Object, TestDependencies.Logger().Object, converter.Object,
            TestEnvironment.ConfigurationFromJson("{}"));
        var launcher = new Mock<ILauncherService>();
        launcher
            .Setup(l => l.LaunchRegularEmulatorAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<ISystemManager>(), It.IsAny<Emulator>(), It.IsAny<string>(), It.IsAny<IWindowContext>(),
                It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            strategy.ExecuteAsync(CreateContext("game.pbp", "Mednafen"), launcher.Object));

        Assert.False(File.Exists(cuePath));
        Assert.False(File.Exists(binPath));
    }

    [Fact]
    public async Task DosBox_LaunchFailure_DeletesTemporaryConf()
    {
        var directory = CreateTempDirectory("sl-dosboxconf-");
        var gameDirectory = Path.Combine(directory, "game");
        Directory.CreateDirectory(gameDirectory);
        await File.WriteAllTextAsync(Path.Combine(gameDirectory, "GAME.EXE"), "exe");

        var messageBox = TestDependencies.MessageBox();
        var strategy = new DosBoxLaunchStrategy(
            new Mock<IExtractionService>().Object,
            TestEnvironment.ConfigurationFromJson("{}"),
            messageBox.Object,
            new Mock<IMountChdFiles>().Object,
            new Mock<IMountIsoFiles>().Object,
            new Mock<IDiscConverter>().Object,
            TestDependencies.Logger().Object);

        string? confPath = null;
        var launcher = new Mock<ILauncherService>();
        launcher
            .Setup(l => l.LaunchRegularEmulatorAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<ISystemManager>(), It.IsAny<Emulator>(), It.IsAny<string>(), It.IsAny<IWindowContext>(),
                It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .Callback<string, string, ISystemManager, Emulator, string, IWindowContext, ILoadingState?, string?, CancellationToken>(
                (path, _, _, _, _, _, _, _, _) =>
                {
                    confPath = path;
                    Assert.True(File.Exists(path));
                })
            .ThrowsAsync(new InvalidOperationException("dosbox failed"));

        var context = CreateContext(gameDirectory, "DOSBox");
        await strategy.ExecuteAsync(context, launcher.Object);

        Assert.NotNull(confPath);
        Assert.False(File.Exists(confPath));
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunchthisgame", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task DosBox_ExtractedArchiveLaunchFailure_CleansExtractionAndConf()
    {
        var directory = CreateTempDirectory("sl-dosboxextract-");
        var extractedDirectory = Path.Combine(directory, "extracted");
        Directory.CreateDirectory(extractedDirectory);
        await File.WriteAllTextAsync(Path.Combine(extractedDirectory, "GAME.EXE"), "exe");

        var extraction = new Mock<IExtractionService>();
        extraction.Setup(e => e.ExtractToTempAndGetLaunchFileAsync(It.IsAny<string>(), It.IsAny<List<string>>()))
            .ReturnsAsync((Path.Combine(extractedDirectory, "GAME.EXE"), extractedDirectory));

        var messageBox = TestDependencies.MessageBox();
        var strategy = new DosBoxLaunchStrategy(
            extraction.Object,
            TestEnvironment.ConfigurationFromJson("{}"),
            messageBox.Object,
            new Mock<IMountChdFiles>().Object,
            new Mock<IMountIsoFiles>().Object,
            new Mock<IDiscConverter>().Object,
            TestDependencies.Logger().Object);

        string? confPath = null;
        var launcher = new Mock<ILauncherService>();
        launcher
            .Setup(l => l.LaunchRegularEmulatorAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<ISystemManager>(), It.IsAny<Emulator>(), It.IsAny<string>(), It.IsAny<IWindowContext>(),
                It.IsAny<ILoadingState?>(), It.IsAny<string?>()))
            .Callback<string, string, ISystemManager, Emulator, string, IWindowContext, ILoadingState?, string?, CancellationToken>(
                (path, _, _, _, _, _, _, _, _) =>
                {
                    confPath = path;
                    Assert.True(Directory.Exists(extractedDirectory));
                    Assert.True(File.Exists(path));
                })
            .ThrowsAsync(new InvalidOperationException("dosbox failed"));

        await strategy.ExecuteAsync(CreateContext("game.zip", "DOSBox"), launcher.Object);

        Assert.False(Directory.Exists(extractedDirectory));
        Assert.NotNull(confPath);
        Assert.False(File.Exists(confPath));
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunchthisgame", StringComparison.Ordinal))), Times.Once);
    }
}
