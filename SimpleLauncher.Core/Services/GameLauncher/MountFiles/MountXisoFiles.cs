using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.BundledTools;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.PlatformServices;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Mounts original Xbox ISO (XISO) images using the bundled SimpleXisoDrive tool: Dokan on
///     Windows, FUSE 3 on Linux. SimpleXisoDrive can also mount Xbox ISO images stored as CHD
///     (on-demand hunk decompression) and compressed CISO/ZArchive images.
/// </summary>
public class MountXisoFiles : IMountXisoFiles
{
    private readonly ILogger _logger;
    private readonly IPlatformCapabilities _platformCapabilities;
    private readonly IExternalLinkService _externalLinks;
    private readonly IConfiguration? _configuration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MountXisoFiles" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformCapabilities">Host platform capabilities for mount backend selection.</param>
    /// <param name="externalLinks">Optional external-link adapter used for Dokan help pages.</param>
    /// <param name="configuration">Optional application configuration containing the Dokan URL.</param>
    public MountXisoFiles(ILogger logger, IPlatformCapabilities platformCapabilities,
        IExternalLinkService? externalLinks = null, IConfiguration? configuration = null)
    {
        _logger = logger;
        _platformCapabilities = platformCapabilities;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
        _configuration = configuration;
    }

    /// <inheritdoc />
    public bool IsMountBackendAvailable =>
        _platformCapabilities.SupportsDokanMounts || _platformCapabilities.SupportsFuseMounts;

    /// <summary>
    ///     Mounts an XISO file and returns a disposable drive handle with the mounted default.xbe path.
    /// </summary>
    public Task<MountXisoDrive> MountAsync(string resolvedIsoFilePath, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        return MountXisoFileAsync(resolvedIsoFilePath, "default.xbe", string.Empty, logErrors, messageBox,
            cancellationToken);
    }

    /// <summary>
    ///     Mounts an Xbox image (.cso/.zar) with SimpleXisoDrive's virtual image.iso option and
    ///     returns a disposable drive handle with the mounted image.iso path.
    /// </summary>
    public Task<MountXisoDrive> MountImageIsoAsync(string resolvedFilePath, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        return MountXisoFileAsync(resolvedFilePath, "image.iso", " --image-iso", logErrors, messageBox,
            cancellationToken);
    }

