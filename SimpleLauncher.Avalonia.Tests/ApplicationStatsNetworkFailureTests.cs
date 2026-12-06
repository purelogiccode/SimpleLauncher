using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Configuration;
using Moq;
using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Avalonia.Services.UsageStats;
using SimpleLauncher.Core;
using SimpleLauncher.Core.Services.UsageStats;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     This collection must never run in parallel with other test classes: its tests
///     mutate the static <see cref="App.ServiceProvider" /> (installed via reflection),
///     which leaks across test classes while the static lives.
/// </summary>
[CollectionDefinition(nameof(NetworkFailureLogging), DisableParallelization = true)]
public sealed class NetworkFailureLogging;

/// <summary>
///     Regression tests for bug #67150: a DNS failure ("Hôte inconnu") during a stats API
///     call used to be logged at Error, so every offline launch sent a bug report to the
///     live API. Network failures are expected external conditions and must be logged at
///     Information only — never Warning/Error — so the bug report service stays silent.
/// </summary>
[Collection(nameof(NetworkFailureLogging))]
public class ApplicationStatsNetworkFailureTests
{
    [Fact]
    public async Task ApplicationStats_DnsFailure_IsLoggedAtInformation_NotAsBug()
    {
        AppConstants.InitializeApiKey(EncodeApiKey("test-key"));

        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new DnsFailureHandler()));

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(provider => provider.GetService(typeof(IHttpClientFactory)))
            .Returns(httpClientFactory.Object);
        serviceProvider.Setup(provider => provider.GetService(typeof(ILogger))).Returns(logger);
        SetAppServiceProvider(serviceProvider.Object);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["StatsApiUrl2"] = "https://www.purelogiccode.com/ApplicationStats/stats"
            })
            .Build();

        try
        {
            await ApplicationStats.CallApplicationStatsAsync(configuration, logger);

            Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
            Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information);
        }
        finally
        {
            SetAppServiceProvider(null!);
        }
    }

    [Fact]
    public async Task CoreStats_DnsFailure_IsLoggedAtInformation_NotAsBug()
    {
        AppConstants.InitializeApiKey(EncodeApiKey("test-key"));

        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new DnsFailureHandler()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["StatsApiUrl"] = "https://www.purelogiccode.com/simplelauncher/stats/stats/"
            })
            .Build();

        var stats = new Stats(httpClientFactory.Object, configuration, logger);
        await stats.CallApiAsync();

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information);
    }

    /// <summary>
    ///     Regression test for bug #67164: a 20-second stats API timeout used to be logged at
    ///     Warning in 5.6.1.0, so a slow connection reported a bug on every emulator launch.
    ///     Timeouts are expected conditions and must be logged at Information only.
    /// </summary>
    [Fact]
    public async Task CoreStats_Timeout_IsLoggedAtInformation_NotAsBug()
    {
        AppConstants.InitializeApiKey(EncodeApiKey("test-key"));

        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new TimeoutHandler()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["StatsApiUrl"] = "https://www.purelogiccode.com/simplelauncher/stats/stats/"
            })
            .Build();

        var stats = new Stats(httpClientFactory.Object, configuration, logger);
        await stats.CallApiAsync();

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e => e.Level == LogEventLevel.Information);
    }

    /// <summary>
    ///     Regression test for bugs #69013, #69298 and #69611: a 429 rate-limit response from
    ///     the stats API used to be logged at Error, so every launch during a rate-limit
    ///     window sent a bug report. Rate limits are expected external conditions and must be
    ///     logged at Information only — without an exception object that makes the event look
    ///     like an application defect.
    /// </summary>
    [Fact]
    public async Task CoreStats_RateLimitResponse_IsLoggedAtInformation_NotAsBug()
    {
        AppConstants.InitializeApiKey(EncodeApiKey("test-key"));

        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new RateLimitHandler()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["StatsApiUrl"] = "https://www.purelogiccode.com/simplelauncher/stats/stats/"
            })
            .Build();

        var stats = new Stats(httpClientFactory.Object, configuration, logger);
        await stats.CallApiAsync();

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        var infoEvent = Assert.Single(sink.Events, static e => e.Level == LogEventLevel.Information);
        Assert.Null(infoEvent.Exception);

        var message = infoEvent.RenderMessage();
        Assert.Contains("Status Code: 'TooManyRequests'", message, StringComparison.Ordinal);
        Assert.Contains("CallType: usage", message, StringComparison.Ordinal);
        Assert.Contains("Rate limit exceeded", message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Regression test for bugs #69675, #69680, #69681, #69685, #69688 and #69689: emulator
    ///     launch stats reported a 429 and a duplicate "API request failed." error from 3.12.0.0,
    ///     so every OpenMSX launch during a rate-limit window filed two bug reports. The current
    ///     stats path must emit exactly one Information event for the emulator call — no Warning
    ///     and no second report-generating event.
    /// </summary>
    [Fact]
    public async Task CoreStats_EmulatorRateLimitResponse_LogsSingleInformationEvent_NotABug()
    {
        AppConstants.InitializeApiKey(EncodeApiKey("test-key"));

        var sink = new CaptureSink();
        var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new RateLimitHandler()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["StatsApiUrl"] = "https://www.purelogiccode.com/simplelauncher/stats/stats/"
            })
            .Build();

        var stats = new Stats(httpClientFactory.Object, configuration, logger);
        await stats.CallApiAsync("Openmsx");

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        var infoEvent = Assert.Single(sink.Events);
        Assert.Equal(LogEventLevel.Information, infoEvent.Level);
        Assert.Null(infoEvent.Exception);

        var message = infoEvent.RenderMessage();
        Assert.Contains("Status Code: 'TooManyRequests'", message, StringComparison.Ordinal);
        Assert.Contains("CallType: emulator", message, StringComparison.Ordinal);
        Assert.Contains("EmulatorName: Openmsx", message, StringComparison.Ordinal);
        Assert.DoesNotContain("API request failed.", message, StringComparison.Ordinal);
    }

    private static void SetAppServiceProvider(IServiceProvider? provider)
    {
        var property = typeof(App).GetProperty(nameof(App.ServiceProvider), BindingFlags.Static | BindingFlags.Public);
        Assert.NotNull(property);
        var setter = property.GetSetMethod(true);
        Assert.NotNull(setter);
        setter.Invoke(null, [provider]);
    }

    private static string EncodeApiKey(string apiKey)
    {
        var encodedOnce = Convert.ToBase64String(Encoding.UTF8.GetBytes(apiKey));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(encodedOnce));
    }

    /// <summary>
    ///     Simulates the "Hôte inconnu" DNS failure from bug #67150: an HttpRequestException
    ///     wrapping a SocketException (WSAHOST_NOT_FOUND).
    /// </summary>
    private sealed class DnsFailureHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var inner = new SocketException(11001, "Hôte inconnu");
            throw new HttpRequestException("Hôte inconnu. (www.purelogiccode.com:443)", inner);
        }
    }

    /// <summary>
    ///     Simulates a stats API timeout: the request is cancelled after 20 seconds, which
    ///     surfaces as an OperationCanceledException (TaskCanceledException) in the caller.
    /// </summary>
    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    /// <summary>
    ///     Simulates the 429 rate-limit response from bug #69013, including the API's
    ///     <c>{"error":"Rate limit exceeded"}</c> body.
    /// </summary>
    private sealed class RateLimitHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":\"Rate limit exceeded\"}")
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