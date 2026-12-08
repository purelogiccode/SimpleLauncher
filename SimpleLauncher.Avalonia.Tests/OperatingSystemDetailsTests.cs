using SimpleLauncher.Diagnostics;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the bug-report OS description helper: it must always return a non-blank
///     platform description and never throw, even when the detailed lookup fails.
/// </summary>
public class OperatingSystemDetailsTests
{
    [Fact]
    public void GetDescription_ReturnsANonBlankDescription()
    {
        var description = OperatingSystemDetails.GetDescription();

        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.DoesNotContain('\n', description);
        Assert.DoesNotContain('\r', description);
    }

    [Fact]
    public void GetDescription_DescribesTheCurrentPlatform()
    {
        var description = OperatingSystemDetails.GetDescription();

        if (OperatingSystem.IsWindows())
            Assert.StartsWith("Windows", description, StringComparison.OrdinalIgnoreCase);
        else if (OperatingSystem.IsLinux())
            Assert.Contains("Linux", description, StringComparison.OrdinalIgnoreCase);
        else if (OperatingSystem.IsMacOS())
            Assert.Contains("macOS", description, StringComparison.OrdinalIgnoreCase);

        Assert.InRange(description.Length, 3, 300);
    }

    [Fact]
    public void GetDescription_IsStableAcrossCalls()
    {
        var first = OperatingSystemDetails.GetDescription();
        var second = OperatingSystemDetails.GetDescription();

        Assert.Equal(first, second);
    }
}
