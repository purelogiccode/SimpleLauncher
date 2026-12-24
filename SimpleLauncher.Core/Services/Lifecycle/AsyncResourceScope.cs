namespace SimpleLauncher.Core.Services.Lifecycle;

/// <summary>
///     Tracks resources acquired during an asynchronous operation and releases them in reverse
///     order of registration. Cleanup failures are logged at Debug level so one failing cleanup
///     cannot prevent the remaining resources from being released.
/// </summary>
internal sealed class AsyncResourceScope : IAsyncDisposable
{
    private readonly Stack<(string Description, Func<ValueTask> Cleanup)> _cleanup = new();
    private readonly ILogger? _logger;
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AsyncResourceScope" /> class.
    /// </summary>
    /// <param name="logger">Optional logger used for cleanup failures.</param>
    public AsyncResourceScope(ILogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    ///     Registers an asynchronous cleanup action.
    /// </summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="cleanup">The cleanup action to invoke on disposal.</param>
    public void Add(string description, Func<ValueTask> cleanup)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(cleanup);
        ThrowIfDisposed();
        _cleanup.Push((description, cleanup));
    }

    /// <summary>
    ///     Registers an asynchronous disposable resource.
    /// </summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="resource">The resource to dispose on scope disposal.</param>
    public void Add(string description, IAsyncDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        Add(description, resource.DisposeAsync);
    }

    /// <summary>
    ///     Registers a synchronous cleanup action.
    /// </summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="cleanup">The cleanup action to invoke on disposal.</param>
    public void Add(string description, Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        Add(description, () =>
        {
            cleanup();
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>
    ///     Registers a synchronous disposable resource.
    /// </summary>
    /// <param name="description">Human-readable description used when cleanup fails.</param>
    /// <param name="resource">The resource to dispose on scope disposal.</param>
    public void Add(string description, IDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        Add(description, resource.Dispose);
    }

    /// <summary>
    ///     Releases all registered resources in reverse order. Calling this method more than once
    ///     is a no-op.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        while (_cleanup.Count > 0)
        {
            var (description, cleanup) = _cleanup.Pop();
            try
            {
                await cleanup().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.Debug(ex, "Cleanup failed for {Resource}", description);
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(AsyncResourceScope));
    }
}
