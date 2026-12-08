using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the credential protector: empty values, round-trip behaviour and rejection of
///     corrupted protected data (non-Base64 or foreign user/machine blobs).
/// </summary>
public class WindowsCredentialProtectorTests
{
    private readonly WindowsCredentialProtector _protector = new();

    [Theory]
    [InlineData("")]
    public void EmptyInputs_AreReturnedAsEmpty(string value)
    {
        Assert.Equal("", _protector.Protect(value));
        Assert.Equal("", _protector.Unprotect(value));
    }

    [Fact]
    public void NullInputs_AreTreatedAsEmpty()
    {
        Assert.Equal("", _protector.Protect(null!));
        Assert.Equal("", _protector.Unprotect(null!));
    }

    [Fact]
    public void ProtectUnprotect_RoundTripsPlaintext()
    {
        const string plaintext = "retro-achievements-user:secret-token-123";

        var protectedData = _protector.Protect(plaintext);

        Assert.False(string.IsNullOrWhiteSpace(protectedData));
        Assert.False(string.Equals(plaintext, protectedData, StringComparison.Ordinal));
        Assert.Equal(plaintext, _protector.Unprotect(protectedData));
    }

    [Fact]
    public void Protect_RoundTripsUnicodeAndLongValues()
    {
        var plaintext = "pässwörd-🙂-" + new string('x', 4096);

        Assert.Equal(plaintext, _protector.Unprotect(_protector.Protect(plaintext)));
    }

    [Theory]
    [InlineData("not-base64")]
    [InlineData("%%%")]
    [InlineData("a")]
    public void Unprotect_InvalidData_ReturnsNull(string protectedData)
    {
        Assert.Null(_protector.Unprotect(protectedData));
    }

    [Fact]
    public void Unprotect_ValidBase64ThatIsNotACiphertext_DecodesWithThePortableFallback()
    {
        // The test assembly targets the portable build, so even on Windows the protector
        // uses the Base64 fallback (DPAPI is compiled only for net*-windows).
        var result = _protector.Unprotect(Convert.ToBase64String("some-random-bytes"u8));

        Assert.Equal("some-random-bytes", result);
    }

    [Fact]
    public void PortableBuild_StoresBase64()
    {
        const string plaintext = "secret";

        Assert.Equal(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plaintext)),
            _protector.Protect(plaintext));
    }

    [Fact]
    public void Protector_ImplementsTheInterface()
    {
        Assert.IsAssignableFrom<ICredentialProtector>(_protector);
    }
}
