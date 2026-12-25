using System.Net;
using System.Text;
using System.Text.Json;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.ParameterResolver;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="ParameterResolverService" /> using a fake <see cref="HttpMessageHandler" />
///     so no real network access is required.
/// </summary>
public class ParameterResolverServiceTests
{
    private static ParameterResolverRequest CreateRequest()
    {
        return new ParameterResolverRequest
        {
            SystemName = "NES",
            SystemFolder = "C:\\roms",
            FileFormatsToSearch = ["zip"],
            ExtractFileBeforeLaunch = true,
            FileFormatsToLaunch = ["nes"],
            GroupByFolder = false
        };
    }

    private static ParameterResolverService CreateService(HttpMessageHandler handler)
    {
        return new ParameterResolverService(new FakeHttpClientFactory(handler), TestDependencies.Logger().Object);
    }

    [Fact]
    public async Task ResolveParametersAsync_Success_ReturnsDeserializedResult()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"suggestedParameter":"-fullscreen","explanation":"Fullscreen is recommended"}""", Encoding.UTF8,
                "application/json")
        });
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("-fullscreen", result.Value.SuggestedParameter);
        Assert.Equal("Fullscreen is recommended", result.Value.Explanation);
    }

    [Fact]
    public async Task ResolveParametersAsync_NonSuccessStatus_ReturnsExternalServiceFailure()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("server exploded")
        });
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationOutcome.ExternalServiceFailure, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task ResolveParametersAsync_ClientErrorStatus_ReturnsUserError()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("invalid request")
        });
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationOutcome.UserError, result.Outcome);
    }

    [Fact]
    public async Task ResolveParametersAsync_MalformedJson_ReturnsExternalServiceFailure()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("this is not json")
        });
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationOutcome.ExternalServiceFailure, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task ResolveParametersAsync_SendsExpectedRequest()
    {
        HttpRequestMessage? capturedRequest = null;
        string? requestBody = null;
        var handler = new FakeHttpMessageHandler(request =>
        {
            capturedRequest = request;
            requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"suggestedParameter":"-x","explanation":""}""", Encoding.UTF8,
                    "application/json")
            };
        });
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest!.Method);
        Assert.Equal("/api/ParameterResolver/resolve", capturedRequest.RequestUri!.AbsolutePath);
        Assert.True(capturedRequest.Headers.Contains("X-Api-Key"));

        var json = JsonDocument.Parse(requestBody!);
        Assert.Equal("NES", json.RootElement.GetProperty("systemName").GetString());
        Assert.Equal("C:\\roms", json.RootElement.GetProperty("systemFolder").GetString());
        Assert.Equal("zip", json.RootElement.GetProperty("fileFormatsToSearch")[0].GetString());
        Assert.True(json.RootElement.GetProperty("extractFileBeforeLaunch").GetBoolean());
    }

    [Fact]
    public async Task ResolveParametersAsync_HttpRequestException_ReturnsEnvironmentUnavailable()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new HttpRequestException("connection refused"));
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationOutcome.EnvironmentUnavailable, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task ResolveParametersAsync_Timeout_ReturnsExternalServiceFailure()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new TaskCanceledException("request timed out"));
        var service = CreateService(handler);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationOutcome.ExternalServiceFailure, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task ResolveParametersAsync_PreCancelledToken_ThrowsWithoutCallingHandler()
    {
        var handler = new CancellationWaitHandler();
        var service = CreateService(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ResolveParametersAsync(CreateRequest(), cts.Token));

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task ResolveParametersAsync_CallerCancellation_Propagates()
    {
        var handler = new CancellationWaitHandler();
        var service = CreateService(handler);
        using var cts = new CancellationTokenSource();

        var task = service.ResolveParametersAsync(CreateRequest(), cts.Token);
        await handler.Started.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task)
            .WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ResolveParametersAsync_NullLogger_DoesNotThrowOnSuccess()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"suggestedParameter":"-x","explanation":""}""", Encoding.UTF8,
                "application/json")
        });
        var service = new ParameterResolverService(new FakeHttpClientFactory(handler), null!);

        var result = await service.ResolveParametersAsync(CreateRequest());

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }

    private sealed class CancellationWaitHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls { get; private set; }

        public Task Started => _started.Task;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            _started.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler = handler;

        // The real app registers the client with a BaseAddress; the service sends relative URIs
        public HttpClient CreateClient(string name)
        {
            return new HttpClient(_handler) { BaseAddress = new Uri("http://localhost") };
        }
    }
}