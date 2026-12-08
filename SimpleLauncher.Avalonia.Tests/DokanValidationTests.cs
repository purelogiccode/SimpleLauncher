using System.Reflection;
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
        var installed = InvokeIsDokanInstalled();

        if (!OperatingSystem.IsWindows())
            Assert.False(installed);
        else
            Assert.IsType<bool>(installed);
    }

    [Fact]
    public void IsDokanInstalled_IsStableAcrossCalls()
    {
        Assert.Equal(InvokeIsDokanInstalled(), InvokeIsDokanInstalled());
    }

    private static bool InvokeIsDokanInstalled()
    {
        // Invoked through reflection because the API is annotated [SupportedOSPlatform("windows")]
        // and the test suite also runs on Linux/macOS, where the probe must simply return false.
        var method = typeof(DokanValidation).GetMethod(nameof(DokanValidation.IsDokanInstalled),
            BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        return method.Invoke(null, null) is true;
    }
}
