using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="AsyncResourceScope" />: reverse-order cleanup, fault isolation, and
///     idempotent disposal.
/// </summary>
public class AsyncResourceScopeTests
{
    [Fact]
    public async Task DisposeAsync_CleansUpRegisteredResourcesInReverseOrder()
    {
        var order = new List<string>();
        var scope = new AsyncResourceScope();
        scope.Add("first", () => order.Add("first"));
        scope.Add("second", () =>
        {
            order.Add("second");
            return ValueTask.CompletedTask;
        });

        await scope.DisposeAsync();

        Assert.Equal(["second", "first"], order);
    }

    [Fact]
    public async Task DisposeAsync_ContinuesAfterCleanupFailure()
    {
        var cleaned = false;
        var scope = new AsyncResourceScope();
        scope.Add("first", () => cleaned = true);
        scope.Add("throws", () => throw new InvalidOperationException("cleanup failed"));

        await scope.DisposeAsync();

        Assert.True(cleaned);
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_CleansUpOnlyOnce()
    {
        var count = 0;
        var scope = new AsyncResourceScope();
        scope.Add("counter", () => count++);

        await scope.DisposeAsync();
        await scope.DisposeAsync();

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Add_AfterDispose_ThrowsObjectDisposedException()
    {
        var scope = new AsyncResourceScope();
        await scope.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => scope.Add("late", () => { }));
    }
}
