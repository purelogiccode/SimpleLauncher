using System.Text;
using Microsoft.Extensions.Configuration;

namespace SimpleLauncher.Core.Services;

/// <summary>
///     Provides the decoded application API key used by remote services.
/// </summary>
public interface IApiKeyProvider
{
    /// <summary>
    ///     Gets the decoded application API key, or an empty string when none is configured.
    /// </summary>
    /// <returns>The plaintext API key, or an empty string.</returns>
    string GetApiKey();
}

/// <summary>
///     Immutable API-key provider: decodes the double Base64-encoded key from the application
///     configuration once at construction time instead of storing it in process-wide mutable state.
/// </summary>
public sealed class ApiKeyProvider : IApiKeyProvider
{
    private readonly string _apiKey;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ApiKeyProvider" /> class from configuration.
    /// </summary>
    /// <param name="configuration">The application configuration containing the encoded "ApiKey" entry.</param>
    public ApiKeyProvider(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _apiKey = Decode(configuration["ApiKey"]);
    }

    /// <inheritdoc />
    public string GetApiKey() => _apiKey;

    /// <summary>
    ///     Decodes a double Base64-encoded API key. Invalid or missing values decode to an empty string.
    /// </summary>
    /// <param name="encodedApiKey">The double Base64-encoded API key, or null/empty.</param>
    /// <returns>The decoded API key, or an empty string when decoding fails.</returns>
    public static string Decode(string? encodedApiKey)
    {
        if (string.IsNullOrEmpty(encodedApiKey)) return "";

        try
        {
            var decodedOnce = Encoding.UTF8.GetString(Convert.FromBase64String(encodedApiKey));
            return Encoding.UTF8.GetString(Convert.FromBase64String(decodedOnce));
        }
        catch (FormatException)
        {
            return "";
        }
    }
}
