namespace SimpleLauncher.Core.Services.Lifecycle;

/// <summary>
///     Tracks fire-and-forget background operations so the application can cancel and drain them
///     during shutdown. Unexpected task faults are logged at Error without escaping the process.
/// </summary>
public sealed class BackgroundTaskTracker : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _lock = new();
    private readonly ILogger _logger;
    private readonly List<Task> _tasks = [];
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BackgroundTaskTracker" /> class.
    /// </summary>
    /// <param name="logger">The logger used for cancellation and failure diagnostics.</param>
    public BackgroundTaskTracker(ILogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    ///     Gets the cancellation token that is cancelled when shutdown begins. Long-running
    ///     UI-affine startup work can observe this token without being moved off the UI thread.
    /// </summary>
    public CancellationToken ShutdownToken => _cts.Token;

    /// <summary>
    ///     Schedules an asynchronous operation on the thread pool and tracks it for shutdown.
    ///     Calls after disposal are ignored.
    /// </summary>
    /// <param name="description">Human-readable task description used in diagnostic logs.</param>
    /// <param name="operation">The operation to execute with the tracker cancellation token.</param>
    public void Run(string description, Func<CancellationToken, Task> operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(operation);

        lock (_lock)
        {
            if (_disposed) return;

            _tasks.RemoveAll(static task => task.IsCompleted);
            _tasks.Add(RunTrackedAsync(description, operation, _cts.Token));
        }
    }

    /// <summary>
    ///     Requests cancellation of all tracked operations.
    /// </summary>
    public void Cancel()
    {
        lock (_lock)
        {
            if (_disposed) return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Shutdown races are benign.
        }
    }

    /// <summary>
    ///     Requests cancellation and waits up to <paramref name="timeout" /> for tracked
    ///     operations to finish.
    /// </summary>
    /// <param name="timeout">The maximum time to wait for active operations.</param>
    /// <returns><c>true</c> when all tracked operations completed; otherwise <c>false</c>.</returns>
    public bool CancelAndWait(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));

        Task[] pending;
        lock (_lock)
        {
            if (_disposed) return true;

            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Shutdown races are benign.
            }

            pending = _tasks.Where(static task => !task.IsCompleted).ToArray();
        }

        if (pending.Length == 0) return true;

        try
        {
            return Task.WaitAll(pending, timeout);
        }
        catch (AggregateException ex)
        {
            _logger.Debug(ex, "Background task drain observed a fault");
            return false;
        }
    }

    /// <summary>
    ///     Cancels and releases the tracker.
    /// </summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        _cts.Dispose();
    }

    private async Task RunTrackedAsync(string description, Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Run(() => operation(cancellationToken), CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug("Background task cancelled: {Task}", description);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Background task failed: {Task}", description);
        }
    }
}
