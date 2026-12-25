using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.UsageStats;

/// <summary>
///     Manages sending usage and emulator launch statistics to the remote stats API with configurable endpoints and
///     authentication.
/// </summary>
public class Stats
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private string _apiKey = "";
    private bool _isApiEnabled;
    private string _statsApiUrl = "";

    /// <summary>
    ///     Initializes a new instance of the Stats class, loading API configuration from the
    ///     configuration's encoded API key.
    /// </summary>
    public Stats(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger logger)
        : this(httpClientFactory, configuration, logger, null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the Stats class using an injected API key provider.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory used for stats requests.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logger">The logger used for outcome reporting.</param>
    /// <param name="apiKeyProvider">Optional API key provider; falls back to configuration.</param>
    public Stats(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger logger,
        IApiKeyProvider? apiKeyProvider)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        LoadConfiguration(configuration, apiKeyProvider ?? new ApiKeyProvider(configuration));
    }

    private void LoadConfiguration(IConfiguration configuration, IApiKeyProvider apiKeyProvider)
    {
        try
        {
            // Read ApiKey
            _apiKey = apiKeyProvider.GetApiKey();

            if (string.IsNullOrEmpty(_apiKey)) // ApiKey is missing or empty, disable API and log locally
            {
                _isApiEnabled = false;

                // Expected configuration condition for self-builds/disabled telemetry: not a bug.
                _logger.Information(new InvalidOperationException("API Key is missing or empty in the configuration file."),
                    "Stats API Key missing");

                return;
            }

            _statsApiUrl = configuration.GetValue<string>("StatsApiUrl") ??
                           "https://www.purelogiccode.com/simplelauncher/stats/stats/";

            if (string.IsNullOrEmpty(_statsApiUrl))
            {
                _isApiEnabled = false;

                // Expected configuration condition (stats disabled): not a bug.
                _logger.Information(
                    new InvalidOperationException("Stats API URL is missing or empty in the configuration file."),
                    "Stats API URL missing");

                return;
            }

            // If we reached here, configuration is valid
            _isApiEnabled = true;
        }
        catch (Exception ex)
        {
            // Notify developer
            // Catch any other errors during loading (e.g., invalid JSON format)
            _isApiEnabled = false;
            _logger.Error(ex, "Error loading Stats API configuration from appsettings.json");
        }
    }

    /// <summary>
    ///     Call the API.
    ///     If an emulator name is provided, then it is assumed this is an emulator launch call.
    ///     If no emulator name is provided, then it is a general usage call.
    /// </summary>
    /// <param name="emulatorName">The name of the emulator (if applicable); otherwise, null.</param>
    /// <returns>The classified result of the stats call.</returns>
    internal async Task<OperationResult> CallApiAsync(string? emulatorName = null)
    {
        // Check if API is enabled before proceeding
        if (!_isApiEnabled)
        {
            // Expected condition (API key/URL not configured): not a bug, keep it out of the bug report service.
            var skipped = OperationResult.EnvironmentUnavailable("Stats API call skipped: API not enabled");
            _logger.LogOperationResult(skipped);
            return skipped;
        }

        // Determine which payload to send based on whether emulator info is provided.
        var callType = string.IsNullOrWhiteSpace(emulatorName) ? "usage" : "emulator";
        var payloadEmulatorName = string.Equals(callType, "emulator", StringComparison.Ordinal)
            ? NormalizeEmulatorName(emulatorName)
            : null;

        // Use the loaded API URL
        var result = await TryApiAsync(callType, payloadEmulatorName);
        _logger.LogOperationResult(result);
        return result;
    }

    private async Task<OperationResult> TryApiAsync(string callType, string? emulatorName)
    {
        // Check if HttpClient is initialized (should be if _isApiEnabled is true)
        if (_httpClientFactory == null)
        {
            // This indicates a logic error if _isApiEnabled is true but _httpClient is null
            return OperationResult.UnexpectedBug("Stats API call failed: HttpClient not initialized",
                new InvalidOperationException("HttpClient is null when attempting Stats API call."));
        }

        try
        {
            var httpClient = _httpClientFactory.CreateClient("StatsClient");
            if (httpClient == null)
                return OperationResult.EnvironmentUnavailable("Stats API call skipped: HttpClient unavailable");

            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

            HttpContent jsonContent;
            if (string.Equals(callType, "emulator", StringComparison.Ordinal))
            {
                // For emulator calls, send ONLY the emulatorName
                var requestData = new { emulatorName };
                var json = JsonSerializer.Serialize(requestData);
                jsonContent = new StringContent(json, Encoding.UTF8, "application/json");
            }
            else
            {
                // For general usage calls, send an empty body.
                jsonContent = new StringContent("", Encoding.UTF8, "application/json");
            }

            // Use a CancellationToken with a 20-second timeout to prevent indefinite hangs
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            // Send the POST request.
            using var response = await httpClient.PostAsync(_statsApiUrl, jsonContent, cts.Token);

            if (response.IsSuccessStatusCode)
                return OperationResult.Success("The Stats was successfully sent. API response: OK");

            // Expected condition (server-side non-success status, e.g. 5xx during
            // maintenance or 429 rate-limit): the stats call is fire-and-forget telemetry,
            // not a bug - keep it out of the bug report service.
            var errorContent = await response.Content.ReadAsStringAsync(cts.Token);
            var contextMessage = $"Stats API responded with an error.\n" +
                                 $"Status Code: '{response.StatusCode}'.\n" +
                                 $"Response Body: '{errorContent}'\n" +
                                 $"CallType: {callType}" +
                                 (string.Equals(callType, "emulator", StringComparison.Ordinal)
                                     ? $", EmulatorName: {emulatorName}"
                                     : "");
            var exception = ExpectedHttpStatus.IsExpectedExternalCondition(response.StatusCode)
                ? null
                : new HttpRequestException($"Stats API error: {response.StatusCode}");
            return OperationResult.ExternalServiceFailure(contextMessage, exception);
        }
        catch (OperationCanceledException)
        {
            // Expected condition (request timed out): not a bug, keep it out of the bug report service.
            var contextMessage = $"Stats API request timed out after 20 seconds.\n" +
                                 $"Stats API URL: '{_statsApiUrl}'.\n" +
                                 $"CallType: {callType}" +
                                 (string.Equals(callType, "emulator", StringComparison.Ordinal)
                                     ? $", EmulatorName: {emulatorName}"
                                     : "");
            return OperationResult.ExternalServiceFailure(contextMessage);
        }
        catch (HttpRequestException ex)
        {
            // Expected condition (DNS/connection/network failure): not a bug, keep it out of the bug report service.
            var contextMessage = $"Error communicating with the Stats API at '{_statsApiUrl}'.\n" +
                                 $"CallType: {callType}" +
                                 (string.Equals(callType, "emulator", StringComparison.Ordinal)
                                     ? $", EmulatorName: {emulatorName}"
                                     : "");
            return OperationResult.EnvironmentUnavailable(contextMessage, ex);
        }
        catch (Exception ex)
        {
            // Unexpected error: report it.
            var contextMessage = $"Unexpected error while using Stats API at '{_statsApiUrl}'.\n" +
                                 $"CallType: {callType}" +
                                 (string.Equals(callType, "emulator", StringComparison.Ordinal)
                                     ? $", EmulatorName: {emulatorName}"
                                     : "");
            return OperationResult.UnexpectedBug(contextMessage, ex);
        }
    }

    /// <summary>
    ///     Converts the input string to a title case (first letter of each word capitalized).
    /// </summary>
    /// <param name="input">The input string.</param>
    /// <returns>The normalized string.</returns>
    private static string NormalizeEmulatorName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        // Use CultureInfo.InvariantCulture to ensure consistent title casing regardless of user's locale
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(input.ToLowerInvariant());
    }
}