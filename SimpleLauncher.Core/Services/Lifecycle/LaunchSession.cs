namespace SimpleLauncher.Core.Services.Lifecycle;

/// <summary>
///     Owns the resources and start timing for one game launch. Resources registered through the
///     session are released in reverse order when the session is disposed.
/// </summary>
public sealed class LaunchSession : IAsyncDisposable
{
    private readonly AsyncResourceScope _resources;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset? _startedAtUtc;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LaunchSession" /> class.
    /// </summary>
    /// <param name="logger">Optional logger used for cleanup diagnostics.</param>
    /// <param name="timeProvider">Optional clock abstraction used for play-time measurement.</param>
    public LaunchSession(ILogger? logger = null, TimeProvider? timeProvider = null)
    {
        _resources = new AsyncResourceScope(logger);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets whether the launched process was actually started.</summary>
    public bool Started { get; private set; }

    /// <summary>Gets the UTC time at which the launch was marked started.</summary>
    public DateTimeOffset? StartedAtUtc => _startedAtUtc;

    /// <summary>
    ///     Gets the elapsed play time since the launch was marked started, or zero when no
    ///     process has been started yet.
    /// </summary>
    public TimeSpan Elapsed
    {
        get
        {
            if (!Started || _startedAtUtc is not { } startedAt) return TimeSpan.Zero;
            var elapsed = _timeProvider.GetUtcNow() - startedAt;
            return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        }
    }

    /// <summary>Marks the game launch as started using the current clock time.</summary>
    public void MarkStarted()
    {
        Started = true;
        _startedAtUtc = _timeProvider.GetUtcNow();
    }

    /// <summary>Registers an asynchronous cleanup action owned by this launch.</summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="cleanup">The cleanup action.</param>
    public void AddResource(string description, Func<ValueTask> cleanup) =>
        _resources.Add(description, cleanup);

    /// <summary>Registers a synchronous cleanup action owned by this launch.</summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="cleanup">The cleanup action.</param>
    public void AddResource(string description, Action cleanup) => _resources.Add(description, cleanup);

    /// <summary>Registers an asynchronously disposable resource owned by this launch.</summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="resource">The resource to dispose with the launch.</param>
    public void AddResource(string description, IAsyncDisposable resource) =>
        _resources.Add(description, resource);

    /// <summary>Registers a disposable resource owned by this launch.</summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="resource">The resource to dispose with the launch.</param>
    public void AddResource(string description, IDisposable resource) => _resources.Add(description, resource);

    /// <summary>Releases all resources registered for this launch in reverse order.</summary>
    public ValueTask DisposeAsync() => _resources.DisposeAsync();
}
