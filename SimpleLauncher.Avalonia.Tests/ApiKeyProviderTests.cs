using System.Text;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="ApiKeyProvider" />: decoding the configured key into an immutable
///     provider instead of process-wide mutable state.
/// </summary>
public sealed class ApiKeyProviderTests
{
    private static string EncodeApiKey(string apiKey)
    {
        var encodedOnce = Convert.ToBase64String(Encoding.UTF8.GetBytes(apiKey));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(encodedOnce));
    }

    [Fact]
    public void GetApiKey_ValidConfiguration_DecodesKey()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ApiKey"] = EncodeApiKey("test-key")
            })
            .Build();

        var provider = new ApiKeyProvider(configuration);

        Assert.Equal("test-key", provider.GetApiKey());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64")]
    public void GetApiKey_MissingOrMalformedValue_ReturnsEmptyString(string? encodedKey)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ApiKey"] = encodedKey
            })
            .Build();

        var provider = new ApiKeyProvider(configuration);

        Assert.Equal("", provider.GetApiKey());
    }

    [Fact]
    public void Decode_DoubleEncodedKey_ReturnsPlaintext()
    {
        Assert.Equal("secret", ApiKeyProvider.Decode(EncodeApiKey("secret")));
    }
}
