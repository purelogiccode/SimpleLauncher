namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Describes the capabilities of the current host platform so platform-neutral services
///     can choose mount/backend behavior without probing the operating system directly. Tests
///     and alternative hosts can supply fakes instead of running on another OS.
/// </summary>
public interface IPlatformCapabilities
{
    /// <summary>
    ///     Gets a value indicating whether the host is Windows.
    /// </summary>
    bool IsWindows { get; }

    /// <summary>
    ///     Gets a value indicating whether the host is Linux.
    /// </summary>
    bool IsLinux { get; }

    /// <summary>
    ///     Gets a value indicating whether the host is macOS.
    /// </summary>
    bool IsMacOs { get; }

    /// <summary>
    ///     Gets a value indicating whether the Dokan user-mode filesystem driver is available
    ///     for Windows virtual-drive mounts.
    /// </summary>
    bool SupportsDokanMounts { get; }

    /// <summary>
    ///     Gets a value indicating whether Linux FUSE virtual-drive mounts are available
    ///     (FUSE device present and not running inside a Flatpak sandbox).
    /// </summary>
    bool SupportsFuseMounts { get; }

    /// <summary>
    ///     Gets a value indicating whether the host filesystem compares paths case-insensitively.
    /// </summary>
    bool IsFileSystemCaseInsensitive { get; }
}
