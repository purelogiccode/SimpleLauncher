using SimpleLauncher.Avalonia.Services.PlayHistory;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Verifies play-history timestamps use the injected <see cref="TimeProvider" /> rather
///     than the system clock.
/// </summary>
public class PlayHistoryClockTests : IDisposable
{
    private readonly string _tempRoot =
        Path.Combine(Path.GetTempPath(), $"SL_PlayHistoryClockTest_{Guid.NewGuid():N}");

    public PlayHistoryClockTests()
    {
        Directory.CreateDirectory(_tempRoot);
        UnifiedTestDatabase.RedirectToTempDb(_tempRoot);
    }

    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best-effort cleanup
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task RecordPlayAsync_UsesInjectedClockForTimestamps()
    {
        var clock = new FixedLocalTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var manager = PlayHistoryManager.LoadPlayHistory(TestDependencies.Logger().Object,
            timeProvider: clock);

        await manager.RecordPlayAsync("/roms/game.zip", "NES", 45);

        var item = Assert.Single(manager.PlayHistoryList);
        Assert.Equal("2026-01-02", item.LastPlayDate);
        Assert.Equal("03:04:05", item.LastPlayTime);
        Assert.Equal(1, item.TimesPlayed);
        Assert.Equal(45, item.TotalPlayTime);
    }

    private sealed class FixedLocalTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => now;
    }
}
