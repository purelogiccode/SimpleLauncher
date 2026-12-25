using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Services.ViewLoad;

/// <summary>
///     Owns the generation, cancellation and loading-overlay reference for library view loads.
///     A newer view load cancels and releases the previous load immediately (so a superseded
///     filesystem scan cannot strand the overlay), and any load whose generation is no longer
///     current returns <see langword="null" /> / must not publish results.
/// </summary>
internal sealed class ViewLoadCoordinator
{
    private readonly OperationGeneration _generation = new();
    private readonly Lock _overlayLock = new();
    private readonly Action<bool, string?> _setLoadingState;
    private int _overlayCount;
    private CancellationTokenSource? _activeCts;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ViewLoadCoordinator" /> class.
    /// </summary>
    /// <param name="setLoadingState">Reports loading-overlay show/hide requests.</param>
    public ViewLoadCoordinator(Action<bool, string?> setLoadingState)
    {
        _setLoadingState = setLoadingState;
    }

    /// <summary>
    ///     Runs a user-initiated view load on the thread pool while owning one loading-overlay
    ///     reference and a cancellation source. Returns <see langword="null" /> when a newer view
    ///     load superseded this one while it was scanning.
    /// </summary>
    /// <typeparam name="T">The view result type.</typeparam>
    /// <param name="loadingMessage">The message shown on the loading overlay.</param>
    /// <param name="load">The background work; observes the supplied cancellation token.</param>
    /// <param name="beforeStart">Optional UI-thread action run before the overlay is shown.</param>
    /// <returns>The loaded result, or <see langword="null" /> when cancelled or superseded.</returns>
    public async Task<T?> RunAsync<T>(string loadingMessage, Func<CancellationToken, T> load,
        Action? beforeStart = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(load);

        var lease = Begin(loadingMessage, beforeStart);
        try
        {
            var result = await Task.Run(() => load(lease.Token), lease.Token);
            return lease.IsCurrent ? result : null;
        }
        catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
        {
            return null; // superseded by a newer view load or shutdown
        }
        finally
        {
            lease.Complete();
        }
    }

    /// <summary>
    ///     Begins a view load that needs custom UI publishing before its overlay reference is
    ///     released. The caller must call <see cref="ViewLoadLease.Complete" /> in a
    ///     <see langword="finally" /> block.
    /// </summary>
    /// <param name="loadingMessage">The message shown on the loading overlay.</param>
    /// <param name="beforeStart">Optional UI-thread action run before the overlay is shown.</param>
    /// <returns>The load lease carrying the generation and cancellation token.</returns>
    public ViewLoadLease Begin(string loadingMessage, Action? beforeStart = null)
    {
        var generation = _generation.Next();
        beforeStart?.Invoke();

        CancellationTokenSource loadCts;
        lock (_overlayLock)
        {
            // Cancel the superseded scan so it stops enumerating the filesystem, then
            // release its overlay reference. The newer load owns the single current
            // reference and its own cancellation source.
            ReleaseSupersededOverlayLocked();
            loadCts = new CancellationTokenSource();
            _activeCts = loadCts;
            _overlayCount = 1;
            _setLoadingState(true, loadingMessage);
        }

        return new ViewLoadLease(this, generation, loadCts);
    }

    /// <summary>
    ///     Starts a newer generation that supersedes any active view load without acquiring an
    ///     overlay reference itself (used by flows such as the RetroAchievements filter that
    ///     publish results under a generation but manage their own loading UI).
    /// </summary>
    /// <returns>The new generation token; compare with <see cref="IsCurrent" />.</returns>
    public long StartSupersedingOperation()
    {
        var generation = _generation.Next();
        lock (_overlayLock)
        {
            ReleaseSupersededOverlayLocked();
        }

        return generation;
    }

    /// <summary>
    ///     Starts a superseding operation that does not own the loading overlay but does own a
    ///     cancellation source, so a newer load can cancel expensive background work (for
    ///     example the RetroAchievements filter) without touching the shared overlay.
    /// </summary>
    /// <returns>A disposable operation lease carrying the generation and cancellation token.</returns>
    public ViewLoadOperation BeginSupersedingOperation()
    {
        var generation = _generation.Next();
        CancellationTokenSource cts;
        lock (_overlayLock)
        {
            ReleaseSupersededOverlayLocked();
            cts = new CancellationTokenSource();
            _activeCts = cts;
        }

        return new ViewLoadOperation(this, generation, cts);
    }

