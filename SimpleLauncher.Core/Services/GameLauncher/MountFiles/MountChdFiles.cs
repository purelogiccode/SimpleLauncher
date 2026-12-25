using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.BundledTools;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.PlatformServices;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Mounts CHD (Compressed Hunks of Data) disc images using CHDMounter — Dokan/WinFsp on
///     Windows, FUSE on Linux.
/// </summary>
public class MountChdFiles : IMountChdFiles
{
    private static readonly string ChdMounterRelativeDirectory = Path.Combine("tools", "CHDMounter");

    private readonly ILogger _logger;
    private readonly IPlatformCapabilities _platformCapabilities;
    private readonly IExternalLinkService _externalLinks;
    private readonly IConfiguration? _configuration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MountChdFiles" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="platformCapabilities">Host platform capabilities for mount backend selection.</param>
    /// <param name="externalLinks">Optional external-link adapter used for Dokan help pages.</param>
    /// <param name="configuration">Optional application configuration containing the Dokan URL.</param>
    public MountChdFiles(ILogger logger, IPlatformCapabilities platformCapabilities,
        IExternalLinkService? externalLinks = null, IConfiguration? configuration = null)
    {
        _logger = logger;
        _platformCapabilities = platformCapabilities;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
        _configuration = configuration;
    }

    private string ChdMounterRelativePath => GetPlatformExecutableRelativePath();

    /// <summary>
    ///     Mounts a CHD file and returns a disposable drive handle with the mounted path and drive letter.
    /// </summary>
    public async Task<MountChdDrive> MountAsync(string resolvedChdFilePath, string? consoleAlias, ILogger logErrors,
        IUserDialogService messageBox, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug(
            $"[MountChdFiles.MountAsync] Starting to mount CHD: {resolvedChdFilePath} (ConsoleAlias: {consoleAlias ?? "default"})");

        // Windows mounts through Dokan/WinFsp; Linux mounts through FUSE 3. The caller
        // (ChdMountStrategy) falls back to the managed CHDSharp conversion when this returns an
        // unmounted drive, so the Unix path logs at Information level and shows no message box.
        if (!_platformCapabilities.IsWindows)
            return await MountWithFuseAsync(resolvedChdFilePath, consoleAlias, logErrors, cancellationToken);

        if (!_platformCapabilities.SupportsDokanMounts)
        {
            const string errorMessage = "Dokan driver not found. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles.MountAsync] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return new MountChdDrive(logErrors, _logger);
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(ChdMounterRelativePath);

        _logger.Debug($"[MountChdFiles.MountAsync] Path to CHDMounter: {resolvedToolPath}");

        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            var errorMessage = $"CHDMounter not found at {ChdMounterRelativePath}. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles.MountAsync] Error: {errorMessage}");
            logErrors.Warning(errorMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return new MountChdDrive(logErrors, _logger);
        }

        var existingDrives = GetCurrentDriveLetters();
        _logger.Debug($"[MountChdFiles.MountAsync] Existing drives before mount: {string.Join(", ", existingDrives)}");

        var arguments = !string.IsNullOrEmpty(consoleAlias)
            ? $"/a \"{resolvedChdFilePath}\" /s:{consoleAlias}"
            : $"/a \"{resolvedChdFilePath}\"";

        var psiMount = new ProcessStartInfo
        {
            FileName = resolvedToolPath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(resolvedToolPath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        BundledToolPathResolver.ConfigureDotNetRollForward(psiMount);

        _logger.Debug("[MountChdFiles.MountAsync] Using auto-select drive letter (/a)");
        _logger.Debug($"[MountChdFiles.MountAsync] Arguments: {psiMount.Arguments}");

        var mountProcess = new Process { StartInfo = psiMount, EnableRaisingEvents = true };
        var errorOutput = new ConcurrentQueue<string>();

        try
        {
            if (!mountProcess.Start()) throw new InvalidOperationException("Failed to start the CHDMounter process.");

            mountProcess.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    errorOutput.Enqueue(e.Data);
            };
            mountProcess.BeginErrorReadLine();

            _logger.Debug($"[MountChdFiles.MountAsync] CHDMounter process started (ID: {mountProcess.Id}).");

            var chdFileName = Path.GetFileName(resolvedChdFilePath);
            var (mountSuccessful, detectedDrive, exitCode) = await WaitForDriveMountAndDetectAsync(existingDrives,
                mountProcess, mountProcess.Id, logErrors, errorOutput, chdFileName,
                cancellationToken: cancellationToken);

            if (!mountSuccessful || detectedDrive == null)
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }

                mountProcess.Dispose();
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, exitCode, _logger);
                return new MountChdDrive(logErrors, _logger);
            }

