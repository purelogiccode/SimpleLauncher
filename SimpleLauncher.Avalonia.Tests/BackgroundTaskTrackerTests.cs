using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="BackgroundTaskTracker" />: task execution, cancellation, draining,
///     and fault isolation.
/// </summary>
public class BackgroundTaskTrackerTests
{
    [Fact]
    public async Task Run_ExecutesOperationAndLogsUnexpectedFault()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();
        using var tracker = new BackgroundTaskTracker(logger);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        tracker.Run("failing background work", async _ =>
        {
            started.SetResult();
            await release.Task;
            throw new InvalidOperationException("unexpected");
        });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();
        Assert.True(tracker.CancelAndWait(TimeSpan.FromSeconds(5)));

        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Error &&
                                                 e.RenderMessage().Contains("failing background work",
                                                     StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelAndWait_CancelsRunningOperationAndReturnsWhenDrained()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();
        using var tracker = new BackgroundTaskTracker(logger);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        tracker.Run("cancellable work", async ct =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(tracker.CancelAndWait(TimeSpan.FromSeconds(5)));
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Debug &&
                                                 e.RenderMessage().Contains("cancellable work",
                                                     StringComparison.Ordinal));
    }

    [Fact]
    public void Run_AfterDispose_IsIgnored()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();
        var tracker = new BackgroundTaskTracker(logger);
        var executed = false;

        tracker.Dispose();
        tracker.Run("ignored work", _ =>
        {
            executed = true;
            return Task.CompletedTask;
        });

        Assert.False(executed);
    }

    private sealed class CaptureSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent)
        {
            lock (Events)
            {
                Events.Add(logEvent);
            }
        }
    }
}
