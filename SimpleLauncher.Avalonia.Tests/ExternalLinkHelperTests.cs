using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the URL safety check used before opening external links: only absolute HTTP(S)
///     URLs may reach the platform launcher or shell.
/// </summary>
public class ExternalLinkHelperTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/path?query=1")]
    [InlineData("HTTPS://EXAMPLE.COM")]
    [InlineData("  https://example.com  ")]
    [InlineData("https://localhost:5000/api")]
    public void IsSafeHttpUrl_AcceptsAbsoluteHttpAndHttps(string url)
    {
        Assert.True(ExternalLinkHelper.IsSafeHttpUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    [InlineData("/relative/path")]
    [InlineData("file:///C:/Windows/System32")]
    [InlineData("ftp://example.com/file")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("mailto:test@example.com")]
    [InlineData("steam://run/1")]
    [InlineData("C:\\Windows\\notepad.exe")]
    public void IsSafeHttpUrl_RejectsEverythingElse(string? url)
    {
        Assert.False(ExternalLinkHelper.IsSafeHttpUrl(url));
    }

    [Fact]
    public async Task TryOpenUrlAsync_UnsafeUrl_ReturnsFalseWithoutOpening()
    {
        Assert.False(await ExternalLinkHelper.TryOpenUrlAsync("javascript:alert(1)", null));
        Assert.False(await ExternalLinkHelper.TryOpenUrlAsync(null, null));
        Assert.False(await ExternalLinkHelper.TryOpenUrlAsync("", null));
    }

    [Fact]
    public async Task TryOpenFolderAsync_MissingFolder_ReturnsFalse()
    {
        var missing = Path.Combine(Path.GetTempPath(), "sl-missing-" + Guid.NewGuid().ToString("N"));

        Assert.False(await ExternalLinkHelper.TryOpenFolderAsync(missing, null));
        Assert.False(await ExternalLinkHelper.TryOpenFolderAsync(null, null));
        Assert.False(await ExternalLinkHelper.TryOpenFolderAsync("", null));
    }
}
