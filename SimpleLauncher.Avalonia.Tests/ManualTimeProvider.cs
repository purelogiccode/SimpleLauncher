namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Deterministic <see cref="TimeProvider" /> for tests that need controllable UTC time
///     and monotonic timestamps without an additional timing package.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _timestamp;

    /// <summary>
    ///     Initializes a new manual clock.
    /// </summary>
    /// <param name="utcNow">Initial UTC time; defaults to 2026-01-01T00:00:00Z.</param>
    /// <param name="startTimestamp">Initial timestamp in milliseconds (frequency 1000 Hz).</param>
    public ManualTimeProvider(DateTimeOffset? utcNow = null, long startTimestamp = 0)
    {
        UtcNow = utcNow ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _timestamp = startTimestamp;
    }

    /// <inheritdoc />
    public override long TimestampFrequency => 1000;

    /// <summary>Gets the current UTC time.</summary>
    public DateTimeOffset UtcNow { get; private set; }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => UtcNow;

    /// <inheritdoc />
    public override long GetTimestamp() => _timestamp;

    /// <summary>
    ///     Advances both the UTC time and the monotonic timestamp.
    /// </summary>
    /// <param name="delta">Amount of time to advance.</param>
    public void Advance(TimeSpan delta)
    {
        UtcNow += delta;
        _timestamp += (long)delta.TotalMilliseconds;
    }
}
