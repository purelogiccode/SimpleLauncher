using Moq;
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
        Assert.NotEqual(plaintext, protectedData);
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
    public void Unprotect_ValidBase64ButNotOurCiphertext_ReturnsNullOrThrowsNothing()
    {
        // On Windows this is valid Base64 but not a DPAPI blob (decryption fails -> null).
        // On the portable fallback it decodes to arbitrary text, which is acceptable.
        var result = _protector.Unprotect(Convert.ToBase64String("some-random-bytes"u8));

        if (OperatingSystem.IsWindows())
            Assert.Null(result);
        else
            Assert.Equal("some-random-bytes", result);
    }

    [Fact]
    public void PortableFallback_StoresBase64OnNonWindows()
    {
        if (OperatingSystem.IsWindows()) return;

        const string plaintext = "secret";

        Assert.Equal(Convert.ToBase64String("secret"u8), _protector.Protect(plaintext));
    }

    [Fact]
    public void Protector_ImplementsTheInterface()
    {
        Assert.IsAssignableFrom<ICredentialProtector>(_protector);
    }

    [Fact]
    public void ProtectedValues_DifferBetweenCallsOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;

        // DPAPI output is not deterministic; this guards against an accidental plaintext pass-through.
        var first = _protector.Protect("same-value");
        var second = _protector.Protect("same-value");

        Assert.False(string.IsNullOrWhiteSpace(first));
        Assert.False(string.IsNullOrWhiteSpace(second));
        Assert.NotEqual("same-value", first);
        Assert.Equal("same-value", _protector.Unprotect(first));
        Assert.Equal("same-value", _protector.Unprotect(second));
    }
}
