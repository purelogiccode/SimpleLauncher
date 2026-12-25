using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;

namespace SimpleLauncher.Core.Services.PlatformServices;

/// <summary>
///     Default <see cref="IPlatformCapabilities" /> implementation backed by the running host.
///     All operating-system and native-driver probes live here so mount services and launch
///     strategies stay platform-neutral and testable with fake capabilities.
/// </summary>
internal sealed class SystemPlatformCapabilities : IPlatformCapabilities
{
    /// <inheritdoc />
    public bool IsWindows => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public bool IsLinux => OperatingSystem.IsLinux();

    /// <inheritdoc />
    public bool IsMacOs => OperatingSystem.IsMacOS();

    /// <inheritdoc />
    public bool SupportsDokanMounts => OperatingSystem.IsWindows() && DokanValidation.IsDokanInstalled();

    /// <inheritdoc />
    public bool SupportsFuseMounts => FuseValidation.IsFuseAvailable();

    /// <inheritdoc />
    public bool IsFileSystemCaseInsensitive => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
}
