namespace SimpleLauncher.Core.Services.Lifecycle;

/// <summary>
///     Monotonic operation generation token used to invalidate stale async work. Callers take a
///     generation before starting work and check <see cref="IsCurrent" /> before publishing
///     results; starting a newer operation or calling <see cref="Invalidate" /> makes all older
///     generations stale. All members are safe for concurrent callers.
/// </summary>
public sealed class OperationGeneration
{
    private long _current;

    /// <summary>
    ///     Gets the current generation value.
    /// </summary>
    public long Current => Interlocked.Read(ref _current);

    /// <summary>
    ///     Starts a new operation generation and returns its token. Any previously taken token is
    ///     no longer current.
    /// </summary>
    /// <returns>The newly started generation token.</returns>
    public long Next()
    {
        return Interlocked.Increment(ref _current);
    }

    /// <summary>
    ///     Invalidates the current generation without starting a new operation (for example when a
    ///     window closes while a load is still in flight).
    /// </summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _current);
    }

    /// <summary>
    ///     Returns true when <paramref name="generation" /> is still the latest generation.
    /// </summary>
    /// <param name="generation">A token previously returned by <see cref="Next" /> or <see cref="Current" />.</param>
    public bool IsCurrent(long generation)
    {
        return Interlocked.Read(ref _current) == generation;
    }
}
