using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Services.UsageStats;

/// <summary>
///     Sends anonymous application usage statistics to the remote stats API.
///     Avalonia port of the WPF ApplicationStats static class.
/// </summary>
internal static class ApplicationStats
{
    /// <summary>Asynchronously sends application version statistics to the remote API.</summary>
    /// <returns>The classified result of the ApplicationStats call.</returns>
    public static async Task<OperationResult> CallApplicationStatsAsync(IConfiguration configuration,
        ILogger logErrors, IHttpClientFactory httpClientFactory)
    {
        OperationResult result;
        try
        {
            var apiKey = AppConstants.GetApiKey();
            var statsUrl = configuration.GetValue<string>("StatsApiUrl2") ??
                           "https://www.purelogiccode.com/ApplicationStats/stats";
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";

            using var client = httpClientFactory.CreateClient("StatsClient");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var payload = new { applicationId = "simplelauncher", version };
            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            // Use a CancellationToken with a 20-second timeout to prevent indefinite hangs
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            using var response = await client.PostAsync(statsUrl, content, cts.Token);
            if (response.IsSuccessStatusCode)
            {
                result = OperationResult.Success();
            }
            else if (ExpectedHttpStatus.IsExpectedExternalCondition(response.StatusCode))
            {
                // Expected condition (rate limit or hosting/WAF block): not a bug, keep it
                // out of the bug report service.
                result = OperationResult.ExternalServiceFailure(
                    $"ApplicationStats API returned: {response.StatusCode} (expected external condition)");
            }
            else
            {
                result = OperationResult.ExternalServiceFailure(
                    $"ApplicationStats API returned: {response.StatusCode}",
                    new HttpRequestException($"ApplicationStats API returned: {response.StatusCode}"));
            }
        }
        catch (OperationCanceledException)
        {
            result = OperationResult.ExternalServiceFailure("ApplicationStats API call timed out");
        }
        catch (Exception ex)
        {
            // DNS/connection failures are expected network conditions (offline, DNS down,
            // TLS errors) — log at Information, not as a bug. Only unexpected exceptions
            // are reported.
            result = ex is HttpRequestException or SocketException
                ? OperationResult.EnvironmentUnavailable($"ApplicationStats API call failed: {ex.Message}", ex)
                : OperationResult.UnexpectedBug($"ApplicationStats API call failed: {ex.Message}", ex);
        }

        logErrors.LogOperationResult(result);
        return result;
    }
}