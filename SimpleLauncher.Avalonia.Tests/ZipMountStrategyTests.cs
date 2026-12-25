using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.Strategies;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the <see cref="ZipMountStrategy" /> class.
/// </summary>
public class ZipMountStrategyTests
{
    private static ZipMountStrategy CreateStrategy()
    {
        var configurationMock = new Mock<IConfiguration>();
        var logErrorsMock = new Mock<ILogger>();
        var messageBoxMock = new Mock<IUserDialogService>();
        var mountZipFilesMock = new Mock<IMountZipFiles>();

        return new ZipMountStrategy(
            configurationMock.Object,
            logErrorsMock.Object,
            messageBoxMock.Object,
            mountZipFilesMock.Object);
    }

    /// <summary>
    ///     Verifies that the strategy has a priority of 30.
    /// </summary>
    [Fact]
    public void PriorityIs30()
    {
        var strategy = CreateStrategy();
        Assert.Equal(30, strategy.Priority);
    }

    /// <summary>
    ///     Verifies that <see cref="ZipMountStrategy.IsMatch" /> returns false when the file path is empty.
    /// </summary>
    [Fact]
    public void IsMatchEmptyFilePathReturnsFalse()
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = "",
            EmulatorName = "RPCS3",
            SystemName = "PS3"
        };

        Assert.False(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that <see cref="ZipMountStrategy.IsMatch" /> returns false when the emulator name is empty.
    /// </summary>
    [Fact]
    public void IsMatchEmptyEmulatorNameReturnsFalse()
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "",
            SystemName = "PS3"
        };

        Assert.False(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that <see cref="ZipMountStrategy.IsMatch" /> returns false when the system name is empty.
    /// </summary>
    [Fact]
    public void IsMatchEmptySystemNameReturnsFalse()
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "RPCS3",
            SystemName = ""
        };

        Assert.False(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that <see cref="ZipMountStrategy.IsMatch" /> returns false for non-archive files like ISO.
    /// </summary>
    [Fact]
    public void IsMatchNonArchiveFileReturnsFalse()
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.iso",
            EmulatorName = "RPCS3",
            SystemName = "PS3"
        };

        Assert.False(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that archive files with RPCS3 emulator are matched correctly.
    /// </summary>
    /// <param name="extension">The file extension to test.</param>
    [Theory]
    [InlineData(".zip")]
    [InlineData(".7z")]
    [InlineData(".rar")]
    public void IsMatchArchiveWithRpcs3ReturnsTrue(string extension)
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = $@"C:\roms\game{extension}",
            EmulatorName = "RPCS3",
            SystemName = "PS3"
        };

        Assert.True(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that archive extension matching is case-insensitive.
    /// </summary>
    /// <param name="extension">The uppercase file extension to test.</param>
    [Theory]
    [InlineData(".ZIP")]
    [InlineData(".7Z")]
    [InlineData(".RAR")]
    public void IsMatchArchiveUpperCaseReturnsTrue(string extension)
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = $@"C:\roms\game{extension}",
            EmulatorName = "RPCS3",
            SystemName = "PS3"
        };

        Assert.True(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that archive files with ScummVM system name are matched correctly.
    /// </summary>
    /// <param name="extension">The file extension to test.</param>
    [Theory]
    [InlineData(".zip")]
    [InlineData(".7z")]
    [InlineData(".rar")]
    public void IsMatchArchiveWithScummSystemReturnsTrue(string extension)
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = $@"C:\roms\game{extension}",
            EmulatorName = "ScummVM",
            SystemName = "ScummVM"
        };

        Assert.True(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that archive files with XBLA system name are matched correctly.
    /// </summary>
    /// <param name="extension">The file extension to test.</param>
    [Theory]
    [InlineData(".zip")]
    [InlineData(".7z")]
    [InlineData(".rar")]
    public void IsMatchArchiveWithXblaSystemReturnsTrue(string extension)
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = $@"C:\roms\game{extension}",
            EmulatorName = "Xenia",
            SystemName = "XBLA"
        };

        Assert.True(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that archive files are not matched when the emulator is unsupported.
    /// </summary>
    [Fact]
    public void IsMatchArchiveWithUnsupportedEmulatorReturnsFalse()
    {
        var strategy = CreateStrategy();
        var context = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "Mesen",
            SystemName = "NES"
        };

        Assert.False(strategy.IsMatch(context));
    }

    /// <summary>
    ///     Verifies that RPCS3 name casing variants are all recognized.
    /// </summary>
    [Fact]
    public void IsMatchRpcs3NameVariants()
    {
        var strategy = CreateStrategy();
        var context1 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "RPCS3",
            SystemName = "PS3"
        };
        var context2 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "rpcs3",
            SystemName = "PS3"
        };
        var context3 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "Rpcs3",
            SystemName = "PS3"
        };

        Assert.True(strategy.IsMatch(context1));
        Assert.True(strategy.IsMatch(context2));
        Assert.True(strategy.IsMatch(context3));
    }

    /// <summary>
    ///     Verifies that ScummVM system name variants are all recognized.
    /// </summary>
    [Fact]
    public void IsMatchScummSystemNameVariants()
    {
        var strategy = CreateStrategy();
        var context1 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "ScummVM",
            SystemName = "ScummVM"
        };
        var context2 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "ScummVM",
            SystemName = "Scumm"
        };
        var context3 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "ScummVM",
            SystemName = "scumm"
        };

        Assert.True(strategy.IsMatch(context1));
        Assert.True(strategy.IsMatch(context2));
        Assert.True(strategy.IsMatch(context3));
    }

    /// <summary>
    ///     Verifies that the ScummVM branch forwards the launcher so play history/stats are
    ///     recorded when the strategy launches ScummVM directly.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ScummVm_ForwardsLauncherToMountService()
    {
        var mountZipFiles = new Mock<IMountZipFiles>();
        var launcher = new Mock<ILauncherService>().Object;
        var context = new LaunchContext
        {
            ResolvedFilePath = "game.zip",
            EmulatorName = "ScummVM",
            SystemName = "ScummVM",
            SystemManagerService = new Mock<ISystemManager>().Object,
            EmulatorManager = new Emulator { EmulatorName = "ScummVM" },
            WindowContext = new Mock<IWindowContext>().Object
        };
        var strategy = new ZipMountStrategy(
            TestEnvironment.ConfigurationFromJson("{}"),
            TestDependencies.Logger().Object,
            TestDependencies.MessageBox().Object,
            mountZipFiles.Object);
        mountZipFiles.Setup(m => m.MountZipFileAndLoadWithScummVmAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ISystemManager>(),
                It.IsAny<Emulator>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<ILogger>(),
                It.IsAny<IUserDialogService>(), It.IsAny<ILauncherService?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await strategy.ExecuteAsync(context, launcher);

        mountZipFiles.Verify(m => m.MountZipFileAndLoadWithScummVmAsync(
            "game.zip", "ScummVM", "ScummVM", context.SystemManagerService, context.EmulatorManager,
            context.Parameters, It.IsAny<string?>(), It.IsAny<ILogger>(), It.IsAny<IUserDialogService>(),
            launcher, context.CancellationToken), Times.Once);
    }

    /// <summary>
    ///     Verifies that XBLA system name variants are all recognized.
    /// </summary>
    [Fact]
    public void IsMatchXblaSystemNameVariants()
    {
        var strategy = CreateStrategy();
        var context1 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "Xenia",
            SystemName = "XBLA"
        };
        var context2 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "Xenia",
            SystemName = "xbla"
        };
        var context3 = new LaunchContext
        {
            ResolvedFilePath = @"C:\roms\game.zip",
            EmulatorName = "Xenia",
            SystemName = "Xbla"
        };

        Assert.True(strategy.IsMatch(context1));
        Assert.True(strategy.IsMatch(context2));
        Assert.True(strategy.IsMatch(context3));
    }
}