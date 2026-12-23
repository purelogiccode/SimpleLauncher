using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the Core operation-result model and its boundary logging policy.
/// </summary>
public class OperationResultTests
{
    [Fact]
    public void Factories_SetOutcomeAndFlags()
    {
        Assert.True(OperationResult.Success("done").IsSuccess);
        Assert.Equal(OperationOutcome.UserError, OperationResult.UserError("bad input").Outcome);
        Assert.Equal(OperationOutcome.EnvironmentUnavailable,
            OperationResult.EnvironmentUnavailable("missing").Outcome);
        Assert.Equal(OperationOutcome.ExternalServiceFailure,
            OperationResult.ExternalServiceFailure("rate limited").Outcome);
        var bug = OperationResult.UnexpectedBug("boom", new InvalidOperationException("boom"));
        Assert.True(bug.IsUnexpectedBug);
        Assert.IsType<InvalidOperationException>(bug.Exception);
    }

    [Fact]
    public void GenericResult_CarriesValueOnSuccess()
    {
        var result = OperationResult<int>.Success(42, "found");

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.Equal("found", result.Message);
    }

    [Fact]
    public void GenericFromFailure_RejectsSuccessResult()
    {
        Assert.Throws<ArgumentException>(() =>
            OperationResult<int>.FromFailure(OperationResult.Success()));
    }

    [Fact]
    public void GenericFromFailure_PreservesOutcomeMessageAndException()
    {
        var exception = new InvalidOperationException("failed");
        var failure = OperationResult.ExternalServiceFailure("upstream failed", exception);

        var generic = OperationResult<int>.FromFailure(failure);

        Assert.Equal(OperationOutcome.ExternalServiceFailure, generic.Outcome);
        Assert.Equal("upstream failed", generic.Message);
        Assert.Same(exception, generic.Exception);
        Assert.Equal(0, generic.Value);
    }

    [Fact]
    public void LogOperationResult_LogsExpectedAtInformationOrBelowAndBugsAtError()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(sink).CreateLogger();

        logger.LogOperationResult(OperationResult.Success("ok"));
        logger.LogOperationResult(OperationResult.UserError("user error"));
        logger.LogOperationResult(OperationResult.EnvironmentUnavailable("missing file"));
        logger.LogOperationResult(OperationResult.ExternalServiceFailure("rate limited"));
        logger.LogOperationResult(OperationResult.UnexpectedBug("boom", new InvalidOperationException("boom")));

        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Debug && e.RenderMessage().Contains("ok", StringComparison.Ordinal));
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Information &&
            e.RenderMessage().Contains("user error", StringComparison.Ordinal));
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Information &&
            e.RenderMessage().Contains("missing file", StringComparison.Ordinal));
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Information &&
            e.RenderMessage().Contains("rate limited", StringComparison.Ordinal));
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Error && e.RenderMessage().Contains("boom", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, static e =>
            e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("user error", StringComparison.Ordinal));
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
