using System.Diagnostics;
using System.Text;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Lifecycle;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Launches games from temporary extracted ZIP archives (Unix fallback) for the
///     EBOOT.BIN, nested-file, and ScummVM flows, including cleanup through a
///     <see cref="LaunchSession" />.
/// </summary>
internal sealed class ZipExtractedArchiveLauncher
{
    private readonly ZipArchiveInspector _archiveInspector;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="ZipExtractedArchiveLauncher" /> class.</summary>
    /// <param name="archiveInspector">The archive extraction and nested-file inspector.</param>
    /// <param name="logger">The logger used for launch diagnostics.</param>
    internal ZipExtractedArchiveLauncher(ZipArchiveInspector archiveInspector, ILogger logger)
    {
        _archiveInspector = archiveInspector;
        _logger = logger;
    }

    private async Task<string?> ExtractArchiveAsync(string resolvedZipFilePath, string? logPath, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        try
        {
            return _archiveInspector.ExtractArchiveToTempDirectory(resolvedZipFilePath, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Expected user-input condition (corrupt/unsupported archive or I/O) - not a bug.
            _logger.Debug($"[MountZipFiles] Could not extract archive {resolvedZipFilePath}: {ex}");
            logErrors.Information(ex, $"Could not extract archive: {resolvedZipFilePath}");
            await messageBox.CouldNotLaunchGameAsync(logPath, _logger);
            return null;
        }
    }

    /// <summary>
    ///     Unix fallback for the RPCS3 flow: extracts the archive to a temporary directory
    ///     (Dokan/SimpleZipDrive are Windows-only), finds EBOOT.BIN and launches it.
    /// </summary>
    internal async Task LaunchEbootFromExtractedArchiveAsync(string resolvedZipFilePath, string selectedEmulatorName,
        ISystemManager selectedSystemManager, Emulator selectedEmulatorManager, string rawEmulatorParameters,
        IWindowContext windowContext, string? logPath, ILauncherService gameLauncher, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extractedDirectory = await ExtractArchiveAsync(resolvedZipFilePath, logPath, logErrors, messageBox,
            cancellationToken);
        if (extractedDirectory is null) return;

        await using var session = new LaunchSession(_logger);
        session.AddResource("ZIP extraction", () => _archiveInspector.TryDeleteDirectory(extractedDirectory));

        try
        {
            _logger.Debug($"[MountZipFiles] Archive extracted to {extractedDirectory}. Searching for EBOOT.BIN...");
            var ebootBinPath = FindEbootBin.FindEbootBinRecursive(extractedDirectory, logErrors, _logger);

            if (string.IsNullOrEmpty(ebootBinPath))
            {
                _logger.Debug($"[MountZipFiles] EBOOT.BIN not found in {extractedDirectory}.");
                logErrors.Information($"EBOOT.BIN not found inside archive: {resolvedZipFilePath}");
                await messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            _logger.Debug(
                $"[MountZipFiles] EBOOT.BIN found at: {ebootBinPath}. Proceeding to launch with {selectedEmulatorName}.");

            // Pass the original ZIP file path for display in notifications
            await gameLauncher.LaunchRegularEmulatorAsync(ebootBinPath, selectedEmulatorName, selectedSystemManager,
                selectedEmulatorManager, rawEmulatorParameters, windowContext, null, resolvedZipFilePath,
                cancellationToken);

            _logger.Debug($"[MountZipFiles] Emulator for {ebootBinPath} has exited.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountZipFiles] Exception during archive launch: {ex}");
            logErrors.Error(ex, $"Error launching archive {resolvedZipFilePath}");
            await messageBox.ThereWasAnErrorLaunchingThisGameAsync(logPath, _logger);
        }
    }

    /// <summary>
    ///     Unix fallback for the XBLA flow: extracts the archive to a temporary directory
    ///     (Dokan/SimpleZipDrive are Windows-only), finds the nested launchable file and launches it.
    /// </summary>
    internal async Task LaunchNestedFileFromExtractedArchiveAsync(string resolvedZipFilePath,
        string selectedEmulatorName, ISystemManager selectedSystemManager, Emulator selectedEmulatorManager,
        string rawEmulatorParameters, IWindowContext windowContext, string? logPath, ILauncherService gameLauncher,
        ILogger logErrors, IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extractedDirectory = await ExtractArchiveAsync(resolvedZipFilePath, logPath, logErrors, messageBox,
            cancellationToken);
        if (extractedDirectory is null) return;

        await using var session = new LaunchSession(_logger);
        session.AddResource("ZIP extraction", () => _archiveInspector.TryDeleteDirectory(extractedDirectory));

        try
        {
            _logger.Debug($"[MountZipFiles] Archive extracted to {extractedDirectory}. Searching for nested file...");
            var fileToLoad = _archiveInspector.FindNestedFile(extractedDirectory, logErrors);

            if (string.IsNullOrEmpty(fileToLoad))
            {
                _logger.Debug(
                    $"[MountZipFiles] No suitable file found in nested directory structure in {extractedDirectory}.");
                logErrors.Information($"No launchable file found inside archive: {resolvedZipFilePath}");
                await messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            _logger.Debug(
                $"[MountZipFiles] Nested file found at: {fileToLoad}. Proceeding to launch with {selectedEmulatorName}.");

            // Pass the original ZIP file path for display in notifications
            await gameLauncher.LaunchRegularEmulatorAsync(fileToLoad, selectedEmulatorName, selectedSystemManager,
                selectedEmulatorManager, rawEmulatorParameters, windowContext, null, resolvedZipFilePath,
                cancellationToken);

            _logger.Debug($"[MountZipFiles] Emulator for {fileToLoad} has exited.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountZipFiles] Exception during archive launch: {ex}");
            logErrors.Error(ex, $"Error launching archive {resolvedZipFilePath}");
            await messageBox.ThereWasAnErrorLaunchingThisGameAsync(logPath, _logger);
        }
    }

    /// <summary>
    ///     Unix fallback for the ScummVM flow: extracts the archive to a temporary directory
    ///     (Dokan/SimpleZipDrive are Windows-only) and runs ScummVM against that folder.
    /// </summary>
    internal async Task LaunchScummVmFromExtractedArchiveAsync(string resolvedZipFilePath,
        string selectedEmulatorName, ISystemManager selectedSystemManager, Emulator selectedEmulatorManager,
        string selectedEmulatorParameters, string? logPath, ILogger logErrors,
        IUserDialogService messageBox, ILauncherService? gameLauncher = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extractedDirectory = await ExtractArchiveAsync(resolvedZipFilePath, logPath, logErrors, messageBox,
            cancellationToken);
        if (extractedDirectory is null) return;

        await using var session = new LaunchSession(_logger);
        session.AddResource("ZIP extraction", () => _archiveInspector.TryDeleteDirectory(extractedDirectory));

        try
        {
            // Navigate into nested single-folder directories to find the actual game files location
            var gamePath = _archiveInspector.FindScummVmGamePath(extractedDirectory, logErrors);
            _logger.Debug($"[MountZipFiles] Launching ScummVM against extracted folder: {gamePath}");

            await LaunchScummVmWithGameRootAsync(gamePath, resolvedZipFilePath, selectedEmulatorName,
                selectedSystemManager, selectedEmulatorManager, selectedEmulatorParameters, logErrors,
                gameLauncher, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountZipFiles] Exception during ScummVM archive launch: {ex}");
            logErrors.Error(ex, $"Error launching archive with ScummVM: {resolvedZipFilePath}");
            await messageBox.ThereWasAnErrorLaunchingThisGameAsync(logPath, _logger);
        }
    }

    /// <summary>
    ///     Resolves the ScummVM executable and parameters and runs it against the given game
    ///     path (-p). Shared by the Windows mounted-drive flow and the Unix extracted-folder flow.
    /// </summary>
    internal async Task LaunchScummVmWithGameRootAsync(string scummVmPath, string resolvedZipFilePath,
        string selectedEmulatorName, ISystemManager selectedSystemManager, Emulator selectedEmulatorManager,
        // ReSharper disable once UnusedParameter.Local
        string selectedEmulatorParameters, ILogger logErrors, ILauncherService? gameLauncher = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 1. Resolve Emulator Path
        if (string.IsNullOrWhiteSpace(selectedEmulatorManager.EmulatorLocation))
        {
            throw new FileNotFoundException(
                $"Emulator executable path is not configured for '{selectedEmulatorName}'. " +
                "Please edit the system configuration and provide a valid emulator path.");
        }

        var resolvedEmulatorExePath =
            PathHelper.ResolveRelativeToAppDirectory(selectedEmulatorManager.EmulatorLocation);
        if (string.IsNullOrEmpty(resolvedEmulatorExePath) || !File.Exists(resolvedEmulatorExePath))
        {
            throw new FileNotFoundException(
                $"Emulator executable not found: {selectedEmulatorManager.EmulatorLocation}");
        }

        var resolvedEmulatorFolderPath = Path.GetDirectoryName(resolvedEmulatorExePath);
        if (string.IsNullOrEmpty(resolvedEmulatorFolderPath))
            throw new FileNotFoundException("Emulator executable folder could not be determined");

        // 2. Resolve Parameters
        var romSystemFolder = selectedSystemManager != null
            ? PathHelper.FindContainingSystemFolder(selectedSystemManager.SystemFolders,
                selectedSystemManager.PrimarySystemFolder, resolvedZipFilePath)
            : null;
        var resolvedParameters = PathHelper.ResolveParameterString(
            selectedEmulatorParameters,
            selectedSystemManager?.SystemFolders,
            resolvedEmulatorFolderPath,
            resolvedZipFilePath,
            romSystemFolder,
            Path.GetFileNameWithoutExtension(resolvedZipFilePath)
        );

        var arguments = $"-p \"{scummVmPath}\" {resolvedParameters} ";

        var psiEmulator = new ProcessStartInfo
        {
            FileName = resolvedEmulatorExePath,
            Arguments = arguments,
            WorkingDirectory = resolvedEmulatorFolderPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        _logger.Debug($"[MountZipFiles] Launching ScummVM:\n\n" +
                      $"Program Location: {psiEmulator.FileName}\n" +
                      $"Arguments: {psiEmulator.Arguments}\n" +
                      $"Working Directory: {psiEmulator.WorkingDirectory}");

        // 3. Launch Emulator
        using var emulatorProcess = new Process();
        emulatorProcess.StartInfo = psiEmulator;

        // Both pipes are redirected, so they must be drained: a full pipe would
        // block the child and WaitForExitAsync would never complete. The event handlers
        // run on thread-pool threads while the buffers are read after exit, so every
        // access is serialized through outputLock (StringBuilder is not thread-safe).
        var outputLock = new Lock();
        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();
        emulatorProcess.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.Data))
                lock (outputLock)
                    outputBuilder.AppendLine(args.Data);
        };
        emulatorProcess.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.Data))
                lock (outputLock)
                    errorBuilder.AppendLine(args.Data);
        };

        cancellationToken.ThrowIfCancellationRequested();
        emulatorProcess.Start();
        // ScummVM is launched directly (not through LaunchRegularEmulatorAsync), so tell the
        // launcher pipeline a process really started: play history/stats depend on it.
        gameLauncher?.ReportGameLaunchStarted();
        emulatorProcess.BeginOutputReadLine();
        emulatorProcess.BeginErrorReadLine();
        try
        {
            await emulatorProcess.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!emulatorProcess.HasExited)
                {
                    emulatorProcess.Kill(true);
                    emulatorProcess.WaitForExit(5000);
                }
            }
            catch
            {
                // Best effort during shutdown/cancellation.
            }

            throw;
        }

        _logger.Debug($"[MountZipFiles] ScummVM process has exited with code: {emulatorProcess.ExitCode}.");
        string? scummVmOutput = null;
        lock (outputLock)
        {
            if (outputBuilder.Length > 0 || errorBuilder.Length > 0)
                scummVmOutput = $"{outputBuilder} {errorBuilder}";
        }

        if (scummVmOutput is not null)
            _logger.Debug($"[MountZipFiles] ScummVM output: {scummVmOutput}");
    }
}
