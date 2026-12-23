using System.Runtime.InteropServices;

namespace SimpleLauncher.Core.Services.Lifecycle;

/// <summary>
///     Describes why a bounded poll finished.
/// </summary>
public enum PollOutcome
{
    /// <summary>The condition became true before the timeout.</summary>
    ConditionMet,

    /// <summary>The timeout elapsed before the condition became true.</summary>
    TimedOut,

    /// <summary>The abort condition became true before the condition or the timeout.</summary>
    Aborted
}

/// <summary>
///     Result of a bounded poll, including the elapsed time and the number of condition checks.
/// </summary>
/// <param name="Outcome">The reason the poll finished.</param>
/// <param name="Elapsed">How long the poll ran.</param>
/// <param name="Attempts">How many times the condition was evaluated.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct PollResult(PollOutcome Outcome, TimeSpan Elapsed, int Attempts)
{
    /// <summary>Gets whether the condition became true before the timeout.</summary>
    public bool Succeeded => Outcome == PollOutcome.ConditionMet;

    /// <summary>Gets whether the poll ended because the timeout elapsed.</summary>
    public bool TimedOut => Outcome == PollOutcome.TimedOut;

    /// <summary>Gets whether the poll ended because the abort condition became true.</summary>
    public bool Aborted => Outcome == PollOutcome.Aborted;
}

/// <summary>
///     Shared bounded polling helper for waits such as mount-point readiness, process exit
///     checks, and drive detection. The condition is evaluated immediately and then once per
///     interval until it becomes true, the timeout elapses, the abort condition becomes true, or
///     the caller cancels.
/// </summary>
public static class PollingHelper
{
    /// <summary>
    ///     Polls <paramref name="condition" /> until it returns <c>true</c>, the timeout elapses,
    ///     or <paramref name="abortCondition" /> returns <c>true</c>.
    /// </summary>
    /// <param name="condition">The condition to wait for.</param>
    /// <param name="timeout">The maximum time to wait; must be greater than zero.</param>
    /// <param name="pollInterval">The delay between checks; must be greater than zero.</param>
    /// <param name="abortCondition">Optional condition that ends the wait early as aborted.</param>
    /// <param name="timeProvider">Optional clock abstraction; defaults to <see cref="TimeProvider.System" />.</param>
    /// <param name="cancellationToken">Token used to cancel the wait.</param>
    /// <returns>The poll outcome, elapsed time, and number of attempts.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the wait.</exception>
    public static async Task<PollResult> WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        TimeSpan pollInterval,
        Func<bool>? abortCondition = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be greater than zero.");
        if (pollInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(pollInterval), pollInterval,
                "Poll interval must be greater than zero.");

        var clock = timeProvider ?? TimeProvider.System;
        var startTimestamp = clock.GetTimestamp();
        var attempts = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            attempts++;
            var elapsed = clock.GetElapsedTime(startTimestamp);

            if (condition())
                return new PollResult(PollOutcome.ConditionMet, elapsed, attempts);

            if (abortCondition?.Invoke() == true)
                return new PollResult(PollOutcome.Aborted, elapsed, attempts);

            var remaining = timeout - elapsed;
            if (remaining <= TimeSpan.Zero)
                return new PollResult(PollOutcome.TimedOut, elapsed, attempts);

            var delay = pollInterval < remaining ? pollInterval : remaining;
            await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
        }
    }
}
