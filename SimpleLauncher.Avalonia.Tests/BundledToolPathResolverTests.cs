using System.Diagnostics;
using System.Runtime.InteropServices;
using SimpleLauncher.Core.Services.BundledTools;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the platform-specific payload resolution in
///     <see cref="BundledToolPathResolver" /> for the helper tools that ship one payload per
///     OS/architecture under tools\ (CHDMounter, RetroAchievementsSharp, SimpleXisoDrive and
///     SimpleZipDrive).
/// </summary>
public class BundledToolPathResolverTests
{
    /// <summary>
    ///     Verifies that the resolved tool payload folder matches the running platform.
    ///     Windows and Linux are supported; macOS has no bundled helper payload.
    /// </summary>
    [Fact]
    public void PlatformRuntimeIdentifierMatchesTheRunningPlatform()
    {
        var expectedArchitecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null
        };

        var expectedOs = OperatingSystem.IsWindows() ? "win" :
            OperatingSystem.IsLinux() ? "linux" : null;

        var runtimeIdentifier = BundledToolPathResolver.GetPlatformRuntimeIdentifier();

        if (expectedArchitecture == null || expectedOs == null)
        {
            Assert.Null(runtimeIdentifier);
            return;
        }

        Assert.Equal($"{expectedOs}-{expectedArchitecture}", runtimeIdentifier);
    }

    /// <summary>
    ///     Verifies that helper executable names carry the .exe suffix on Windows and are
    ///     extension-less on Linux.
    /// </summary>
    [Theory]
    [InlineData("CHDMounter")]
    [InlineData("RetroAchievementsSharp")]
    [InlineData("SimpleXisoDrive")]
    [InlineData("SimpleZipDrive")]
    public void PlatformExecutableNameMatchesTheRunningPlatform(string baseName)
    {
        var expected = OperatingSystem.IsWindows() ? $"{baseName}.exe" : baseName;
        Assert.Equal(expected, BundledToolPathResolver.GetPlatformExecutableName(baseName));
    }

    /// <summary>
    ///     Guards the csproj copy rules: every per-RID helper must ship its binary for the
    ///     running OS/architecture in the build output (same resolution the app performs at
    ///     runtime).
    /// </summary>
    [Theory]
    [InlineData("CHDMounter", "CHDMounter")]
    [InlineData("RetroAchievementsSharp", "RetroAchievementsSharp")]
    [InlineData("SimpleXisoDrive", "SimpleXisoDrive")]
    [InlineData("SimpleZipDrive", "SimpleZipDrive")]
    public void PerRidToolPayloadExistsForTheRunningPlatform(string toolFolder, string baseName)
    {
        var runtimeIdentifier = BundledToolPathResolver.GetPlatformRuntimeIdentifier();
        if (runtimeIdentifier == null) return; // unsupported OS/architecture: no payload expected

        var executableName = BundledToolPathResolver.GetPlatformExecutableName(baseName);
        var path = Path.Combine(AppContext.BaseDirectory, "tools", toolFolder, runtimeIdentifier, executableName);

        Assert.True(File.Exists(path), $"The bundled payload is missing for the running platform: {path}");
    }

    /// <summary>
    ///     Verifies that bundled helpers built for an older .NET major version are configured
    ///     to roll forward onto the app's .NET 11 runtime (CHDMounter 1.4.0 targets .NET 10).
    /// </summary>
    [Fact]
    public void ConfigureDotNetRollForwardSetsLatestMajor()
    {
        var startInfo = new ProcessStartInfo();

        BundledToolPathResolver.ConfigureDotNetRollForward(startInfo);

        Assert.Equal("LatestMajor", startInfo.Environment["DOTNET_ROLL_FORWARD"]);
    }

    /// <summary>
    ///     Verifies the absolute-path helper used by the hashing and mount services.
    /// </summary>
    [Fact]
    public void GetToolExecutablePathReturnsThePerRidPayload()
    {
        var runtimeIdentifier = BundledToolPathResolver.GetPlatformRuntimeIdentifier();
        if (runtimeIdentifier == null) return;

        var path = BundledToolPathResolver.GetToolExecutablePath("SimpleZipDrive", "SimpleZipDrive");

        Assert.NotNull(path);
        Assert.EndsWith(
            Path.Combine("tools", "SimpleZipDrive", runtimeIdentifier,
                BundledToolPathResolver.GetPlatformExecutableName("SimpleZipDrive")),
            path, StringComparison.OrdinalIgnoreCase);
    }
}
