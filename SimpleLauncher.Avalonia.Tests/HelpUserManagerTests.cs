using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.HelpUser;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for parameters.md load-failure classification: missing, empty and
///     invalid help files are expected user/environment conditions and must be logged at
///     Information (never Warning/Error, which would reach the bug-report sink).
/// </summary>
public class HelpUserManagerTests : IDisposable
{
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(),
        $"SL_HelpUserManager_{Guid.NewGuid():N}");

    public HelpUserManagerTests()
    {
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory)) Directory.Delete(_tempDirectory, true);
        }
        catch
        {
            // Best-effort cleanup.
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task LoadAsync_MissingFile_LogsInformationNotWarningOrError()
    {
        var logger = TestDependencies.Logger();
        var dialogs = new Mock<IUserDialogService>();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var manager = new HelpUserManager(logger.Object, dialogs.Object,
            filePath: Path.Combine(_tempDirectory, "missing.md"));

        await manager.LoadAsync();

        Assert.Empty(manager.Systems);
        logger.Verify(l => l.Information(It.IsAny<string>()), Times.Once);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Once);
    }

    [Fact]
    public async Task LoadAsync_EmptyFile_LogsInformationAndNotifies()
    {
        var path = Path.Combine(_tempDirectory, "empty.md");
        await File.WriteAllTextAsync(path, "   ");
        var logger = TestDependencies.Logger();
        var dialogs = new Mock<IUserDialogService>();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var manager = new HelpUserManager(logger.Object, dialogs.Object, filePath: path);

        await manager.LoadAsync();

        Assert.Empty(manager.Systems);
        logger.Verify(l => l.Information(It.IsAny<string>()), Times.Once);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Once);
    }

    [Fact]
    public async Task LoadAsync_NoValidSystems_LogsInformationAndNotifies()
    {
        var path = Path.Combine(_tempDirectory, "invalid.md");
        await File.WriteAllTextAsync(path, "# not a valid parameters document");
        var logger = TestDependencies.Logger();
        var dialogs = new Mock<IUserDialogService>();
        dialogs.Setup(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>())).ReturnsAsync(MessageBoxResult.No);
        var manager = new HelpUserManager(logger.Object, dialogs.Object, filePath: path);

        await manager.LoadAsync();

        Assert.Empty(manager.Systems);
        logger.Verify(l => l.Information(It.IsAny<string>()), Times.Once);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Once);
    }

    [Fact]
    public async Task LoadAsync_ValidFile_ParsesSystemsWithoutNotifying()
    {
        var path = Path.Combine(_tempDirectory, "valid.md");
        await File.WriteAllTextAsync(path, "## Nintendo NES\nPress Start to play.\n");
        var logger = TestDependencies.Logger();
        var dialogs = new Mock<IUserDialogService>();
        var manager = new HelpUserManager(logger.Object, dialogs.Object, filePath: path);

        await manager.LoadAsync();

        var system = Assert.Single(manager.Systems);
        Assert.Equal("Nintendo NES", system.SystemName);
        dialogs.Verify(d => d.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
    }
}
