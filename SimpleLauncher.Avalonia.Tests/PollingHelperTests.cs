using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="PollingHelper" />: immediate success, polling until ready, timeout,
///     abort conditions, cancellation, and argument validation.
/// </summary>
public sealed class PollingHelperTests
{
    [Fact]
    public async Task WaitUntilAsync_ConditionAlreadyTrue_ReturnsSuccessImmediately()
    {
        var result = await PollingHelper.WaitUntilAsync(
            () => true,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(10));

        Assert.True(result.Succeeded);
        Assert.Equal(PollOutcome.ConditionMet, result.Outcome);
        Assert.Equal(1, result.Attempts);
    }

    [Fact]
    public async Task WaitUntilAsync_ConditionBecomesTrueAfterPolls_ReturnsSuccess()
    {
        var checks = 0;

        var result = await PollingHelper.WaitUntilAsync(
            () => ++checks >= 3,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(5));

        Assert.True(result.Succeeded);
        Assert.Equal(PollOutcome.ConditionMet, result.Outcome);
        Assert.Equal(3, result.Attempts);
    }

    [Fact]
    public async Task WaitUntilAsync_ConditionNeverTrue_ReturnsTimedOut()
    {
        var checks = 0;

        var result = await PollingHelper.WaitUntilAsync(
            () =>
            {
                checks++;
                return false;
            },
            TimeSpan.FromMilliseconds(40),
            TimeSpan.FromMilliseconds(5));

        Assert.True(result.TimedOut);
        Assert.Equal(PollOutcome.TimedOut, result.Outcome);
        Assert.True(checks > 1);
        Assert.Equal(checks, result.Attempts);
    }

    [Fact]
    public async Task WaitUntilAsync_AbortConditionTrue_ReturnsAborted()
    {
        var checks = 0;

        var result = await PollingHelper.WaitUntilAsync(
            () =>
            {
                checks++;
                return false;
            },
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(5),
            abortCondition: () => true);

        Assert.True(result.Aborted);
        Assert.Equal(PollOutcome.Aborted, result.Outcome);
        Assert.Equal(1, checks);
    }

    [Fact]
    public async Task WaitUntilAsync_ConditionWinsOverAbortCondition_ReturnsSuccess()
    {
        var result = await PollingHelper.WaitUntilAsync(
            () => true,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(5),
            abortCondition: () => true);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task WaitUntilAsync_AlreadyCancelled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PollingHelper.WaitUntilAsync(
            () => false,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(5),
            cancellationToken: cts.Token));
    }

    [Fact]
    public async Task WaitUntilAsync_CancelledDuringWait_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PollingHelper.WaitUntilAsync(
            () => false,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100),
            cancellationToken: cts.Token));
    }

    [Fact]
    public async Task WaitUntilAsync_NonPositiveTimeout_ThrowsArgumentOutOfRangeException()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PollingHelper.WaitUntilAsync(
            () => true,
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(5)));
    }

    [Fact]
    public async Task WaitUntilAsync_NonPositiveInterval_ThrowsArgumentOutOfRangeException()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PollingHelper.WaitUntilAsync(
            () => true,
            TimeSpan.FromSeconds(1),
            TimeSpan.Zero));
    }
}