    private async Task<MountXisoDrive> MountXisoFileAsync(string resolvedIsoFilePath, string expectedFileName,
        string extraArguments, ILogger logErrors, IUserDialogService messageBox,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug($"[MountXisoFiles.MountAsync] Starting to mount ISO: {resolvedIsoFilePath}");

        // Windows mounts through Dokan; Linux through FUSE 3 with the bundled SimpleXisoDrive
        // build. macOS has no payload and reports the platform as unsupported (LB-14).
        if (!_platformCapabilities.IsWindows)
        {
            if (_platformCapabilities.SupportsFuseMounts)
            {
                return await MountXisoFileWithFuseAsync(resolvedIsoFilePath, expectedFileName, extraArguments,
                    logErrors, cancellationToken);
            }

            const string unsupportedMessage = "Mounting XISO is not supported on this platform.";
            _logger.Debug($"[MountXisoFiles.MountAsync] {unsupportedMessage}");
            logErrors.Information(unsupportedMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        if (!_platformCapabilities.SupportsDokanMounts)
        {
            const string errorMessage = "Dokan driver not found. Cannot mount ISO.";
            _logger.Debug($"[MountXisoFiles.MountAsync] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        var toolRelativePath = GetToolPath();
        if (toolRelativePath == null)
        {
            var unsupportedMessage = "No SimpleXisoDrive payload exists for this platform/architecture.";
            _logger.Debug($"[MountXisoFiles.MountAsync] {unsupportedMessage}");
            logErrors.Information(unsupportedMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(toolRelativePath);

        _logger.Debug($"[MountXisoFiles.MountAsync] Path to tool: {resolvedToolPath}");

        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            var errorMessage = $"{Path.GetFileName(toolRelativePath)} not found. Cannot mount ISO.";
            _logger.Debug($"[MountXisoFiles.MountAsync] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        var driveLetter = GetAvailableDriveLetter(logErrors);
        if (driveLetter == null)
        {
            const string errorMessage = "No available drive letters found to mount the ISO.";
            _logger.Debug($"[MountXisoFiles.MountAsync] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        var driveLetterOnly = $"{driveLetter.Value}:";
        var expectedPath = $"{driveLetter.Value}:\\{expectedFileName}";
        var driveRoot = $"{driveLetter.Value}:\\";

        // Redirect the tool's console output: when SimpleXisoDrive exits with code 1 the
        // reason (invalid/unsupported image, Dokan failure) is only in that output, and it
        // is what makes bug reports #68434-#68437 diagnosable. The console window itself is
        // kept (CreateNoWindow=false): the tool's key-press watcher needs a console, and
        // hiding it made the mount lifecycle depend on whether a console can be allocated.
        var mountStdout = new StringBuilder();
        var mountStderr = new StringBuilder();
        // The tool's OutputDataReceived/ErrorDataReceived handlers run on thread-pool
        // threads while the mount poller reads the buffers for diagnostics; StringBuilder
        // is not thread-safe, so every access is serialized through this gate.
        var mountOutputLock = new object();

        var psiMount = new ProcessStartInfo
        {
            FileName = resolvedToolPath,
            Arguments = $"\"{resolvedIsoFilePath}\" \"{driveLetterOnly}\"{extraArguments}",
            WindowStyle = ProcessWindowStyle.Normal,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(resolvedToolPath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        BundledToolPathResolver.ConfigureDotNetRollForward(psiMount);

        _logger.Debug($"[MountXisoFiles.MountAsync] Attempting to mount on drive {driveLetter.Value}:");
        _logger.Debug($"[MountXisoFiles.MountAsync] Arguments: {psiMount.Arguments}");

        var mountProcess = new Process { StartInfo = psiMount, EnableRaisingEvents = true };
        var toolName = Path.GetFileName(toolRelativePath);

        mountProcess.OutputDataReceived += (_, e) => AppendCapped(mountStdout, e.Data, mountOutputLock);
        mountProcess.ErrorDataReceived += (_, e) => AppendCapped(mountStderr, e.Data, mountOutputLock);

        try
        {
            if (!mountProcess.Start()) throw new InvalidOperationException($"Failed to start the {toolName} process.");

            mountProcess.BeginOutputReadLine();
            mountProcess.BeginErrorReadLine();

            var processId = mountProcess.Id;
            _logger.Debug($"[MountXisoFiles.MountAsync] {toolName} process started (ID: {processId}).");

            var mountResult = await WaitForDriveMountAsync(expectedPath, driveRoot, mountProcess, toolName,
                processId, logErrors, mountStdout, mountStderr, mountOutputLock,
                cancellationToken: cancellationToken);

            if (!mountResult.MountSuccessful)
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }

                mountProcess.Dispose();
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, mountResult.ExitCode, _logger);
                return new MountXisoDrive(logErrors, _logger);
            }

            _logger.Debug($"[MountXisoFiles.MountAsync] ISO mounted successfully. Path: {expectedPath}");
            return new MountXisoDrive(mountProcess, expectedPath, logErrors, _logger);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountXisoFiles.MountAsync] ISO mount cancelled for {resolvedIsoFilePath}.");
            TryKillProcessQuietly(mountProcess);
            mountProcess.Dispose();
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountXisoFiles.MountAsync] Exception during mounting: {ex}");
            var contextMessage = $"Error during ISO mount process for {resolvedIsoFilePath}.\nException: {ex.Message}";
            logErrors.Error(ex, contextMessage);

            // HasExited throws InvalidOperationException when Start() itself failed
            // (no process associated) — treat that as "nothing to kill" so the
            // original error isn't masked (CORE-31).
            bool hasExited;
            try
            {
                hasExited = mountProcess.HasExited;
            }
            catch (InvalidOperationException)
            {
                hasExited = true;
            }

            if (!hasExited)
            {
                try
                {
                    mountProcess.Kill(true);
                }
                catch
                {
                    /* ignore */
                }
            }

            mountProcess.Dispose();

            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return new MountXisoDrive(logErrors, _logger);
        }
    }

    private static void TryKillProcessQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                // Wait for the killed mount tool to release the drive letter/mount point
                // before a subsequent launch can pick the same resource.
                process.WaitForExit(5000);
            }
        }
        catch
        {
            // Cleanup is best-effort; the cancellation exception is the meaningful outcome.
        }
    }

    private static string? GetToolPath()
    {
        var runtimeIdentifier = BundledToolPathResolver.GetPlatformRuntimeIdentifier();
        if (runtimeIdentifier == null) return null;

        return Path.Combine("tools", "SimpleXisoDrive", runtimeIdentifier,
            BundledToolPathResolver.GetPlatformExecutableName("SimpleXisoDrive"));
    }

    /// <summary>
    ///     Linux FUSE path: mounts the image through the bundled SimpleXisoDrive build into a
    ///     launcher-owned mount-point directory and returns the same disposable drive handle the
    ///     Windows Dokan path returns. Failures are expected conditions on Linux (no Xbox image,
    ///     no FUSE support in the tool) and are logged at Information level without dialogs: the
    ///     strategies that call this either fall back (CHD) or report the failure themselves.
    ///     The mount point is released by <see cref="MountXisoDrive.DisposeAsync" /> when the
    ///     emulator exits.
    /// </summary>
    private async Task<MountXisoDrive> MountXisoFileWithFuseAsync(string resolvedIsoFilePath,
        string expectedFileName, string extraArguments, ILogger logErrors,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var toolRelativePath = GetToolPath();
        if (toolRelativePath == null)
        {
            logErrors.Information("No SimpleXisoDrive payload exists for this platform/architecture.");
            return new MountXisoDrive(logErrors, _logger);
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(toolRelativePath);
        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            logErrors.Information($"SimpleXisoDrive not found at {toolRelativePath}. Cannot mount ISO.");
            return new MountXisoDrive(logErrors, _logger);
        }

        var mountPoint = FuseMountHelper.CreateMountPoint("xiso-mount-");

        var (mountProcess, started) = FuseMountHelper.StartFuseMountTool(resolvedToolPath,
            $"\"{resolvedIsoFilePath}\" \"{mountPoint}\"{extraArguments}", "SimpleXisoDrive", logErrors,
            out var errorOutput);

        if (!started || mountProcess == null)
        {
            await FuseMountHelper.ReleaseAsync(null, mountPoint, _logger);
            return new MountXisoDrive(logErrors, _logger);
        }

        try
        {
            if (!await FuseMountHelper.WaitForFuseMountReadyAsync(mountPoint, expectedFileName, mountProcess,
                    "SimpleXisoDrive", Path.GetFileName(resolvedIsoFilePath), logErrors, errorOutput,
                    cancellationToken: cancellationToken))
            {
                await FuseMountHelper.ReleaseAsync(mountProcess, mountPoint, _logger);
                return new MountXisoDrive(logErrors, _logger);
            }

            var mountedPath = Path.Combine(mountPoint, expectedFileName);
            _logger.Debug($"[MountXisoFiles.MountXisoFileWithFuseAsync] ISO mounted successfully. Path: {mountedPath}");
            return new MountXisoDrive(mountProcess, mountedPath, logErrors, _logger, isUnixFuseMount: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountXisoFiles.MountXisoFileWithFuseAsync] FUSE mount cancelled for {resolvedIsoFilePath}.");
            await FuseMountHelper.ReleaseAsync(mountProcess, mountPoint, _logger);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountXisoFiles.MountXisoFileWithFuseAsync] Exception during mounting: {ex}");
            logErrors.Information($"Error during ISO mount process for {resolvedIsoFilePath}: {ex.Message}");
            await FuseMountHelper.ReleaseAsync(mountProcess, mountPoint, _logger);
            return new MountXisoDrive(logErrors, _logger);
        }
    }

    private char? GetAvailableDriveLetter(ILogger logErrors)
    {
        try
        {
            var existingDrives = Environment.GetLogicalDrives()
                .Select(static d => char.ToUpper(d[0], CultureInfo.InvariantCulture))
                .ToHashSet();

            for (var letter = 'Z'; letter >= 'D'; letter--)
            {
                if (!existingDrives.Contains(letter))
                    return letter;
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountXisoFiles.GetAvailableDriveLetter] Error enumerating drives: {ex.Message}");
            logErrors.Error(ex, "Error enumerating available drive letters");
            return null;
        }
    }

    internal async Task<MountWaitResult> WaitForDriveMountAsync(string defaultXbePath, string driveRoot,
        Process mountProcess, string toolName, int processId, ILogger logErrors,
        StringBuilder stdoutBuffer, StringBuilder stderrBuffer, object outputLock,
        TimeSpan? timeout = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromMilliseconds(240 * 500);
        var effectivePollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);

        _logger.Debug(
            $"[MountXisoFiles.WaitForDriveMountAsync] Polling for '{defaultXbePath}' to appear (max {effectiveTimeout.TotalSeconds:0.###}s)...");

        var result = await PollingHelper.WaitUntilAsync(
            () => File.Exists(defaultXbePath),
            effectiveTimeout,
            effectivePollInterval,
            abortCondition: () => mountProcess.HasExited,
            cancellationToken: cancellationToken);

        if (result.Succeeded)
        {
            _logger.Debug(
                $"[MountXisoFiles.WaitForDriveMountAsync] Found '{defaultXbePath}' after {result.Elapsed.TotalSeconds:F1} seconds. Mount successful!");
            return new MountWaitResult(true, null);
        }

        if (result.Aborted)
        {
            var exitCode = mountProcess.ExitCode;

            // Parameterless WaitForExit also waits for the asynchronous output event
            // handlers to deliver the remaining lines, so the diagnostics below include
            // the tool's final error message instead of a partially drained buffer.
            try
            {
                mountProcess.WaitForExit();
            }
            catch (InvalidOperationException)
            {
                // The process object has no live handle; use whatever was captured.
            }

            var diagnostics = FormatToolDiagnostics(stdoutBuffer, stderrBuffer, outputLock);
            _logger.Debug(
                $"[MountXisoFiles.WaitForDriveMountAsync] Mount process {toolName} (ID: {processId}) exited prematurely during polling. Exit Code: {exitCode}.{diagnostics}");
            var contextMessage =
                $"Failed to mount ISO. The mounting tool '{toolName}' exited prematurely with code {exitCode}.{diagnostics}";

            // Expected user/environment condition (invalid or unsupported image, missing
            // Dokan, busy drive letter): Information level so it is never bug-reported.
            logErrors.Information(contextMessage);
            return new MountWaitResult(false, exitCode);
        }

        var timeoutDiagnostics = FormatToolDiagnostics(stdoutBuffer, stderrBuffer, outputLock);
        _logger.Debug(
            $"[MountXisoFiles.WaitForDriveMountAsync] Timed out waiting for '{defaultXbePath}' after {effectiveTimeout.TotalSeconds:0.###} seconds.{timeoutDiagnostics}");
        var timeoutContextMessage =
            $"Timed out waiting for the ISO to mount to '{driveRoot}'.{timeoutDiagnostics}";

        // A mount that never appears within the bounded wait (slow network/AV, unsupported
        // image) is an expected condition, not a bug.
        logErrors.Information(timeoutContextMessage);
        return new MountWaitResult(false, null);
    }

    /// <summary>
    ///     Adds a console line to a bounded buffer (the tool can be chatty while it runs).
    /// </summary>
    private static void AppendCapped(StringBuilder buffer, string? line, object outputLock)
    {
        const int maxCharacters = 4096;
        if (string.IsNullOrEmpty(line)) return;

        lock (outputLock)
        {
            if (buffer.Length >= maxCharacters) return;

            buffer.AppendLine(line);
            if (buffer.Length > maxCharacters) buffer.Length = maxCharacters;
        }
    }

    /// <summary>
    ///     Formats the captured tool output for the log: stderr first (the actual error),
    ///     then stdout when stderr is empty.
    /// </summary>
    private static string FormatToolDiagnostics(StringBuilder stdoutBuffer, StringBuilder stderrBuffer,
        object outputLock)
    {
        lock (outputLock)
        {
            var stderr = stderrBuffer.ToString().Trim();
            if (!string.IsNullOrEmpty(stderr)) return $" Tool error output: {stderr}";

            var stdout = stdoutBuffer.ToString().Trim();
            return string.IsNullOrEmpty(stdout) ? string.Empty : $" Tool output: {stdout}";
        }
    }

    internal readonly record struct MountWaitResult(bool MountSuccessful, int? ExitCode);
}