using Moq;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the unified-database round-trips of the WPF <see cref="FavoritesManager" /> and
///     <see cref="PlayHistoryManager" /> against a redirected temp <c>settings.dat</c>,
///     so the real user data is never touched.
/// </summary>
public class FavoritesPlayHistoryDatabaseTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ILogger _logErrors = TestDependencies.Logger().Object;
    private readonly string _testDirectory;

    public FavoritesPlayHistoryDatabaseTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"SL_FavHistDbTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
        _dbPath = UnifiedTestDatabase.RedirectToTempDb(_testDirectory);
    }

    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            if (Directory.Exists(_testDirectory))
                Directory.Delete(_testDirectory, true);
        }
        catch
        {
            // Best-effort cleanup
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task FavoritesManager_LoadsAndSavesThroughDatabase()
    {
        UnifiedSettingsDatabase.SaveFavorites(
        [
            new FavoriteRecord("game1.zip", "NES")
        ], _dbPath);

        var manager = FavoritesManager.LoadFavorites(_logErrors);
        var first = Assert.Single(manager.FavoriteList);
        Assert.Equal("game1.zip", first.FileName);
        Assert.Equal("NES", first.SystemName);

        manager.FavoriteList.Add(new Favorite { FileName = "game2.iso", SystemName = "PS1" });
        await manager.SaveFavoritesAsync();

        var stored = UnifiedSettingsDatabase.LoadFavorites(_dbPath);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, static f =>
            string.Equals(f.FileName, "game2.iso", StringComparison.Ordinal) &&
            string.Equals(f.SystemName, "PS1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PlayHistoryManager_LoadsAndSavesThroughDatabase()
    {
        UnifiedSettingsDatabase.SavePlayHistory(
        [
            new PlayHistoryRecord("game1.iso", "PS1", 2, 120, "2026-09-10", "10:00:00")
        ], _dbPath);

        var manager = PlayHistoryManager.LoadPlayHistory(_logErrors);
        var first = Assert.Single(manager.PlayHistoryList);
        Assert.Equal("game1.iso", first.FileName);
        Assert.Equal(2, first.TimesPlayed);

        first.TimesPlayed = 3;
        first.TotalPlayTime = 300;
        await manager.SavePlayHistoryAsync();

        var stored = UnifiedSettingsDatabase.LoadPlayHistory(_dbPath);
        var item = Assert.Single(stored);
        Assert.Equal(3, item.TimesPlayed);
        Assert.Equal(300, item.TotalPlayTime);
    }

    [Fact]
    public async Task FavoritesManager_AfterUnreadableDatabaseLoad_DoesNotOverwriteDatabaseOnSave()
    {
        var store = new Mock<IAppDataStore>();
        store.Setup(s => s.IsValidDatabase(It.IsAny<string?>())).Returns(true);
        store.Setup(s => s.IsExpectedEnvironmentFailure(It.IsAny<Exception>())).Returns(true);
        store.Setup(s => s.LoadFavorites(It.IsAny<string?>())).Throws(new IOException("database locked"));
        var logger = TestDependencies.Logger();

        var manager = FavoritesManager.LoadFavorites(logger.Object, store.Object);

        Assert.Empty(manager.FavoriteList);
        manager.FavoriteList.Add(new Favorite { FileName = "new.zip", SystemName = "NES" });
        await manager.SaveFavoritesAsync();

        store.Verify(s => s.SaveFavorites(It.IsAny<IReadOnlyList<FavoriteRecord>>(), It.IsAny<string?>()),
            Times.Never);
        store.Verify(s => s.TryPreserveUnreadableDatabase(logger.Object), Times.Once);
        logger.Verify(l => l.Information(It.IsAny<Exception>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task PlayHistoryManager_AfterUnexpectedDatabaseLoadFailure_LogsErrorAndDoesNotSave()
    {
        var store = new Mock<IAppDataStore>();
        store.Setup(s => s.IsValidDatabase(It.IsAny<string?>())).Returns(true);
        store.Setup(s => s.LoadPlayHistory(It.IsAny<string?>())).Throws(new InvalidOperationException("bug"));
        var logger = TestDependencies.Logger();

        var manager = PlayHistoryManager.LoadPlayHistory(logger.Object, store.Object);

        Assert.Empty(manager.PlayHistoryList);
        manager.PlayHistoryList.Add(new PlayHistoryItem { FileName = "new.iso", SystemName = "PS1" });
        await manager.SavePlayHistoryAsync();

        store.Verify(s => s.SavePlayHistory(It.IsAny<IReadOnlyList<PlayHistoryRecord>>(), It.IsAny<string?>()),
            Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Once);
    }
}