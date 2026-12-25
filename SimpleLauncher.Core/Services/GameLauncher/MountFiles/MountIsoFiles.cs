using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Handles mounting ISO disc images using PowerShell and launching games from the mounted drive.
/// </summary>
public class MountIsoFiles : IMountIsoFiles
{
    private static readonly UserDialogRequest UnableToMountIsoRequest = UserDialogRequest.Warning(
        "UnabletomountISOfile", "PowerShellRestricted",
        additionalMessageKeys: ["ThisistypicallycausedbyGroup", "SimpleLaunchercannotperform"]);

    private static readonly UserDialogRequest UnableToDismountIsoRequest = UserDialogRequest.Warning(
        "UnabletoDismountISOfile", "PowerShellRestricted",
        additionalMessageKeys: ["ThisistypicallycausedbyGroup", "SimpleLaunchercannotperform"]);

    private readonly ILogger _logger;
    private readonly IExternalLinkService _externalLinks;
    private readonly IConfiguration? _configuration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MountIsoFiles" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="externalLinks">Optional external-link adapter used for Dokan help pages.</param>
    /// <param name="configuration">Optional application configuration containing the Dokan URL.</param>
    public MountIsoFiles(ILogger logger, IExternalLinkService? externalLinks = null,
        IConfiguration? configuration = null)
    {
        _logger = logger;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
        _configuration = configuration;
    }

    /// <summary>
    ///     Mounts an ISO file, locates EBOOT.BIN, and launches it with the specified emulator.
    /// </summary>
    public async Task MountIsoFileAsync(
        string resolvedIsoFilePath,
        string selectedSystemName,
        string selectedEmulatorName,
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string rawEmulatorParameters,
        IWindowContext windowContext,
        string logPath,
        ILauncherService gameLauncher,
        ILogger logErrors,
        IUserDialogService messageBox,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug($"[MountIsoFiles] Starting to mount ISO using PowerShell: {resolvedIsoFilePath}");
        _logger.Debug($"[MountIsoFiles] System: {selectedSystemName}, Emulator: {selectedEmulatorName}");

        string mountPath;
        var mountState = new IsoMountState();

        if (resolvedIsoFilePath == null)
        {
            // Notify developer
            var contextMessage = $"Resolved ISO path is null. ISO: {resolvedIsoFilePath}";
            logErrors.Warning(contextMessage);

            // Notify user
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);

            return;
        }

        await using var resources = new AsyncResourceScope(logErrors);

        // Register cleanup before attempting the mount: Mount-DiskImage can succeed and
        // still leave us without a parsed drive letter (or time out/cancel mid-command),
        // so the ISO must always be dismounted on every exit path that may have mounted it.
        resources.Add("mounted ISO", () =>
        {
            if (!mountState.MountPossible)
            {
                _logger.Debug(
                    $"[MountIsoFiles] Skipping ISO dismount cleanup: the mount command did not start for {resolvedIsoFilePath}.");
                return ValueTask.CompletedTask;
            }

            return ReleaseMountedIsoAsync(resolvedIsoFilePath, mountState.MountPath, logErrors, messageBox);
        });

        try
        {
            // 1. Mount ISO and get drive letter
            var mountedDriveLetter =
                await ExecutePowerShellMountCommandAsync(resolvedIsoFilePath, logErrors, messageBox,
                    possible => mountState.MountPossible = possible, cancellationToken);

            if (string.IsNullOrEmpty(mountedDriveLetter))
            {
                // Error already logged by ExecutePowerShellMountCommandAsync
                // User already notified by ExecutePowerShellMountCommandAsync or will be here
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
                return;
            }

            mountPath = $"{mountedDriveLetter}:\\";
            mountState.MountPath = mountPath;
            _logger.Debug(
                $"[MountIsoFiles] ISO reportedly mounted to drive: {mountedDriveLetter}. Mount path: {mountPath}");

            // Poll for the drive to become available with a timeout
            if (!await WaitForDirectoryToExistAsync(mountPath, 10000, 200, logErrors, cancellationToken))
            {
                var errorMessage =
                    $"Mount path {mountPath} does not exist after mounting ISO {resolvedIsoFilePath}. PowerShell might have failed silently or the drive is not accessible.";
                _logger.Debug($"[MountIsoFiles] Error: {errorMessage}");

                // Notify developer
                logErrors.Warning(errorMessage);

                // Notify user
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);

                // The resource scope will attempt to dismount.
                return;
            }

