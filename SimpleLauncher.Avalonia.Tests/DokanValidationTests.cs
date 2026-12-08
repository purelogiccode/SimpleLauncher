using SimpleLauncher.Core.Services.GameLauncher.MountFiles;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Dokan driver probe: it must report a boolean without ever throwing when
///     the native library is missing or invalid (the cross-platform/unsupported case).
/// </summary>
public class DokanValidationTests
{
    [Fact]
    public void IsDokanInstalled_NeverThrowsAndReportsThePlatformCapability()
    {
        var installed = DokanValidation.IsDokanInstalled();

        if (!OperatingSystem.IsWindows())
        {
            Assert.False(installed);
        }
        else
        {
            Assert.IsType<bool>(installed);
        }
    }

    [Fact]
    public void IsDokanInstalled_IsStableAcrossCalls()
    {
        Assert.Equal(DokanValidation.IsDokanInstalled(), DokanValidation.IsDokanInstalled());
    }
}
