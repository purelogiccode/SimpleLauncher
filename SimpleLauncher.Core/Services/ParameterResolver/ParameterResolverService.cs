using System.Text;
using System.Text.Json;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Core.Services.ParameterResolver;

/// <summary>
///     Resolves emulator launch parameters by calling a remote API endpoint with the system and emulator context.
/// </summary>
public class ParameterResolverService : IParameterResolverService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private readonly IApiKeyProvider? _apiKeyProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParameterResolverService" /> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory for making API requests.</param>
    /// <param name="logErrors">The logger instance for error logging.</param>
    /// <param name="apiKeyProvider">Optional API key provider used for the request header.</param>
    public ParameterResolverService(IHttpClientFactory httpClientFactory, ILogger logErrors,
        IApiKeyProvider? apiKeyProvider = null)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logErrors;
        _apiKeyProvider = apiKeyProvider;
    }

    /// <summary>
    ///     Sends a parameter resolution request to the remote API and returns the resolved parameters.
    /// </summary>
    /// <param name="request">The request containing system name, emulator name, and ROM file information.</param>
    /// <param name="cancellationToken">A token that cancels the HTTP request.</param>
    /// <returns>The classified result carrying the resolved parameters on success.</returns>
    public async Task<OperationResult<ParameterResolverResult>> ResolveParametersAsync(
        ParameterResolverRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var apiKey = _apiKeyProvider?.GetApiKey() ?? "";
        var client = _httpClientFactory.CreateClient("ParameterResolverClient");

        var jsonContent = JsonSerializer.Serialize(request, JsonOptions);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/ParameterResolver/resolve");
        httpRequest.Headers.Add("X-Api-Key", apiKey);
        httpRequest.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

        string responseBody;
        bool success;
        int statusCode;
        try
        {
            // Bound the call so a black-holed API cannot hang the launch flow forever (CORE-20).
            // The response is disposed before returning (CORE-19); only the body and
            // status are captured for use below.
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await client.SendAsync(httpRequest, cts.Token);
            responseBody = await response.Content.ReadAsStringAsync(cts.Token);
            success = response.IsSuccessStatusCode;
            statusCode = (int)response.StatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            return LogAndReturn(OperationResult<ParameterResolverResult>.FromFailure(
                OperationResult.ExternalServiceFailure("ParameterResolver API timed out", ex)));
        }
        catch (HttpRequestException ex)
        {
            // Network failure (unreachable host): an expected external-service condition, not a bug.
            return LogAndReturn(OperationResult<ParameterResolverResult>.FromFailure(
                OperationResult.EnvironmentUnavailable("ParameterResolver API unreachable", ex)));
        }

        if (success)
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ParameterResolverResult>(responseBody, JsonOptions);
                if (parsed is null)
                {
                    return LogAndReturn(OperationResult<ParameterResolverResult>.FromFailure(
                        OperationResult.ExternalServiceFailure("ParameterResolver API returned an empty response")));
                }

                return OperationResult<ParameterResolverResult>.Success(parsed);
            }
            catch (JsonException ex)
            {
                // The API returned a 200 with an unparseable body; an external-service condition,
                // not a bug. Log at Information so it is never reported as a bug.
                return LogAndReturn(OperationResult<ParameterResolverResult>.FromFailure(
                    OperationResult.ExternalServiceFailure("ParameterResolver API returned malformed JSON", ex)));
            }
        }

        var apiException =
            new InvalidOperationException($"ParameterResolver API returned {statusCode}: {responseBody}");
        // A non-success response (e.g. 400 validation errors from empty user input) is an expected
        // user-error condition; log at Information so it is never reported as a bug.
        var outcome = statusCode is >= 400 and < 500
            ? OperationResult.UserError("ParameterResolver API error", apiException)
            : OperationResult.ExternalServiceFailure("ParameterResolver API error", apiException);
        return LogAndReturn(OperationResult<ParameterResolverResult>.FromFailure(outcome));
    }

    private OperationResult<ParameterResolverResult> LogAndReturn(
        OperationResult<ParameterResolverResult> result)
    {
        if (_logger is not null) _logger.LogOperationResult(result);
        return result;
    }
}