            _logger.Debug($"[MountIsoFiles] Mount path {mountPath} confirmed to exist.");

            // 2. Find EBOOT.BIN in the mounted ISO
            _logger.Debug($"[MountIsoFiles] Searching for EBOOT.BIN in {mountPath}...");

            // Find EBOOT.BIN
            var ebootBinPath = FindEbootBin.FindEbootBinRecursive(mountPath, logErrors, _logger);

            if (string.IsNullOrEmpty(ebootBinPath))
            {
                var errorMessage =
                    $"EBOOT.BIN not found in mounted ISO at {mountPath}. Original ISO: {resolvedIsoFilePath}";
                _logger.Debug($"[MountIsoFiles] Error: {errorMessage}");

                // Notify developer
                logErrors.Error(new FileNotFoundException(errorMessage), errorMessage);

                // Notify user
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);

                return;
            }

            _logger.Debug($"[MountIsoFiles] EBOOT.BIN found at: {ebootBinPath}. Proceeding to launch.");

            // 3. Launch the game/emulator with EBOOT.BIN
            // Pass the original ISO file path for display in notifications
            await gameLauncher.LaunchRegularEmulatorAsync(ebootBinPath, selectedEmulatorName, selectedSystemManager,
                selectedEmulatorManager, rawEmulatorParameters, windowContext, null, resolvedIsoFilePath,
                cancellationToken);

            _logger.Debug($"[MountIsoFiles] Emulator for {ebootBinPath} has exited.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountIsoFiles] ISO mount cancelled for {resolvedIsoFilePath}.");
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountIsoFiles] Exception during ISO mount/launch process for {resolvedIsoFilePath}: {ex}");
            var contextMessage =
                $"Error during ISO mount/launch process for {resolvedIsoFilePath}.\nException: {ex.Message}";

            // Notify developer
            logErrors.Error(ex, contextMessage);

            // Notify user
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
        }
    }

    private async ValueTask ReleaseMountedIsoAsync(string? isoPath, string? mountPath, ILogger logErrors,
        IUserDialogService messageBox)
    {
        _logger.Debug($"[MountIsoFiles] Releasing ISO mount: {isoPath}.");
        if (string.IsNullOrEmpty(isoPath)) return;

        _logger.Debug($"[MountIsoFiles] Attempting to dismount ISO: {isoPath}");
        await ExecutePowerShellDismountCommandAsync(isoPath, logErrors, messageBox);

        if (string.IsNullOrEmpty(mountPath)) return;

        await Task.Delay(1000);
        if (Directory.Exists(mountPath))
        {
            _logger.Debug(
                $"[MountIsoFiles] WARNING: Mount path {mountPath} still exists after dismount attempt for ISO: {isoPath}. Manual dismount might be needed.");
        }
        else
        {
            _logger.Debug(
                $"[MountIsoFiles] Mount path {mountPath} successfully unmounted or no longer detected for ISO: {isoPath}.");
        }
    }

    /// <summary>
    ///     Waits for a directory to exist by polling at regular intervals until a timeout is reached.
    /// </summary>
    /// <param name="directoryPath">The directory path to wait for.</param>
    /// <param name="maxWaitTimeMs">Maximum wait time in milliseconds.</param>
    /// <param name="pollIntervalMs">Polling interval in milliseconds.</param>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="cancellationToken">Token to cancel the wait.</param>
    /// <returns>True if the directory appeared within the timeout; otherwise, false.</returns>
    public async Task<bool> WaitForDirectoryToExistAsync(string directoryPath, int maxWaitTimeMs, int pollIntervalMs,
        ILogger logErrors, CancellationToken cancellationToken = default)
    {
        _logger.Debug(
            $"[MountIsoFiles] Waiting for directory to exist: {directoryPath} (max wait: {maxWaitTimeMs}ms, poll interval: {pollIntervalMs}ms)");

        if (maxWaitTimeMs <= 0)
        {
            _logger.Debug(
                $"[MountIsoFiles] Timeout waiting for directory to exist after 0ms: {directoryPath}");
            return false;
        }

        var result = await PollingHelper.WaitUntilAsync(
            () => Directory.Exists(directoryPath),
            TimeSpan.FromMilliseconds(maxWaitTimeMs),
            TimeSpan.FromMilliseconds(pollIntervalMs),
            cancellationToken: cancellationToken);

        if (result.Succeeded)
        {
            _logger.Debug(
                $"[MountIsoFiles] Directory confirmed to exist after {result.Elapsed.TotalMilliseconds:F0}ms: {directoryPath}");
            return true;
        }

        _logger.Debug(
            $"[MountIsoFiles] Timeout waiting for directory to exist after {result.Elapsed.TotalMilliseconds:F0}ms: {directoryPath}");
        return false;
    }

    /// <summary>
    ///     Mounts an ISO file using a PowerShell command and returns the assigned drive letter.
    /// </summary>
    /// <param name="isoPath">The path to the ISO file to mount.</param>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="messageBox">The message box service for user notifications.</param>
    /// <param name="cancellationToken">Token to cancel the wait for the mount command.</param>
    /// <returns>The drive letter assigned to the mounted ISO, or null if mounting failed.</returns>
    public Task<string?> ExecutePowerShellMountCommandAsync(string isoPath, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        return ExecutePowerShellMountCommandAsync(isoPath, logErrors, messageBox, null, cancellationToken);
    }

    /// <summary>
    ///     Internal overload that reports whether the PowerShell mount command actually started
    ///     and may have left a disk image mounted. A command rejected before it can run (for
    ///     example a restricted execution policy or a failed process start) must not trigger a
    ///     dismount command that could remove a pre-existing user mount.
    /// </summary>
    internal async Task<string?> ExecutePowerShellMountCommandAsync(string isoPath, ILogger logErrors,
        IUserDialogService messageBox, Action<bool>? onMountPossible, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const string mountCompletedMarker = "SIMPLELAUNCHER_MOUNT_SUCCEEDED";
        var escapedIsoPath = isoPath.Replace("'", "''"); // Escape single quotes for PowerShell
        var command = $"$isoPath = '{escapedIsoPath}'; " +
                      "$diskImage = Mount-DiskImage -ImagePath $isoPath -PassThru -ErrorAction Stop; " +
                      $"Write-Output '{mountCompletedMarker}'; " +
                      "$driveLetter = ($diskImage | Get-Volume | Where-Object { $_.DriveLetter -ne $null -and $_.DriveType -eq 'CD-ROM' } | Select-Object -First 1).DriveLetter; " +
                      "if (-not $driveLetter) { throw 'Failed to get drive letter for mounted ISO. Ensure the ISO is valid and contains a recognized file system.' } " +
                      "Write-Output $driveLetter";

        _logger.Debug($"[MountIsoFiles] Executing PowerShell Mount Command: {command}");

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -Command \"& {{ {command} }}\"",
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = new Process();
        process.StartInfo = psi;
        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        process.OutputDataReceived += (_, args) =>
        {
            if (args.Data != null) outputBuilder.AppendLine(args.Data);
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data != null) errorBuilder.AppendLine(args.Data);
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)); // 30-second timeout
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, cancellationToken);
        onMountPossible?.Invoke(false);

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Failed to start the PowerShell mount command.");
            onMountPossible?.Invoke(true);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(linkedCts.Token);

            var rawOutput = outputBuilder.ToString().Trim();
            var mountCompleted = rawOutput.Contains(mountCompletedMarker, StringComparison.Ordinal);
            var errors = errorBuilder.ToString().Trim();
            if (process.ExitCode != 0 || !string.IsNullOrEmpty(errors))
            {
                // Check for execution policy restrictions
                if (IsExecutionPolicyRestricted(errors))
                {
                    onMountPossible?.Invoke(false);
                    await messageBox.ShowAsync(UnableToMountIsoRequest);

                    return null;
                }

                if (!mountCompleted) onMountPossible?.Invoke(false);

                // Notify developer
                var errorMessage =
                    $"PowerShell command to mount ISO failed. Exit Code: {process.ExitCode}.\nPath: {isoPath}\nErrors: {errors}\nOutput: {rawOutput}";
                _logger.Debug($"[MountIsoFiles] Error: {errorMessage}");
                logErrors.Warning(errorMessage);

                return null;
            }

            // The marker is emitted only after Mount-DiskImage returned successfully; the
            // final non-empty line is the drive letter. Ignore any preceding marker lines.
            var driveLetter = rawOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault()?.Trim() ?? "";
            if (mountCompleted && driveLetter.Length == 1 && char.IsLetter(driveLetter[0]))
            {
                _logger.Debug(
                    $"[MountIsoFiles] Successfully mounted ISO {isoPath} and retrieved drive letter: {driveLetter}");
                return driveLetter.ToUpperInvariant();
            }

            if (!mountCompleted) onMountPossible?.Invoke(false);

            // Notify developer
            var failureMessage =
                $"Failed to parse drive letter from PowerShell output for ISO {isoPath}. Output: '{rawOutput}'\nErrors: {errors}";
            _logger.Debug($"[MountIsoFiles] Error: {failureMessage}");
            logErrors.Warning(failureMessage);

            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKillProcess(process);
            throw;
        }
        catch (OperationCanceledException) // Catches TaskCanceledException from WaitForExitAsync with timeout
        {
            // Check if the error output contains execution policy restrictions
            var errorOutput = errorBuilder.ToString().Trim();
            if (IsExecutionPolicyRestricted(errorOutput))
            {
                onMountPossible?.Invoke(false);
                await messageBox.ShowAsync(UnableToMountIsoRequest);
            }

            // Notify developer
            var timeoutMessage = $"PowerShell mount command timed out (30s) for ISO {isoPath}.";
            _logger.Debug($"[MountIsoFiles] Timeout: {timeoutMessage}");
            // A mount that takes longer than 30s is an expected environment condition
            // (slow disk, antivirus, PowerShell startup): Information, never a bug report.
            logErrors.Information(timeoutMessage);

            if (process.HasExited) return null;

            try
            {
                process.Kill(true);
            }
            catch
            {
                /* Ignore errors killing timed-out process */
            }

            return null;
        }
        catch (Exception ex)
        {
            // Check if the exception message indicates execution policy restrictions
            if (IsExecutionPolicyRestricted(ex.Message))
            {
                onMountPossible?.Invoke(false);
                await messageBox.ShowAsync(UnableToMountIsoRequest);
            }

            // Notify developer
            var errorMessage =
                $"Exception while executing PowerShell mount command for ISO {isoPath}: {ex.Message}\nOutput: {outputBuilder}\nError: {errorBuilder}";
            _logger.Debug($"[MountIsoFiles] Exception: {errorMessage}");
            logErrors.Error(ex, errorMessage);

            return null;
        }
    }

    /// <summary>
    ///     Dismounts a previously mounted ISO file using a PowerShell command.
    /// </summary>
    /// <param name="isoPath">The path to the ISO file to dismount.</param>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="messageBox">The message box service for user notifications.</param>
    /// <param name="cancellationToken">Token to cancel the wait for the dismount command.</param>
    public async Task ExecutePowerShellDismountCommandAsync(string isoPath, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var escapedIsoPath = isoPath.Replace("'", "''");
        var command = $"Dismount-DiskImage -ImagePath '{escapedIsoPath}' -ErrorAction SilentlyContinue";

        _logger.Debug($"[MountIsoFiles] Executing PowerShell Dismount Command: {command}");

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -Command \"& {{ {command} }}\"",
            // No stdout redirect: it was never drained (Dismount-DiskImage with
            // -ErrorAction SilentlyContinue is silent), a latent pipe-deadlock pattern.
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process();
        process.StartInfo = psi;
        var errorBuilder = new StringBuilder();
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data != null) errorBuilder.AppendLine(args.Data);
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)); // 30-second timeout
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, cancellationToken);

        try
        {
            process.Start();
            process.BeginErrorReadLine(); // Capture errors
            // Standard output is usually not relevant for dismount with SilentlyContinue
            await process.WaitForExitAsync(linkedCts.Token);

            var errors = errorBuilder.ToString().Trim();
            if (process.ExitCode != 0 || !string.IsNullOrEmpty(errors))
            {
                // Check for execution policy restrictions
                if (IsExecutionPolicyRestricted(errors)) await messageBox.ShowAsync(UnableToDismountIsoRequest);

                var warningMessage =
                    $"PowerShell dismount command for ISO {isoPath} finished with Exit Code: {process.ExitCode} or reported errors (ErrorAction SilentlyContinue was used).\nErrors: {errors}";
                _logger.Debug($"[MountIsoFiles] Info: {warningMessage}"); // Log as Info/Warning
            }
            else
            {
                _logger.Debug($"[MountIsoFiles] PowerShell dismount command executed successfully for ISO: {isoPath}.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKillProcess(process);
            throw;
        }
        catch (OperationCanceledException)
        {
            // Check if the error output contains execution policy restrictions
            var errorOutput = errorBuilder.ToString().Trim();
            if (IsExecutionPolicyRestricted(errorOutput)) await messageBox.ShowAsync(UnableToDismountIsoRequest);

            // Notify developer
            var timeoutMessage = $"PowerShell dismount command timed out (30s) for ISO {isoPath}.";
            _logger.Debug($"[MountIsoFiles] Timeout: {timeoutMessage}");
            // Expected environment condition (timeout): Information, never a bug report.
            logErrors.Information(timeoutMessage);

            if (!process.HasExited)
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    /* Ignore */
                }
            }
        }
        catch (Exception ex)
        {
            // Check if the exception message indicates execution policy restrictions
            if (IsExecutionPolicyRestricted(ex.Message)) await messageBox.ShowAsync(UnableToDismountIsoRequest);

            // Notify developer
            var errorMessage = $"Exception while executing PowerShell dismount command for ISO {isoPath}: {ex.Message}";
            _logger.Debug($"[MountIsoFiles] Exception: {errorMessage}");
            logErrors.Error(ex, errorMessage);
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(true);
        }
        catch
        {
            // Cleanup is best-effort; the cancellation exception is the meaningful outcome.
        }
    }

    /// <summary>
    ///     Detects if PowerShell error output indicates execution policy restrictions
    /// </summary>
    private static bool IsExecutionPolicyRestricted(string errorOutput)
    {
        if (string.IsNullOrWhiteSpace(errorOutput)) return false;

        var lowerError = errorOutput.ToLowerInvariant();
        return lowerError.Contains("execution of scripts is disabled", StringComparison.Ordinal) ||
               (lowerError.Contains("execution policy", StringComparison.Ordinal) &&
                (lowerError.Contains("prevents execution", StringComparison.Ordinal) ||
                 lowerError.Contains("restricted", StringComparison.Ordinal) ||
                 lowerError.Contains("cannot be loaded", StringComparison.Ordinal))) ||
               (lowerError.Contains("is not digitally signed", StringComparison.Ordinal) &&
                lowerError.Contains("execution policy", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Holds the mounted path so the cleanup callback can read it without capturing a
    ///     local variable that is reassigned after the callback is registered.
    /// </summary>
    private sealed class IsoMountState
    {
        public string? MountPath { get; set; }
        public bool MountPossible { get; set; }
    }
}