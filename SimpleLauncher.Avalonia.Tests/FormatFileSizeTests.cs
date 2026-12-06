using SimpleLauncher.Core.Services.DownloadService;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the FormatFileSize utility covering MB formatting and human-readable file size formatting.
/// </summary>
public class FormatFileSizeTests
{
    /// <summary>
    ///     Verifies that FormatToMb returns the expected MB string for various byte values.
    /// </summary>
    /// <param name="bytes">The size in bytes to format.</param>
    /// <param name="expected">The expected MB-formatted string.</param>
    [Theory]
    [InlineData(0, "0.00 MB")]
    [InlineData(1, "0.00 MB")]
    [InlineData(512 * 1024, "0.50 MB")]
    [InlineData(1024 * 1024, "1.00 MB")]
    [InlineData(2 * 1024 * 1024, "2.00 MB")]
    [InlineData(1536 * 1024, "1.50 MB")]
    [InlineData(1048576 * 5, "5.00 MB")]
    [InlineData(1024L * 1024 * 1024, "1024.00 MB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5120.00 MB")]
    public void FormatToMbReturnsExpected(long bytes, string expected)
    {
        var result = FormatFileSize.FormatToMb(bytes);
        Assert.Equal(expected, result);
    }

    /// <summary>
    ///     Verifies that FormatToHumanReadable returns the expected string with appropriate unit suffixes.
    /// </summary>
    /// <param name="bytes">The size in bytes to format.</param>
    /// <param name="expected">The expected human-readable string including the unit suffix.</param>
    [Theory]
    [InlineData(0, "0.00 B")]
    [InlineData(1, "1.00 B")]
    [InlineData(500, "500.00 B")]
    [InlineData(512, "512.00 B")]
    [InlineData(1023, "1023.00 B")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1025, "1.00 KB")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(1024 * 1024, "1.00 MB")]
    [InlineData((1024 * 1024) + 1, "1.00 MB")]
    [InlineData(1536 * 1024, "1.50 MB")]
    [InlineData(1024L * 1024 * 1024, "1.00 GB")]
    [InlineData((1024L * 1024 * 1024) + 1, "1.00 GB")]
    [InlineData(1024L * 1024 * 1024 * 1024, "1.00 TB")]
    [InlineData((1024L * 1024 * 1024 * 1024) + 1, "1.00 TB")]
    public void FormatToHumanReadableReturnsExpected(long bytes, string expected)
    {
        var result = FormatFileSize.FormatToHumanReadable(bytes);
        Assert.Equal(expected, result);
    }

    /// <summary>
    ///     Verifies that FormatToHumanReadable returns KB unit for just under 1 MB.
    /// </summary>
    [Fact]
    public void FormatToHumanReadableJustUnder1MbUsesKbUnit()
    {
        var result = FormatFileSize.FormatToHumanReadable((1024L * 1024) - 1);
        Assert.Contains("KB", result, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies that FormatToHumanReadable returns MB unit for just under 1 GB.
    /// </summary>
    [Fact]
    public void FormatToHumanReadableJustUnder1GbUsesMbUnit()
    {
        var result = FormatFileSize.FormatToHumanReadable((1024L * 1024 * 1024) - 1);
        Assert.Contains("MB", result, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies that FormatToMb output contains the "MB" suffix.
    /// </summary>
    [Fact]
    public void FormatToMbContainsMbSuffix()
    {
        var result = FormatFileSize.FormatToMb(1024 * 1024);
        Assert.Contains("MB", result, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies that FormatToHumanReadable returns TB unit for very large values.
    /// </summary>
    [Fact]
    public void FormatToHumanReadableLargeValueUsesTbUnit()
    {
        var result = FormatFileSize.FormatToHumanReadable(long.MaxValue);
        Assert.Contains("TB", result, StringComparison.Ordinal);
    }
}