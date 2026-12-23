using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="LaunchSession" /> state tracking and resource ownership.
/// </summary>
public class LaunchSessionTests
{
    [Fact]
    public void Elapsed_IsZeroUntilStartedAndTracksInjectedClock()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var session = new LaunchSession(timeProvider: clock);

        Assert.False(session.Started);
        Assert.Equal(TimeSpan.Zero, session.Elapsed);

        var startedAt = clock.GetUtcNow();
        session.MarkStarted();
        clock.Advance(TimeSpan.FromSeconds(7));

        Assert.True(session.Started);
        Assert.Equal(TimeSpan.FromSeconds(7), session.Elapsed);
        Assert.Equal(startedAt, session.StartedAtUtc);
    }

    [Fact]
    public void Elapsed_ContainsNegativeClockSkew()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var session = new LaunchSession(timeProvider: clock);
        session.MarkStarted();
        clock.Advance(TimeSpan.FromSeconds(-3));

        Assert.Equal(TimeSpan.Zero, session.Elapsed);
    }

    [Fact]
    public async Task DisposeAsync_ReleasesRegisteredResourcesInReverseOrder()
    {
        var order = new List<string>();
        var session = new LaunchSession();
        session.AddResource("first", () => order.Add("first"));
        session.AddResource("second", () =>
        {
            order.Add("second");
            return ValueTask.CompletedTask;
        });

        await session.DisposeAsync();

        Assert.Equal(["second", "first"], order);
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }
}