            var driveRoot = $"{detectedDrive.Value}:\\";
            _logger.Debug($"[MountChdFiles.MountAsync] CHD mounted successfully. Drive: {driveRoot}");
            return new MountChdDrive(mountProcess, driveRoot, detectedDrive.Value.ToString(), logErrors, _logger);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountChdFiles.MountAsync] CHD mount cancelled for {resolvedChdFilePath}.");
            KillProcessAndWaitForExit(mountProcess);
            mountProcess.Dispose();
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountChdFiles.MountAsync] Exception during CHD mounting: {ex}");
            var contextMessage = $"Error during CHD mount process for {resolvedChdFilePath}.\nException: {ex.Message}";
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
            return new MountChdDrive(logErrors, _logger);
        }
    }

    /// <summary>
    ///     Mounts a CHD file, locates a game file within the mounted drive, launches the emulator, and unmounts on exit.
    /// </summary>
    public async Task MountChdFileAndLoadAsync(
        string resolvedChdFilePath,
        string selectedSystemName,
        string selectedEmulatorName,
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string rawEmulatorParameters,
        IWindowContext windowContext,
        ILauncherService gameLauncher,
        ILogger logErrors,
        IUserDialogService messageBox,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug($"[MountChdFiles] Starting to mount CHD for game loading: {resolvedChdFilePath}");
        _logger.Debug($"[MountChdFiles] System: {selectedSystemName}, Emulator: {selectedEmulatorName}");

        // Platform first: the Windows tools are pruned from the Linux/macOS package (LB-14).
        if (!_platformCapabilities.IsWindows)
        {
            const string errorMessage = "Mounting CHD is not supported on this platform.";
            _logger.Debug($"[MountChdFiles] {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        if (!_platformCapabilities.SupportsDokanMounts)
        {
            const string errorMessage = "Dokan driver not found. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(ChdMounterRelativePath);

        _logger.Debug($"[MountChdFiles] Path to CHDMounter: {resolvedToolPath}");

        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            var errorMessage = $"CHDMounter not found at {ChdMounterRelativePath}. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles] Error: {errorMessage}");
            logErrors.Warning(errorMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        var existingDrives = GetCurrentDriveLetters();
        _logger.Debug($"[MountChdFiles] Existing drives before mount: {string.Join(", ", existingDrives)}");

        var psiMount = new ProcessStartInfo
        {
            FileName = resolvedToolPath,
            Arguments = $"/a \"{resolvedChdFilePath}\"",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(resolvedToolPath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        BundledToolPathResolver.ConfigureDotNetRollForward(psiMount);

        _logger.Debug("[MountChdFiles] ProcessStartInfo:");
        _logger.Debug($"[MountChdFiles] FileName: {psiMount.FileName}");
        _logger.Debug($"[MountChdFiles] Arguments: {psiMount.Arguments}");
        _logger.Debug($"[MountChdFiles] WorkingDirectory: {psiMount.WorkingDirectory}");

        Process? mountProcess = null;
        var errorOutput = new ConcurrentQueue<string>();
        await using var resources = new AsyncResourceScope(logErrors);
        var mountState = new ChdMountState();
        resources.Add("mounted CHD process", () =>
            ReleaseMountedChdProcessAsync(resolvedChdFilePath, mountState, logErrors));

        try
        {
            mountProcess = new Process { StartInfo = psiMount, EnableRaisingEvents = true };
            mountState.Process = mountProcess;

            _logger.Debug("[MountChdFiles] Starting CHDMounter process...");
            if (!mountProcess.Start()) throw new InvalidOperationException("Failed to start the CHDMounter process.");

            mountProcess.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    errorOutput.Enqueue(e.Data);
            };
            mountProcess.BeginErrorReadLine();

            var mountProcessId = mountProcess.Id;
            mountState.ProcessId = mountProcessId;
            _logger.Debug($"[MountChdFiles] CHDMounter process started (ID: {mountProcessId}).");

            var chdFileName = Path.GetFileName(resolvedChdFilePath);
            var (mountSuccessful, drive, exitCode) = await WaitForDriveMountAndDetectAsync(existingDrives, mountProcess,
                mountProcessId, logErrors, errorOutput, chdFileName, cancellationToken: cancellationToken);

            if (!mountSuccessful || drive == null)
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }

                // Leave disposal to the resource scope: mountState.Process still references
                // this process and ReleaseMountedChdProcessAsync must be able to inspect and
                // dispose it safely.
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, exitCode, _logger);
                return;
            }

            var driveRoot = $"{drive.Value}:\\";
            mountState.DriveRoot = driveRoot;
            _logger.Debug(
                $"[MountChdFiles] CHD mounted successfully on drive {drive.Value}:. Searching for game file...");

            var gameFilePath = FindGameFile(driveRoot, logErrors);

            if (string.IsNullOrEmpty(gameFilePath))
            {
                _logger.Debug($"[MountChdFiles] No suitable game file found in {driveRoot}.");
                throw new FileNotFoundException($"Could not find a game file within the mounted CHD at {driveRoot}.");
            }

            _logger.Debug(
                $"[MountChdFiles] Game file found at: {gameFilePath}. Proceeding to launch with {selectedEmulatorName}.");

            await gameLauncher.LaunchRegularEmulatorAsync(gameFilePath, selectedEmulatorName, selectedSystemManager,
                selectedEmulatorManager, rawEmulatorParameters, windowContext, null, resolvedChdFilePath,
                cancellationToken);

            _logger.Debug($"[MountChdFiles] Emulator for {gameFilePath} has exited.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountChdFiles] CHD mount/launch preparation cancelled for {resolvedChdFilePath}.");
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountChdFiles] Exception during CHD mounting or launching: {ex}");
            var exitCodeInfoInCatch = GetProcessExitCodeOrNull(mountProcess) is { } catchExitCode
                ? $"Exit Code: {catchExitCode}"
                : "Process was still running or exit state unknown.";
            var contextMessage = $"Error during CHD mount/launch process for {resolvedChdFilePath}.\n" +
                                 $"Exception: {ex.Message}\n" +
                                 $"{exitCodeInfoInCatch}";
            logErrors.Error(ex, contextMessage);

            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
        }
    }

    /// <summary>
    ///     Mounts a CHD file with an explicit console alias, locates a game file, launches the emulator, and unmounts on exit.
    /// </summary>
    public async Task MountChdFileAndLoadWithConsoleAliasAsync(
        string resolvedChdFilePath,
        string selectedSystemName,
        string selectedEmulatorName,
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string rawEmulatorParameters,
        IWindowContext windowContext,
        ILauncherService gameLauncher,
        string? consoleAlias,
        ILogger logErrors,
        IUserDialogService messageBox,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug(
            $"[MountChdFiles] Starting to mount CHD with console alias for game loading: {resolvedChdFilePath}");
        _logger.Debug(
            $"[MountChdFiles] System: {selectedSystemName}, Emulator: {selectedEmulatorName}, ConsoleAlias: {consoleAlias ?? "auto"}");

        // Platform first: the Windows tools are pruned from the Linux/macOS package (LB-14).
        if (!_platformCapabilities.IsWindows)
        {
            const string errorMessage = "Mounting CHD is not supported on this platform.";
            _logger.Debug($"[MountChdFiles] {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        if (!_platformCapabilities.SupportsDokanMounts)
        {
            const string errorMessage = "Dokan driver not found. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles] Error: {errorMessage}");
            logErrors.Information(errorMessage);
            await messageBox.DokanDriverNotInstalledAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(ChdMounterRelativePath);

        _logger.Debug($"[MountChdFiles] Path to CHDMounter: {resolvedToolPath}");

        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            var errorMessage = $"CHDMounter not found at {ChdMounterRelativePath}. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles] Error: {errorMessage}");
            logErrors.Warning(errorMessage);
            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
            return;
        }

        var existingDrives = GetCurrentDriveLetters();
        _logger.Debug($"[MountChdFiles] Existing drives before mount: {string.Join(", ", existingDrives)}");

        var arguments = !string.IsNullOrEmpty(consoleAlias)
            ? $"\"{resolvedChdFilePath}\" /a /s:{consoleAlias}"
            : $"\"{resolvedChdFilePath}\" /a";

        var psiMount = new ProcessStartInfo
        {
            FileName = resolvedToolPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(resolvedToolPath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        BundledToolPathResolver.ConfigureDotNetRollForward(psiMount);

        _logger.Debug("[MountChdFiles] ProcessStartInfo:");
        _logger.Debug($"[MountChdFiles] FileName: {psiMount.FileName}");
        _logger.Debug($"[MountChdFiles] Arguments: {psiMount.Arguments}");
        _logger.Debug($"[MountChdFiles] WorkingDirectory: {psiMount.WorkingDirectory}");

        Process? mountProcess = null;
        var errorOutput = new ConcurrentQueue<string>();
        await using var resources = new AsyncResourceScope(logErrors);
        var mountState = new ChdMountState();
        resources.Add("mounted CHD process", () =>
            ReleaseMountedChdProcessAsync(resolvedChdFilePath, mountState, logErrors));

        try
        {
            mountProcess = new Process { StartInfo = psiMount, EnableRaisingEvents = true };
            mountState.Process = mountProcess;

            _logger.Debug("[MountChdFiles] Starting CHDMounter process...");
            if (!mountProcess.Start()) throw new InvalidOperationException("Failed to start the CHDMounter process.");

            mountProcess.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    errorOutput.Enqueue(e.Data);
            };
            mountProcess.BeginErrorReadLine();

            var mountProcessId = mountProcess.Id;
            mountState.ProcessId = mountProcessId;
            _logger.Debug($"[MountChdFiles] CHDMounter process started (ID: {mountProcessId}).");

            var chdFileName = Path.GetFileName(resolvedChdFilePath);
            var (mountSuccessful, drive, exitCode) = await WaitForDriveMountAndDetectAsync(existingDrives, mountProcess,
                mountProcessId, logErrors, errorOutput, chdFileName, cancellationToken: cancellationToken);

            if (!mountSuccessful || drive == null)
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }

                // Leave disposal to the resource scope: mountState.Process still references
                // this process and ReleaseMountedChdProcessAsync must be able to inspect and
                // dispose it safely.
                await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, exitCode, _logger);
                return;
            }

            var driveRoot = $"{drive.Value}:\\";
            mountState.DriveRoot = driveRoot;
            _logger.Debug(
                $"[MountChdFiles] CHD mounted successfully on drive {drive.Value}:. Searching for game file...");

            var gameFilePath = FindGameFile(driveRoot, logErrors);

            if (string.IsNullOrEmpty(gameFilePath))
            {
                _logger.Debug($"[MountChdFiles] No suitable game file found in {driveRoot}.");
                throw new FileNotFoundException($"Could not find a game file within the mounted CHD at {driveRoot}.");
            }

            _logger.Debug(
                $"[MountChdFiles] Game file found at: {gameFilePath}. Proceeding to launch with {selectedEmulatorName}.");

            await gameLauncher.LaunchRegularEmulatorAsync(gameFilePath, selectedEmulatorName, selectedSystemManager,
                selectedEmulatorManager, rawEmulatorParameters, windowContext, null, resolvedChdFilePath,
                cancellationToken);

            _logger.Debug($"[MountChdFiles] Emulator for {gameFilePath} has exited.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountChdFiles] CHD mount/launch preparation cancelled for {resolvedChdFilePath}.");
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountChdFiles] Exception during CHD mounting or launching: {ex}");
            var exitCodeInfoInCatch = GetProcessExitCodeOrNull(mountProcess) is { } catchExitCode
                ? $"Exit Code: {catchExitCode}"
                : "Process was still running or exit state unknown.";
            var contextMessage = $"Error during CHD mount/launch process for {resolvedChdFilePath}.\n" +
                                 $"Exception: {ex.Message}\n" +
                                 $"{exitCodeInfoInCatch}";
            logErrors.Error(ex, contextMessage);

            await messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
        }
    }

    /// <summary>
    ///     Determines the CHDMounter console alias for a given system name and emulator name.
    ///     Preserves the previous mounting routine: most systems mount as virtual CUE/BIN
    ///     (raw 2352) so emulators receive .cue/.bin files; only PS2/PS3/Xbox/Xbox 360 use
    ///     filesystem parsing, PSP and xemu use ISO RAW (single image.iso), 3DO uses
    ///     CUE/BIN 2048 (cooked). Aliases per CHDMounter README.
    /// </summary>
    public string? GetConsoleAliasFromSystemName(string systemName, string emulatorName, string? emulatorLocation,
        ILogger logErrors)
    {
        if (string.IsNullOrEmpty(systemName)) return null;

        // ── Emulator-specific overrides ──────────────────────────────────────────
        // These emulators require a specific virtual export mode to launch CHDs:
        //   Final Burn Alpha (fba64.exe) → CUE/ISO/WAV 2048
        //   Final Burn Neo (fbneo64.exe) → CUE/BIN 2352
        //   Nebula (nebula.exe)           → CUE/ISO 2048
        //   Raine (raine.exe)             → CUE/ISO/WAV 2352
        var emulatorMatch = emulatorName ?? string.Empty;
        var locationMatch = emulatorLocation ?? string.Empty;

        if (emulatorMatch.Contains("FBAlpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FB Alpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FinalBurnAlpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("Final Burn Alpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FinalBurn Alpha", StringComparison.OrdinalIgnoreCase) ||
            locationMatch.Contains("fba64.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "cueisowav2048";
        }

        if (emulatorMatch.Contains("FBNeo", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FB Neo", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FinalBurnNeo", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("Final Burn Neo", StringComparison.OrdinalIgnoreCase) ||
            emulatorMatch.Contains("FinalBurn Neo", StringComparison.OrdinalIgnoreCase) ||
            locationMatch.Contains("fbneo64.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (emulatorMatch.Contains("Nebula", StringComparison.OrdinalIgnoreCase) ||
            locationMatch.Contains("nebula.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "cueiso2048";
        }

        if (emulatorMatch.Contains("raine", StringComparison.OrdinalIgnoreCase) ||
            locationMatch.Contains("raine.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "cueisowav2352";
        }

        if ((systemName.Contains("AMIGA CD", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("AMIGACD", StringComparison.OrdinalIgnoreCase)) &&
            !systemName.Contains("CD32", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("AMIGA CD32", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("AMIGACD32", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("CD32", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("CD-I", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("CDI", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PHILIPS CDI", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PHILIPSCDI", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("DREAMCAST", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("SEGA DREAMCAST", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("FM Towns", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("FMTowns", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("NEOGEO CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("NEO GEO CD", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("PCE-CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PC ENGINE CD", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("PC-FX", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PCFX", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        // PSP must be checked before the PS1 family: "PlayStation Portable" contains
        // "PlayStation" and would otherwise match the PS1 cue/bin alias.
        if (systemName.Contains("PSP", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PLAYSTATION PORTABLE", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("SONY PSP", StringComparison.OrdinalIgnoreCase))
        {
            return "isoraw2352";
        }

        if ((systemName.Contains("PS1", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("PSX1", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("PSX 1", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("PLAY 1", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("PLAYSTATION 1", StringComparison.OrdinalIgnoreCase) ||
             systemName.Contains("PLAYSTATION", StringComparison.OrdinalIgnoreCase)) &&
            !systemName.Contains('2') &&
            !systemName.Contains('3') &&
            !systemName.Contains("PORTABLE", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("PS2", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PSX2", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PSX 2", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PLAY 2", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PLAYSTATION 2", StringComparison.OrdinalIgnoreCase))
        {
            return "ps2";
        }

        if (systemName.Contains("PS3", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PSX3", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PSX 3", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PLAY 3", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PLAYSTATION 3", StringComparison.OrdinalIgnoreCase))
        {
            return "ps3";
        }

        if (systemName.Contains("SATURN", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("SEGA SATURN", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        // Sega Genesis CD / Mega Drive CD / Sega CD / Mega CD
        if (systemName.Contains("GENESIS CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("SEGA CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("MEGA CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("GENESISCD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("SEGACD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("MEGACD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("Sega Genesis CD", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("Mega Drive CD", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2352";
        }

        if (systemName.Contains("3DO", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("PANASONIC 3DO", StringComparison.OrdinalIgnoreCase))
        {
            return "cuebin2048";
        }

        if (systemName.Contains("XBOX", StringComparison.OrdinalIgnoreCase) &&
            !systemName.Contains("360", StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(emulatorName) &&
                emulatorName.Contains("xemu", StringComparison.OrdinalIgnoreCase))
            {
                return "isoraw2352";
            }

            return "xbox";
        }

        if (systemName.Contains("XBOX 360", StringComparison.OrdinalIgnoreCase) ||
            systemName.Contains("XBOX360", StringComparison.OrdinalIgnoreCase))
        {
            return "xbox360";
        }

        return "cuebin2352";
    }

    /// <summary>
    ///     Terminates all running CHDMounter processes to ensure clean unmounting.
    /// </summary>
    public void KillAllChdMounterProcesses(ILogger logErrors)
    {
        var processNames = new[] { "CHDMounter", "CHDMounter_arm64" };

        try
        {
            foreach (var processName in processNames)
            {
                var processes = Process.GetProcessesByName(processName);
                if (processes.Length == 0)
                {
                    _logger.Debug($"[MountChdFiles.KillAllChdMounterProcesses] No {processName} processes found.");
                    continue;
                }

                _logger.Debug(
                    $"[MountChdFiles.KillAllChdMounterProcesses] Found {processes.Length} {processName} process(es) to kill.");

                foreach (var process in processes)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            _logger.Debug(
                                $"[MountChdFiles.KillAllChdMounterProcesses] Killing {processName} (ID: {process.Id}).");
                            process.Kill(true);
                            process.WaitForExit(5000);
                            _logger.Debug(
                                $"[MountChdFiles.KillAllChdMounterProcesses] {processName} (ID: {process.Id}) terminated. Exit code: {process.ExitCode}.");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(
                            $"[MountChdFiles.KillAllChdMounterProcesses] Failed to kill {processName} (ID: {process.Id}): {ex.Message}");
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(
                $"[MountChdFiles.KillAllChdMounterProcesses] Error enumerating CHDMounter processes: {ex.Message}");
        }
    }

    /// <summary>
    ///     Determines the CHDMounter executable relative path for the running OS/architecture.
    ///     The tool ships one payload per OS/architecture under tools\CHDMounter\&lt;rid&gt;\; anything
    ///     else falls back to the x64 name so DI construction stays inert and the tool check
    ///     reports the problem (LB-14).
    /// </summary>
    private string GetPlatformExecutableRelativePath()
    {
        var operatingSystem = _platformCapabilities.IsWindows ? "win" : "linux";
        var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var executableName = _platformCapabilities.IsWindows ? "CHDMounter.exe" : "CHDMounter";

        return Path.Combine(ChdMounterRelativeDirectory, $"{operatingSystem}-{architecture}", executableName);
    }

    private static HashSet<char> GetCurrentDriveLetters()
    {
        return Environment.GetLogicalDrives()
            .Select(static d => char.ToUpper(d[0], CultureInfo.InvariantCulture))
            .ToHashSet();
    }

    internal async Task<(bool Success, char? DriveLetter, int? ExitCode)> WaitForDriveMountAndDetectAsync(
        HashSet<char> existingDrives, Process mountProcess, int processId, ILogger logErrors,
        ConcurrentQueue<string> errorOutput, string chdFileName,
        TimeSpan? timeout = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromMilliseconds(240 * 500);
        var effectivePollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);
        char? detectedDrive = null;

        _logger.Debug(
            $"[MountChdFiles.WaitForDriveMountAndDetectAsync] Polling for new drive to appear for '{chdFileName}' (max {effectiveTimeout.TotalSeconds:0.###}s)...");

        var result = await PollingHelper.WaitUntilAsync(
            () =>
            {
                var currentDrives = GetCurrentDriveLetters();
                var newDrives = currentDrives.Except(existingDrives).ToList();
                if (newDrives.Count == 0) return false;
                detectedDrive = newDrives[0];
                return true;
            },
            effectiveTimeout,
            effectivePollInterval,
            abortCondition: () => mountProcess.HasExited,
            cancellationToken: cancellationToken);

        if (result.Succeeded && detectedDrive is { } drive)
        {
            _logger.Debug(
                $"[MountChdFiles.WaitForDriveMountAndDetectAsync] Found new drive '{drive}:' after {result.Elapsed.TotalSeconds:F1} seconds. Mount successful!");
            return (true, drive, null);
        }

        if (result.Aborted)
        {
            var exitCode = mountProcess.ExitCode;
            var contextMessage = exitCode == -1073741515
                ? $"Failed to mount CHD. The CHDMounter tool exited prematurely with code {exitCode} (STATUS_DLL_NOT_FOUND). This indicates that the Dokan library is not installed."
                : $"Failed to mount CHD. The CHDMounter tool exited prematurely with code {exitCode}.";

            if (errorOutput is { Count: > 0 })
            {
                contextMessage += "\n\n=== CHDMounter error output ===\n" +
                                  string.Join(Environment.NewLine, errorOutput);
            }

            _logger.Debug(
                $"[MountChdFiles.WaitForDriveMountAndDetectAsync] CHDMounter process (ID: {processId}) exited prematurely during polling. {contextMessage}");
            // Expected condition (mount failed; user already gets UI feedback): not a bug,
            // keep it out of the bug report service.
            logErrors.Information(contextMessage);
            return (false, null, exitCode);
        }

        _logger.Debug(
            $"[MountChdFiles.WaitForDriveMountAndDetectAsync] Timed out waiting for new drive after {effectiveTimeout.TotalSeconds:0.###} seconds.");
        var timeoutContextMessage = $"Timed out waiting for the CHD to mount '{chdFileName}'. No new drive detected.";

        if (errorOutput is { Count: > 0 })
        {
            timeoutContextMessage +=
                "\n\n=== CHDMounter error output ===\n" + string.Join(Environment.NewLine, errorOutput);
        }

        // Expected condition (mount timeout; user already gets UI feedback): not a bug,
        // keep it out of the bug report service.
        logErrors.Information(timeoutContextMessage);
        return (false, null, null);
    }

    /// <summary>
    ///     Linux mount path: the CHDMounter Linux build mounts through FUSE 3. The auto-selected
    ///     mount point cannot be discovered from outside the tool, so the launcher passes an
    ///     explicit one (a directory it owns) and removes it once the FUSE session ends. Failures
    ///     are expected user-environment conditions (no FUSE, no .NET runtime, missing payload);
    ///     they are logged at Information level without message boxes because the caller falls
    ///     back to the managed CHDSharp conversion.
    /// </summary>
    private async Task<MountChdDrive> MountWithFuseAsync(string resolvedChdFilePath, string? consoleAlias,
        ILogger logErrors, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_platformCapabilities.SupportsFuseMounts)
        {
            const string message = "FUSE is not available on this system; skipping the CHDMounter mount.";
            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] {message}");
            logErrors.Information(message);
            return new MountChdDrive(logErrors, _logger);
        }

        var resolvedToolPath = PathHelper.ResolveRelativeToAppDirectory(ChdMounterRelativePath);
        _logger.Debug($"[MountChdFiles.MountWithFuseAsync] Path to CHDMounter: {resolvedToolPath}");

        if (string.IsNullOrWhiteSpace(resolvedToolPath) || !File.Exists(resolvedToolPath))
        {
            var errorMessage = $"CHDMounter not found at {ChdMounterRelativePath}. Cannot mount CHD.";
            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] {errorMessage}");
            logErrors.Information(errorMessage);
            return new MountChdDrive(logErrors, _logger);
        }

        var mountPoint = Path.Combine(Path.GetTempPath(), "SimpleLauncher",
            "chd-mount-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mountPoint);

        var arguments = !string.IsNullOrEmpty(consoleAlias)
            ? $"/s:{consoleAlias} \"{resolvedChdFilePath}\" \"{mountPoint}\""
            : $"\"{resolvedChdFilePath}\" \"{mountPoint}\"";

        var psiMount = new ProcessStartInfo
        {
            FileName = resolvedToolPath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(resolvedToolPath) ?? AppDomain.CurrentDomain.BaseDirectory
        };
        BundledToolPathResolver.ConfigureDotNetRollForward(psiMount);

        _logger.Debug($"[MountChdFiles.MountWithFuseAsync] Arguments: {psiMount.Arguments}");

        var mountProcess = new Process { StartInfo = psiMount, EnableRaisingEvents = true };
        var errorOutput = new ConcurrentQueue<string>();

        try
        {
            if (!mountProcess.Start()) throw new InvalidOperationException("Failed to start the CHDMounter process.");

            mountProcess.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) errorOutput.Enqueue(e.Data);
            };
            mountProcess.BeginErrorReadLine();

            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] CHDMounter process started (ID: {mountProcess.Id}).");

            var chdFileName = Path.GetFileName(resolvedChdFilePath);
            var (mountSuccessful, _) = await WaitForFuseMountAndDetectAsync(mountPoint, mountProcess,
                mountProcess.Id, logErrors, errorOutput, chdFileName,
                cancellationToken: cancellationToken);

            if (!mountSuccessful)
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }
                mountProcess.Dispose();
                FuseValidation.TryUnmount(mountPoint, _logger);
                await TryDeleteMountPointDirectoryAsync(mountPoint);
                return new MountChdDrive(logErrors, _logger);
            }

            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] CHD mounted successfully at {mountPoint}.");
            return new MountChdDrive(mountProcess, mountPoint, "", logErrors, _logger);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] FUSE mount cancelled for {resolvedChdFilePath}.");
            KillProcessAndWaitForExit(mountProcess);
            mountProcess.Dispose();
            FuseValidation.TryUnmount(mountPoint, _logger);
            await TryDeleteMountPointDirectoryAsync(mountPoint);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountChdFiles.MountWithFuseAsync] Exception during CHD mounting: {ex}");
            logErrors.Information($"Error during CHD mount process for {resolvedChdFilePath}: {ex.Message}");

            try
            {
                if (!mountProcess.HasExited)
                {
                    mountProcess.Kill(true);
                    mountProcess.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
                // Start() itself failed: there is no process to kill.
            }

            mountProcess.Dispose();
            FuseValidation.TryUnmount(mountPoint, _logger);
            await TryDeleteMountPointDirectoryAsync(mountPoint);
            return new MountChdDrive(logErrors, _logger);
        }
    }

    /// <summary>
    ///     Polls until the FUSE mount point exposes the mounted filesystem. The mount point is a
    ///     plain (empty) directory before the FUSE session is up, so a non-empty listing marks the
    ///     mount as ready; an early process exit reports the failure with its stderr output.
    /// </summary>
    internal async Task<(bool Success, int? ExitCode)> WaitForFuseMountAndDetectAsync(string mountPoint,
        Process mountProcess, int processId, ILogger logErrors, ConcurrentQueue<string> errorOutput,
        string chdFileName, TimeSpan? timeout = null, TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromMilliseconds(60 * 500);
        var effectivePollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);

        _logger.Debug(
            $"[MountChdFiles.WaitForFuseMountAndDetectAsync] Polling for the FUSE mount at '{mountPoint}' for '{chdFileName}' (max {effectiveTimeout.TotalSeconds:0.###}s)...");

        var result = await PollingHelper.WaitUntilAsync(
            () => IsFuseMountReady(mountPoint),
            effectiveTimeout,
            effectivePollInterval,
            abortCondition: () => mountProcess.HasExited,
            cancellationToken: cancellationToken);

        if (result.Succeeded)
        {
            _logger.Debug(
                $"[MountChdFiles.WaitForFuseMountAndDetectAsync] FUSE mount is ready after {result.Elapsed.TotalSeconds:F1} seconds.");
            return (true, null);
        }

        if (result.Aborted)
        {
            var exitCode = mountProcess.ExitCode;
            var contextMessage =
                $"Failed to mount CHD. The CHDMounter tool exited prematurely with code {exitCode} " +
                "(FUSE device or .NET runtime unavailable).";

            if (errorOutput is { Count: > 0 })
            {
                contextMessage += "\n\n=== CHDMounter error output ===\n" +
                                  string.Join(Environment.NewLine, errorOutput);
            }

            _logger.Debug(
                $"[MountChdFiles.WaitForFuseMountAndDetectAsync] CHDMounter process (ID: {processId}) exited prematurely during polling. {contextMessage}");
            // Expected user-environment condition (the caller falls back to the managed
            // conversion): not a bug.
            logErrors.Information(contextMessage);
            return (false, exitCode);
        }

        var timeoutContextMessage = $"Timed out waiting for the CHD to mount '{chdFileName}' at '{mountPoint}'.";

        if (errorOutput is { Count: > 0 })
        {
            timeoutContextMessage +=
                "\n\n=== CHDMounter error output ===\n" + string.Join(Environment.NewLine, errorOutput);
        }

        // Expected condition (mount timeout; the caller falls back to the managed conversion):
        // not a bug.
        logErrors.Information(timeoutContextMessage);
        return (false, null);
    }

    private static bool IsFuseMountReady(string mountPoint)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(mountPoint).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void KillProcessAndWaitForExit(Process process, int timeoutMilliseconds = 5000)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(timeoutMilliseconds);
            }
        }
        catch
        {
            // Cleanup is best-effort; the cancellation exception is the meaningful outcome.
        }
    }

    private async Task TryDeleteMountPointDirectoryAsync(string directory)
    {
        for (var attempt = 0; attempt < 5 && Directory.Exists(directory); attempt++)
        {
            try
            {
                Directory.Delete(directory);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200);
            }
        }

        if (Directory.Exists(directory))
            _logger.Debug($"[MountChdFiles] Could not remove the temporary mount point '{directory}'.");
    }

    private sealed class ChdMountState
    {
        public Process? Process { get; set; }
        public int ProcessId { get; set; } = -1;
        public string? DriveRoot { get; set; }
    }

    /// <summary>
    ///     Terminates a CHDMounter process after a game-loading mount, waits briefly for the
    ///     virtual drive to disappear, and disposes the process handle.
    /// </summary>
    private async ValueTask ReleaseMountedChdProcessAsync(string resolvedChdFilePath, ChdMountState state,
        ILogger logErrors)
    {
        var mountProcess = state.Process;
        var mountProcessId = state.ProcessId;
        var driveRoot = state.DriveRoot;

        _logger.Debug(
            $"[MountChdFiles] Entering cleanup for {resolvedChdFilePath}. Mount Process ID: {mountProcessId}");
        var processAlreadyExited = mountProcess is null || IsProcessExited(mountProcess);
        if (mountProcess != null && mountProcessId != -1 && !processAlreadyExited)
        {
            _logger.Debug(
                $"[MountChdFiles] Attempting to unmount by terminating CHDMounter (ID: {mountProcessId}).");
            try
            {
                mountProcess.Kill(true);
                _logger.Debug(
                    $"[MountChdFiles] Kill signal sent to CHDMounter (ID: {mountProcessId}). Waiting for process to exit (up to 20s).");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                try
                {
                    await mountProcess.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    _logger.Debug(
                        $"[MountChdFiles] Timeout (20s) waiting for CHDMounter (ID: {mountProcessId}) to exit after Kill.");
                }

                if (IsProcessExited(mountProcess, out var exitCode))
                {
                    _logger.Debug(
                        $"[MountChdFiles] CHDMounter (ID: {mountProcessId}) terminated. Exit code: {exitCode.ToString(CultureInfo.InvariantCulture)}.");
                }
                else
                {
                    _logger.Debug(
                        $"[MountChdFiles] CHDMounter (ID: {mountProcessId}) did NOT terminate after Kill signal and 20s wait.");
                }
            }
            catch (InvalidOperationException ioEx)
            {
                if (ioEx.Message.Contains("process has already exited", StringComparison.OrdinalIgnoreCase) ||
                    ioEx.Message.Contains("No process is associated", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.Debug(
                        $"[MountChdFiles] CHDMounter (ID: {mountProcessId}) already exited: {ioEx.Message}");
                }
                else
                {
                    _logger.Debug(
                        $"[MountChdFiles] InvalidOperationException while terminating CHDMounter (ID: {mountProcessId}): {ioEx}");
                    logErrors.Error(ioEx, "Unexpected InvalidOperationException during CHDMounter termination");
                }
            }
            catch (Exception termEx)
            {
                _logger.Debug(
                    $"[MountChdFiles] Exception while terminating CHDMounter (ID: {mountProcessId}): {termEx}");
                logErrors.Error(termEx, $"Failed to terminate CHDMounter (ID: {mountProcessId}) for unmounting.");
            }
        }
        else if (mountProcessId != -1)
        {
            var exitCodeStr = mountProcess is not null && IsProcessExited(mountProcess, out var exitCode)
                ? exitCode.ToString(CultureInfo.InvariantCulture)
                : "N/A";
            _logger.Debug(
                $"[MountChdFiles] CHDMounter (ID: {mountProcessId}) had already exited. Exit code likely {exitCodeStr}.");
        }
        else
        {
            _logger.Debug(
                "[MountChdFiles] CHDMounter process was not started successfully. No termination needed");
        }

        mountProcess?.Dispose();

        await Task.Delay(2000);
        if (Directory.Exists(driveRoot))
            _logger.Debug($"[MountChdFiles] WARNING: Drive {driveRoot} still exists after attempting to unmount.");
        else
            _logger.Debug($"[MountChdFiles] Drive {driveRoot} successfully unmounted.");
    }

    private static bool IsProcessExited(Process process)
    {
        return IsProcessExited(process, out _);
    }

    /// <summary>
    ///     Returns the exit code when the process has already exited, or null when it is still
    ///     running or has no associated process (for example after Start() itself failed).
    ///     Process.HasExited throws InvalidOperationException in the latter case.
    /// </summary>
    private static int? GetProcessExitCodeOrNull(Process? process)
    {
        if (process is null) return null;

        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsProcessExited(Process process, out int exitCode)
    {
        exitCode = 0;
        try
        {
            if (!process.HasExited) return false;
            exitCode = process.ExitCode;
            return true;
        }
        catch (InvalidOperationException)
        {
            // The Process object was already disposed or has no associated process.
            return true;
        }
    }

    private string? FindGameFile(string driveRoot, ILogger logErrors)
    {
        try
        {
            _logger.Debug($"[MountChdFiles.FindGameFile] Searching for game file in {driveRoot}...");

            if (!Directory.Exists(driveRoot))
            {
                _logger.Debug($"[MountChdFiles.FindGameFile] Drive {driveRoot} does not exist.");
                return null;
            }

            var allFiles = Directory.GetFiles(driveRoot, "*", SearchOption.AllDirectories);
            if (allFiles.Length == 0)
            {
                _logger.Debug($"[MountChdFiles.FindGameFile] No files found in {driveRoot}.");
                return null;
            }

            _logger.Debug($"[MountChdFiles.FindGameFile] Found {allFiles.Length} files in {driveRoot}.");

            foreach (var file in allFiles) _logger.Debug($"[MountChdFiles.FindGameFile] Found: {file}");

            return allFiles[0];
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountChdFiles.FindGameFile] Error searching for game file in {driveRoot}: {ex.Message}");
            logErrors.Error(ex, $"Error in FindGameFile searching {driveRoot}");
            return null;
        }
    }
}