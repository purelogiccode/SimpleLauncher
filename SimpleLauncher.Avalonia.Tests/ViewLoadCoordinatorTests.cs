using SimpleLauncher.Avalonia.Services.ViewLoad;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Unit tests for <see cref="ViewLoadCoordinator" />, the extracted owner of view-load
///     generation, cancellation, and loading-overlay reference bookkeeping.
/// </summary>
public class ViewLoadCoordinatorTests
{
    [Fact]
    public async Task RunAsync_ShowsOverlayRunsWorkAndReleasesOverlay()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            lock (calls) calls.Add((isLoading, message));
        });

        var result = await coordinator.RunAsync("Loading games...", _ => "loaded");

        Assert.Equal("loaded", result);
        Assert.Collection(calls,
            call =>
            {
                Assert.True(call.IsLoading);
                Assert.Equal("Loading games...", call.Message);
            },
            call =>
            {
                Assert.False(call.IsLoading);
                Assert.Null(call.Message);
            });
    }

    [Fact]
    public async Task RunAsync_RunsBeforeStartBeforeShowingOverlay()
    {
        var events = new List<string>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            lock (events) events.Add(isLoading ? $"show:{message}" : "hide");
        });

        var result = await coordinator.RunAsync("load", _ => "ok", () =>
        {
            lock (events) events.Add("before");
        });

        Assert.Equal("ok", result);
        Assert.Equal(["before", "show:load", "hide"], events);
    }

    [Fact]
    public async Task RunAsync_NewerLoadSupersedesOlder_CancelsItAndReturnsNullForStaleResult()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            lock (calls) calls.Add((isLoading, message));
        });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken oldToken = default;

        var olderTask = coordinator.RunAsync("old", ct =>
        {
            oldToken = ct;
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return "old";
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var newerResult = await coordinator.RunAsync("new", _ => "new");
        Assert.Equal("new", newerResult);
        Assert.True(oldToken.IsCancellationRequested);

        release.TrySetResult();
        Assert.Null(await olderTask);

        Assert.Equal(4, calls.Count);
        Assert.True(calls[0].IsLoading);
        Assert.Equal("old", calls[0].Message);
        Assert.False(calls[1].IsLoading);
        Assert.True(calls[2].IsLoading);
        Assert.Equal("new", calls[2].Message);
        Assert.False(calls[3].IsLoading);
    }

    [Fact]
    public async Task RunAsync_LoadObservingCancellation_ReturnsNullWhenSuperseded()
    {
        var coordinator = new ViewLoadCoordinator((_, _) => { });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var olderTask = coordinator.RunAsync("old", ct =>
        {
            entered.TrySetResult();
            ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            ct.ThrowIfCancellationRequested();
            return "old";
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await coordinator.RunAsync("new", _ => "new");

        Assert.Null(await olderTask);
    }

    [Fact]
    public void Begin_CompleteAfterSuperseded_DoesNotReleaseNewerOverlay()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            calls.Add((isLoading, message));
        });
        var beforeStartCount = 0;

        var first = coordinator.Begin("one", () => beforeStartCount++);
        Assert.Equal(1, beforeStartCount);
        Assert.True(first.IsCurrent);

        var second = coordinator.Begin("two");
        Assert.False(first.IsCurrent);
        Assert.True(first.Token.IsCancellationRequested);
        Assert.True(second.IsCurrent);

        first.Complete();
        Assert.True(second.IsCurrent);

        second.Complete();
        second.Complete(); // idempotent

        Assert.Equal(4, calls.Count);
        Assert.True(calls[0].IsLoading);
        Assert.Equal("one", calls[0].Message);
        Assert.False(calls[1].IsLoading);
        Assert.True(calls[2].IsLoading);
        Assert.Equal("two", calls[2].Message);
        Assert.False(calls[3].IsLoading);
    }

    [Fact]
    public void StartSupersedingOperation_CancelsActiveLeaseWithoutAcquiringOverlay()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            calls.Add((isLoading, message));
        });
        var lease = coordinator.Begin("one");

        var generation = coordinator.StartSupersedingOperation();

        Assert.True(lease.Token.IsCancellationRequested);
        Assert.False(lease.IsCurrent);
        Assert.True(coordinator.IsCurrent(generation));
        lease.Complete();

        var nextGeneration = coordinator.StartSupersedingOperation();
        Assert.False(coordinator.IsCurrent(generation));
        Assert.True(coordinator.IsCurrent(nextGeneration));
        Assert.Equal(2, calls.Count);
        Assert.True(calls[0].IsLoading);
        Assert.False(calls[1].IsLoading);
    }

    [Fact]
    public void BeginSupersedingOperation_CancelsPreviousTokenAndOwnsCancellationWithoutOverlay()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            calls.Add((isLoading, message));
        });

        using var first = coordinator.BeginSupersedingOperation();
        Assert.True(first.IsCurrent);
        Assert.False(first.Token.IsCancellationRequested);

        using var second = coordinator.BeginSupersedingOperation();
        Assert.True(first.Token.IsCancellationRequested);
        Assert.False(first.IsCurrent);
        Assert.True(second.IsCurrent);
        Assert.False(second.Token.IsCancellationRequested);

        using var third = coordinator.BeginSupersedingOperation();
        Assert.True(second.Token.IsCancellationRequested);
        Assert.False(second.IsCurrent);
        Assert.True(third.IsCurrent);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task RunAsync_WhenLoadThrows_ReleasesOverlayAndPropagates()
    {
        var calls = new List<(bool IsLoading, string? Message)>();
        var coordinator = new ViewLoadCoordinator((isLoading, message) =>
        {
            lock (calls) calls.Add((isLoading, message));
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.RunAsync<string>("fail", _ => throw new InvalidOperationException("boom")));

        Assert.Equal(2, calls.Count);
        Assert.True(calls[0].IsLoading);
        Assert.False(calls[1].IsLoading);
    }
}
