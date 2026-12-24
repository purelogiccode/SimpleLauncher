using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Test <see cref="IDispatcherService" /> that queues posted actions so tests can verify
///     UI-thread marshaling without a real UI dispatcher.
/// </summary>
internal sealed class RecordingDispatcherService : IDispatcherService
{
    private readonly Queue<Action> _posted = new();

    /// <summary>Gets the number of actions posted through <see cref="Post" />.</summary>
    public int PostedCount { get; private set; }

    /// <summary>Gets or sets whether <see cref="CheckAccess" /> reports being on the UI thread.</summary>
    public bool Access { get; set; }

    /// <inheritdoc />
    public bool CheckAccess() => Access;

    /// <inheritdoc />
    public void Post(Action action)
    {
        PostedCount++;
        _posted.Enqueue(action);
    }

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task InvokeAsync(Func<Task> func) => func();

    /// <inheritdoc />
    public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());

    /// <inheritdoc />
    public void Invoke(Action action) => action();

    /// <summary>Runs all queued posted actions in FIFO order.</summary>
    public void RunAll()
    {
        while (_posted.Count > 0) _posted.Dequeue()();
    }
}
