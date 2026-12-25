using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Moq;
using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.UsageStats;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for bugs #70730-70737: the stats API answered HTTP 429
///     ("Rate limit exceeded") and the expected rate-limit condition was filed as a bug.
///     It must stay at Information so the bug-report sink never sees it.
/// </summary>
public class StatsApiReportingTests
{
    /// <summary>
    ///     A rate-limited stats call is an expected external condition, not an application defect.
    /// </summary>
    [Fact]
    public async Task CoreStats_TooManyRequests_IsLoggedAtInformation_NotAsBug()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new RateLimitHandler()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ApiKey"] = EncodeApiKey("test-key"),
                ["StatsApiUrl"] = "https://example.test/stats"
            })
            .Build();

        var stats = new Stats(httpClientFactory.Object, configuration, logger);

        var result = await stats.CallApiAsync("Xeni(A)");

        Assert.Equal(OperationOutcome.ExternalServiceFailure, result.Outcome);
        Assert.Null(result.Exception);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information &&
                                                 e.RenderMessage().Contains(
                                                     "Stats API responded with an error",
                                                     StringComparison.Ordinal));
    }

    [Fact]
    public void Stats_MissingConfiguration_IsLoggedAtInformation_NotAsBug()
    {
        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var httpClientFactory = new Mock<IHttpClientFactory>();
        var configuration = new ConfigurationBuilder().Build();

        _ = new Stats(httpClientFactory.Object, configuration, logger);

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information &&
                                                 e.RenderMessage().Contains("Stats API Key missing",
                                                     StringComparison.Ordinal));
    }

    private static string EncodeApiKey(string apiKey)
    {
        var encodedOnce = Convert.ToBase64String(Encoding.UTF8.GetBytes(apiKey));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(encodedOnce));
    }

    /// <summary>Simulates the 429 response from bugs #70730-70737.</summary>
    private sealed class RateLimitHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":\"Rate limit exceeded\"}"),
            });
        }
    }

    /// <summary>Serilog sink that records every emitted event for level assertions.</summary>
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