    internal void Complete(ViewLoadOperation operation)
    {
        lock (_overlayLock)
        {
            if (ReferenceEquals(_activeCts, operation.CancellationSource)) _activeCts = null;
        }

        operation.DisposeCancellationSource();
    }

    /// <summary>
    ///     Returns true when <paramref name="generation" /> is still the latest view load.
    /// </summary>
    /// <param name="generation">A token returned by <see cref="StartSupersedingOperation" />.</param>
    /// <returns>True when the operation has not been superseded.</returns>
    public bool IsCurrent(long generation)
    {
        return _generation.IsCurrent(generation);
    }

    internal void Complete(ViewLoadLease lease)
    {
        lock (_overlayLock)
        {
            if (ReferenceEquals(_activeCts, lease.CancellationSource)) _activeCts = null;

            // Only the current view load owns the overlay reference; superseded loads were
            // already released by the newer load's start.
            if (_generation.IsCurrent(lease.Generation))
            {
                _overlayCount = 0;
                _setLoadingState(false, null);
            }
        }

        lease.DisposeCancellationSource();
    }

    private void ReleaseSupersededOverlayLocked()
    {
        _activeCts?.Cancel();
        var superseded = _overlayCount;
        _overlayCount = 0;
        for (var index = 0; index < superseded; index++) _setLoadingState(false, null);
    }
}

/// <summary>
///     Represents a superseding background operation that owns a cancellation source but not
///     the loading overlay (see <see cref="ViewLoadCoordinator.BeginSupersedingOperation" />).
/// </summary>
internal sealed class ViewLoadOperation : IDisposable
{
    private readonly ViewLoadCoordinator _coordinator;
    private bool _completed;

    internal ViewLoadOperation(ViewLoadCoordinator coordinator, long generation, CancellationTokenSource cts)
    {
        _coordinator = coordinator;
        Generation = generation;
        CancellationSource = cts;
    }

    /// <summary>Gets the view-load generation of this operation.</summary>
    public long Generation { get; }

    /// <summary>Gets the cancellation token cancelled when a newer operation starts.</summary>
    public CancellationToken Token => CancellationSource.Token;

    /// <summary>
    ///     Gets whether this operation is still the latest and has not been cancelled or completed.
    /// </summary>
    public bool IsCurrent =>
        !_completed && !Token.IsCancellationRequested && _coordinator.IsCurrent(Generation);

    internal CancellationTokenSource CancellationSource { get; }

    /// <summary>Completes the operation and releases its cancellation source.</summary>
    public void Dispose()
    {
        if (_completed) return;
        _completed = true;
        _coordinator.Complete(this);
    }

    internal void DisposeCancellationSource()
    {
        CancellationSource.Dispose();
    }
}

/// <summary>
///     Represents one active view load started by <see cref="ViewLoadCoordinator.Begin" />.
/// </summary>
internal sealed class ViewLoadLease
{
    private readonly ViewLoadCoordinator _coordinator;
    private bool _completed;

    internal ViewLoadLease(ViewLoadCoordinator coordinator, long generation, CancellationTokenSource cts)
    {
        _coordinator = coordinator;
        Generation = generation;
        CancellationSource = cts;
    }

    /// <summary>Gets the view-load generation this lease belongs to.</summary>
    public long Generation { get; }

    /// <summary>Gets the cancellation token that is cancelled when a newer load starts.</summary>
    public CancellationToken Token => CancellationSource.Token;

    /// <summary>
    ///     Gets a value indicating whether this load is still the latest and has not been
    ///     cancelled or completed.
    /// </summary>
    public bool IsCurrent =>
        !_completed && !Token.IsCancellationRequested && _coordinator.IsCurrent(Generation);

    internal CancellationTokenSource CancellationSource { get; }

    /// <summary>
    ///     Releases this load's overlay reference (if still current) and disposes its
    ///     cancellation source. Safe to call more than once.
    /// </summary>
    public void Complete()
    {
        if (_completed) return;
        _completed = true;
        _coordinator.Complete(this);
    }

    internal void DisposeCancellationSource()
    {
        CancellationSource.Dispose();
    }
}
