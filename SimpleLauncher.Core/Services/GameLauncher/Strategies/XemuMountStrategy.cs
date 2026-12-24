using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.PlatformServices;


namespace SimpleLauncher.Core.Services.GameLauncher.Strategies;

/// <summary>
///     Mounts compressed Xbox images (.cso/.zar) with SimpleXisoDrive's virtual image.iso option
///     and launches xemu with the mounted image. This mount logic is Windows-only: the mount
///     service reports "not supported on this platform" elsewhere.
/// </summary>
public class XemuMountStrategy : ILaunchStrategy
{
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly IMountXisoFiles _mountXisoFiles;
    private readonly IPlatformCapabilities _platformCapabilities;
    private readonly IExternalLinkService _externalLinks;
    private readonly IConfiguration? _configuration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="XemuMountStrategy" /> class.
    /// </summary>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="messageBox">The dialog service.</param>
    /// <param name="mountXisoFiles">The Xbox image mount service.</param>
    /// <param name="platformCapabilities">Host platform capabilities.</param>
    /// <param name="externalLinks">Optional external-link adapter used for Dokan help pages.</param>
    /// <param name="configuration">Optional configuration containing the Dokan URL.</param>
    public XemuMountStrategy(ILogger logErrors, IUserDialogService messageBox,
        IMountXisoFiles mountXisoFiles, IPlatformCapabilities platformCapabilities,
        IExternalLinkService? externalLinks = null, IConfiguration? configuration = null)
    {
        _logger = logErrors;
        _messageBox = messageBox;
        _mountXisoFiles = mountXisoFiles;
        _platformCapabilities = platformCapabilities;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
        _configuration = configuration;
    }

    /// <inheritdoc />
    public int Priority => 20;

    /// <inheritdoc />
    public bool IsMatch(LaunchContext context)
    {
        if (string.IsNullOrEmpty(context.ResolvedFilePath) ||
            string.IsNullOrEmpty(context.EmulatorName))
        {
            return false;
        }

        var extension = Path.GetExtension(context.ResolvedFilePath);
        var isCompressedXboxImage = extension.Equals(".cso", StringComparison.OrdinalIgnoreCase) ||
                                    extension.Equals(".zar", StringComparison.OrdinalIgnoreCase);

        if (!isCompressedXboxImage) return false;

        // Match the launcher's xemu detection: the display name or the executable path may
        // identify the emulator.
        return context.EmulatorName.Contains("xemu", StringComparison.OrdinalIgnoreCase) ||
               (context.EmulatorManager?.EmulatorLocation?.Contains("xemu", StringComparison.OrdinalIgnoreCase) ??
                false);
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(LaunchContext context, ILauncherService launcher)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        await using var mountedDrive = await _mountXisoFiles.MountImageIsoAsync(context.ResolvedFilePath,
            _logger, _messageBox, context.CancellationToken);
        if (mountedDrive.IsMounted)
        {
            await launcher.LaunchRegularEmulatorAsync(mountedDrive.MountedPath, context.EmulatorName,
                context.SystemManagerService!, context.EmulatorManager!, context.Parameters, context.WindowContext!,
                context.LoadingState, context.ResolvedFilePath, context.CancellationToken);
            return;
        }

        // The Windows mount path reports failures itself; the Linux FUSE path logs quietly, so
        // surface the error dialog here.
        if (!_platformCapabilities.IsWindows)
        {
            await _messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
        }
    }
}