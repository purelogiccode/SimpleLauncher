using System.ComponentModel;
using System.Diagnostics;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Lifecycle;
using CheckApplicationControlPolicyService = SimpleLauncher.Core.Services.CheckApplicationControlPolicyService;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

internal partial class LauncherService
{
    public async Task LaunchRegularEmulatorAsync(
        string resolvedFilePath,
        string selectedEmulatorName,
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string rawEmulatorParameters,
        IWindowContext windowContext,
        ILoadingState? loadingStateProvider,
        string? originalFilePathForDisplay = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastPlayTime = TimeSpan.Zero;

        // Use the original file path for display when provided (e.g., mounted/extracted
        // files) so toasts show the original archive name (WPF LaunchRegularEmulatorAsync parity).
        var displayFilePath = originalFilePathForDisplay ?? resolvedFilePath;
        var originalFileName = Path.GetFileNameWithoutExtension(displayFilePath);

        // Group Files by Folder passes a directory: never treat its name as a file
        // extension (e.g., a folder named "Game.ZIP" must not enter the ZIP branch).
        var isDirectory = Directory.Exists(resolvedFilePath);
        var ext = isDirectory ? "" : Path.GetExtension(resolvedFilePath).ToUpperInvariant();
        var actualFilePath = resolvedFilePath;
        var emulatorName = selectedEmulatorManager.EmulatorName ?? "";
        var emulatorLocation = selectedEmulatorManager.EmulatorLocation ?? "";

        // Track resources acquired for this launch (temporary extraction directories and
        // mounted drives) and release them in reverse order after the emulator exits or
        // the launch fails/returns early.
        var launchSession = _currentLaunch.Value;
        var ownsLaunchSession = launchSession is null;
        if (launchSession is null)
        {
            launchSession = new LaunchSession(_logger, _timeProvider);
            _currentLaunch.Value = launchSession;
        }

        // The overlay state is reference-counted: every SetLoadingState(true) below has a
        // matching SetLoadingState(false) in a finally block, so no path (including
        // exceptions and early returns) can leave the overlay stuck.
        loadingStateProvider?.SetLoadingState(true, _localization.GetString("Preparing", "Preparing..."));

        try
        {
            // ── Direct-launch games (.bat/.cmd/.lnk/.url/.exe) — the game IS the executable.
            // Matches the original SimpleLauncher dispatch: no emulator, no config handlers.
            switch (ext)
            {
                case ".BAT" or ".CMD":
                    await RunBatchFileAsync(resolvedFilePath, selectedEmulatorManager, windowContext,
                        loadingStateProvider, cancellationToken);
                    return;
                case ".LNK" or ".URL":
                    await LaunchShortcutFileAsync(resolvedFilePath, selectedEmulatorManager, windowContext,
                        loadingStateProvider, cancellationToken);
                    return;
                case ".EXE":
                    await LaunchExecutableAsync(resolvedFilePath, selectedEmulatorManager, windowContext,
                        cancellationToken);
                    return;
                case ".SH" when !OperatingSystem.IsWindows():
                    await RunShellScriptAsync(resolvedFilePath, cancellationToken);
                    return;
            }

            // ── File-type dispatch ──
            switch (ext)
            {
                case ".ZIP":
                case ".7Z":
                case ".RAR":
                {
                    // ZIP mounting strategies (mirror of the WPF ZipMountStrategy): RPCS3
                    // games are mounted and EBOOT.BIN is located, ScummVM games get the
                    // archive extracted to its data folder, XBLA games are searched for a
                    // launchable file. These paths handle the whole launch themselves.
                    var isRpcs3 = emulatorName.Contains("RPCS3", StringComparison.OrdinalIgnoreCase);
                    var isScummVm =
                        selectedSystemManager.SystemName.Contains("Scumm", StringComparison.OrdinalIgnoreCase);
                    var isXbla = selectedSystemManager.SystemName.Contains("xbla", StringComparison.OrdinalIgnoreCase);

                    if (isRpcs3 || isScummVm || isXbla)
                    {
                        var logPath = PathHelper.ResolveLogFilePath(_configuration);
                        loadingStateProvider?.SetLoadingState(true,
                            _localization.GetString("Mountingarchive", "Mounting archive..."));

                        try
                        {
                            if (isRpcs3)
                            {
                                await _mountZipFiles.MountZipFileAndLoadEbootBinAsync(
                                    resolvedFilePath, selectedSystemManager.SystemName, emulatorName,
                                    selectedSystemManager, selectedEmulatorManager, rawEmulatorParameters,
                                    windowContext, logPath, this, _logger, _messageBox, cancellationToken);
                            }
                            else if (isScummVm)
                            {
                                await _mountZipFiles.MountZipFileAndLoadWithScummVmAsync(
                                    resolvedFilePath, selectedSystemManager.SystemName, emulatorName,
                                    selectedSystemManager, selectedEmulatorManager, rawEmulatorParameters,
                                    logPath, _logger, _messageBox, this, cancellationToken);
                            }
                            else
                            {
                                await _mountZipFiles.MountZipFileAndSearchForFileToLoadAsync(
                                    resolvedFilePath, selectedSystemManager.SystemName, emulatorName,
                                    selectedSystemManager, selectedEmulatorManager, rawEmulatorParameters,
                                    windowContext, logPath, this, _logger, _messageBox, cancellationToken);
                            }
                        }
                        finally
                        {
                            loadingStateProvider?.SetLoadingState(false);
                        }

                        return;
                    }

                    // Emulators that can read archives directly (RetroArch, etc.) receive the
                    // archive path unchanged. Emulators needing real files (or the system's
                    // ExtractFileBeforeLaunch flag) get the archive extracted first; DOSBox
                    // Pure is exempt because Easy Mode sets that flag for classic DOSBox.
                    var requiresRealFiles = RequiresRealArchiveFiles(
                        selectedSystemManager.ExtractFileBeforeLaunch, emulatorName, emulatorLocation,
                        rawEmulatorParameters);
                    if (requiresRealFiles)
                    {
                        loadingStateProvider?.SetLoadingState(true,
                            _localization.GetString("ExtractingEllipsis", "Extracting..."));
                        try
                        {
                            var (gameFilePath, tempDirectoryPath) =
                                await _extractionService.ExtractToTempAndGetLaunchFileAsync(
                                    resolvedFilePath, selectedSystemManager.FileFormatsToLaunch, cancellationToken);
                            // Always track the temp directory so the launch resource scope removes it
                            // even when extraction yields no launchable file (early return).
                            if (!string.IsNullOrEmpty(tempDirectoryPath))
                            {
                                launchSession.AddResource(
                                    $"temporary extraction directory '{tempDirectoryPath}'",
                                    () => Directory.Delete(tempDirectoryPath, true));
                            }
                            if (gameFilePath is not null)
                            {
                                actualFilePath = gameFilePath;
                            }
                            else
                            {
                                // No launchable file found inside the archive
                                await _messageBox.ShowAsync(UserDialogRequest.Compose(
                                    $"No launchable file was found inside the archive:\n{resolvedFilePath}\n\n" +
                                    "Expected formats: " + string.Join(", ", selectedSystemManager.FileFormatsToLaunch),
                                    "No Launchable File Found", MessageBoxButton.Ok, MessageBoxImage.Error));
                                return;
                            }
                        }
                        finally
                        {
                            loadingStateProvider?.SetLoadingState(false);
                        }
                    }
                    // else: pass the archive path to the emulator (RetroArch can read archives directly)

                    break;
                }

                case ".ISO":
                case ".XISO":
                    // Original Xbox images: Cxbx cannot read a raw ISO, so mount it as a
                    // virtual drive (drive stays mounted until the emulator exits, mirroring
                    // the WPF XisoMountStrategy). Emulators like Xemu read the ISO natively.
                    var isCxbx = emulatorName.Contains("Cxbx", StringComparison.OrdinalIgnoreCase) ||
                                 emulatorLocation.Contains("cxbx", StringComparison.OrdinalIgnoreCase);
                    if (isCxbx)
                    {
                        loadingStateProvider?.SetLoadingState(true,
                            _localization.GetString("MountingXISO", "Mounting XISO..."));
                        try
                        {
                            var mountedXiso = await _mountXisoFiles.MountAsync(
                                resolvedFilePath, _logger, _messageBox, cancellationToken);
                            launchSession.AddResource("XISO mount", mountedXiso);
                            if (mountedXiso.IsMounted)
                            {
                                actualFilePath = mountedXiso.MountedPath;
                            }
                            else
                            {
                                return;
                            }
                        }
                        finally
                        {
                            loadingStateProvider?.SetLoadingState(false);
                        }
                    }
                    // else: pass the ISO/XISO path to the emulator (may handle it directly)

                    break;

                case ".CHD":
                {
                    // Mirror of the WPF ChdMountStrategy: only emulators that cannot read
                    // .chd natively get the image mounted; RetroArch and the rest receive
                    // the raw .chd path. This inline fallback is Windows-only (Dokan/WinFsp):
                    // on Linux the ChdMountStrategy mounts through FUSE (or converts the CHD
                    // with the managed CHDSharp decoder) before this fallback can be reached,
                    // and the raw path is passed through for the emulators that read CHD natively.
                    var chdKind = GetChdGameFileKind(emulatorName, emulatorLocation);
                    if (chdKind != ChdGameFileKind.None && OperatingSystem.IsWindows())
                    {
                        loadingStateProvider?.SetLoadingState(true,
                            _localization.GetString("MountingCHD", "Mounting CHD..."));
                        try
                        {
                            var consoleAlias = _mountChdFiles.GetConsoleAliasFromSystemName(
                                selectedSystemManager.SystemName, emulatorName, emulatorLocation, _logger);
                            var mountedChd = await _mountChdFiles.MountAsync(
                                resolvedFilePath, consoleAlias, _logger, _messageBox, cancellationToken);
                            launchSession.AddResource("CHD mount", mountedChd);

                            if (!mountedChd.IsMounted)
                            {
                                // Error message already shown by MountChdFiles
                                return;
                            }

                            var gameFilePath = FindGameFileInMountedChd(mountedChd.MountedPath, chdKind);
                            if (string.IsNullOrEmpty(gameFilePath))
                            {
                                // Expected condition (unsupported input; user already gets UI feedback):
                                // not a bug, keep it out of the bug report service.
                                _logger.Information("No game file found in mounted CHD for emulator '{Emulator}'",
                                    emulatorName);
                                await _messageBox.ShowAsync(UserDialogRequest.Compose(
                                    "No suitable game file was found inside the mounted CHD image.",
                                    "No Game File Found", MessageBoxButton.Ok, MessageBoxImage.Error));
                                return;
                            }

                            actualFilePath = gameFilePath;
                        }
                        finally
                        {
                            loadingStateProvider?.SetLoadingState(false);
                        }
                    }
                    // else: the emulator reads .chd natively — pass the path directly

                    break;
                }
            }

            // ── Emulator input validation (ported from the WPF launcher) ──
            // Checked on the post-extraction/mount path (actualFilePath), mirroring the
            // WPF launcher which validates after archive extraction. The extension is
            // recomputed here (lower-case, so ".CHD"/".ZIP" match too) because the
            // pre-extraction one is stale once an archive was extracted to a real file.
            var actualExtension = Path.GetExtension(actualFilePath).ToLowerInvariant();
            var emulatorPath = selectedEmulatorManager.EmulatorLocation ?? "";
            var launchParameters = rawEmulatorParameters;
            var emulatorPreflight = await _preflightValidator.ValidateAsync(
                selectedSystemManager, selectedEmulatorManager,
                emulatorName, emulatorLocation, actualFilePath,
                launchParameters, loadingStateProvider);
            if (!emulatorPreflight.Allowed) return;

            // ── Launch ──
            // WPF parity: the reference-counted overlay shown at the start of this method stays
            // active for the whole launch, so no second show is taken here. Only the status bar
            // text is advanced (incrementing the counter again would leak an overlay).
            if (loadingStateProvider is ILaunchFeedback launchStageFeedback)
                launchStageFeedback.SetStatusText(_localization.GetString("Launching", "Launching..."));

            if (string.IsNullOrWhiteSpace(emulatorPath))
            {
                _logger.Debug("EmulatorLocation is null or empty for emulator '{Emulator}'.", emulatorName);
                _logger.Information("EmulatorLocation is null or empty for emulator '{Emulator}'.", emulatorName);
                await _messageBox.ShowAsync(UserDialogRequest.Compose(
                    _localization.GetString("Noemulatorpathconfigured", "No emulator path configured."),
                    _localization.GetString("LaunchErrorTitle", "Launch Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
                return;
            }

            // Resolve %BASEFOLDER% / relative emulator paths from system.xml to a real path,
            // tolerating long paths (>260 chars) and Unicode normalization differences (NFC vs NFD).
            var resolvedEmulatorPath = PathHelper.ResolveRelativeToAppDirectory(emulatorPath);
            if (string.IsNullOrEmpty(resolvedEmulatorPath) ||
                (!File.Exists(resolvedEmulatorPath) && !File.Exists(PathHelper.GetLongPath(resolvedEmulatorPath))))
            {
                var normalizedEmulatorPath = PathHelper.TryFindFileWithNormalizedPath(resolvedEmulatorPath);
                if (!string.IsNullOrEmpty(normalizedEmulatorPath))
                {
                    _logger.Debug("[LaunchRegularEmulatorAsync] Found emulator using Unicode normalization: {Path}",
                        normalizedEmulatorPath);
                    resolvedEmulatorPath = normalizedEmulatorPath;
                }
            }

            if (string.IsNullOrEmpty(resolvedEmulatorPath) || !File.Exists(resolvedEmulatorPath))
            {
                var msg =
                    $"Emulator executable not found after resolving: '{emulatorPath}' -> '{resolvedEmulatorPath}'";

                // OneDrive-specific guidance for the emulator executable
                if (!string.IsNullOrEmpty(resolvedEmulatorPath) &&
                    resolvedEmulatorPath.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
                {
                    var parentDir = Path.GetDirectoryName(resolvedEmulatorPath);
                    var oneDriveFolderExists = !string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir);
                    msg += oneDriveFolderExists
                        ? "\nThe emulator file is in a OneDrive folder but could not be found. " +
                          "Ensure the file is synced and downloaded to your device. " +
                          "Right-click the file in File Explorer and select 'Always keep on this device'."
                        : "\nThe parent OneDrive folder does not exist or is not accessible. " +
                          "Ensure OneDrive is signed in and synced, and that the folder is available on this device.";
                }

                // Expected user condition (emulator moved/deleted/unconfigured) — Information level.
                _logger.Debug("[LaunchRegularEmulatorAsync] Error: {Message}", msg);
                _logger.Information(msg);

                // Direct, actionable message with the configured path (WPF parity)
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("EmulatorExecutableNotFoundDetails1"), UserDialogText.Literal("\n" + emulatorPath + "\n\n"), UserDialogText.Localized("EmulatorExecutableNotFoundDetails2"), UserDialogText.Literal("\n"), UserDialogText.Localized("EmulatorExecutableNotFoundDetails3")), UserDialogText.Localized("EmulatorNotFound")));
                return;
            }

            // Resolve the emulator folder, placeholders and ROM fallback arguments.
            var resolvedEmulatorFolderPath = Path.GetDirectoryName(resolvedEmulatorPath) ?? "";
            if (string.IsNullOrEmpty(resolvedEmulatorFolderPath) ||
                !Directory.Exists(PathHelper.GetLongPath(resolvedEmulatorFolderPath)))
            {
                _logger.Information("Could not determine emulator folder path from executable path: '{EmulatorPath}'",
                    resolvedEmulatorPath);
                _logger.Debug("Could not determine emulator folder path from executable path: '{EmulatorPath}'",
                    resolvedEmulatorPath);
            }

            var arguments = EmulatorArgumentBuilder.BuildArguments(
                actualFilePath,
                launchParameters,
                selectedSystemManager,
                resolvedEmulatorFolderPath,
                emulatorPreflight.IsMame,
                emulatorPreflight.IsRaine,
                actualExtension,
                _logger);

            _logger.Debug("LaunchRegularEmulatorAsync:\n\n");
            _logger.Debug("Program Location: {ProgramLocation}", resolvedEmulatorPath);
            _logger.Debug("Arguments: {Arguments}", arguments);
            _logger.Debug("Working Directory: {WorkingDirectory}", resolvedEmulatorFolderPath);
            _logger.Debug("File to launch: {FileToLaunch}", actualFilePath);

            Exception? launchException = null;
            var stderrOutput = "";
            var stdoutOutput = "";
            var processExitCode = 0;
            var processStartTime = _timeProvider.GetUtcNow().UtcDateTime;

            // WPF parity: show "X launched with Y" feedback before starting the emulator.
            if (loadingStateProvider is ILaunchFeedback launchFeedback)
            {
                var launchedWith = _localization.GetString("launchedwith", "launched with");
                launchFeedback.ShowToast("Simple Launcher", $"{originalFileName} {launchedWith} {emulatorName}");
                launchFeedback.SetStatusText($"{originalFileName} {launchedWith} {emulatorName}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(async () =>
            {
                try
                {
                    var isBatchFile = Path.GetExtension(resolvedEmulatorPath)
                        .Equals(".bat", StringComparison.OrdinalIgnoreCase);
                    var stderrBuffer = new BoundedOutputBuffer();
                    var stdoutBuffer = new BoundedOutputBuffer();

                    using var process = new Process();
                    // .bat files require shell execution; .exe works without it. Inside a
                    // Flatpak sandbox the emulator is launched on the host (it is a host
                    // program, often an AppImage, and needs the host's libraries/devices).
                    process.StartInfo = HostProcess.Create(
                        resolvedEmulatorPath,
                        arguments,
                        resolvedEmulatorFolderPath,
                        useShellExecute: isBatchFile,
                        redirectOutput: !isBatchFile);

                    if (!isBatchFile)
                    {
                        // Drain BOTH streams asynchronously: a chatty emulator (MAME, RetroArch
                        // with log verbosity, CLI tools) would otherwise fill the pipe buffer
                        // and block forever, deadlocking WaitForExit (mirrors the WPF launcher).
                        process.OutputDataReceived += (_, e) =>
                        {
                            if (e.Data is not null) stdoutBuffer.AppendLine(e.Data);
                        };
                        process.ErrorDataReceived += (_, e) =>
                        {
                            if (e.Data is not null) stderrBuffer.AppendLine(e.Data);
                        };
                    }

                    process.Start();
                    MarkGameLaunchStarted();

                    if (!isBatchFile)
                    {
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();
                    }

                    // WaitForExitAsync also waits for the async output reads to complete.
                    await process.WaitForExitAsync();
                    stderrOutput = stderrBuffer.ToString();
                    stdoutOutput = stdoutBuffer.ToString();
                    processExitCode = process.ExitCode;
                }
                catch (Exception ex)
                {
                    // Defer logging until the exception is classified below: expected
                    // OS/user-environment conditions (elevation required, policy block,
                    // invalid executable) must not be logged as Error, which would send
                    // a false bug report (#68419).
                    launchException = ex;
                }
            });

            LastPlayTime = _timeProvider.GetUtcNow().UtcDateTime - processStartTime;

            if (launchException is not null)
            {
                // WPF parity: Win32Exception gets dedicated OS-level handling
                // (App-Control-Policy block, UAC elevation required, user-cancelled UAC)
                // instead of the generic error + AI parameter fix, which cannot help
                // with an OS-level block.
                if (launchException is Win32Exception win32Ex)
                {
                    if (CheckApplicationControlPolicyService.IsApplicationControlPolicyBlocked(win32Ex))
                    {
                        await _messageBox.ShowAsync(UserDialogRequest.Warning(UserDialogText.Concat(UserDialogText.Localized("ApplicationControlPolicyBlockedFile"), UserDialogText.Literal("\n\n"), UserDialogText.Localized("SimpleLaunchercannotperform")), UserDialogText.Localized("SecurityPolicyBlocked")));
                        // Expected user-environment condition (OS policy blocks the emulator): not a bug.
                        _logger.Information(win32Ex, "Application control policy blocked launching emulator");
                        return;
                    }
                    else if (CheckApplicationControlPolicyService.IsBlockedByAntivirus(win32Ex))
                    {
                        // Expected user-environment condition (antivirus/potentially unwanted
                        // software protection blocks the emulator, bug 71047): not a bug. The
                        // security dialog explains that the OS blocked the file, and the AI
                        // parameter fix cannot help with an OS-level block.
                        await _messageBox.ShowAsync(UserDialogRequest.Warning(UserDialogText.Concat(UserDialogText.Localized("ApplicationControlPolicyBlockedFile"), UserDialogText.Literal("\n\n"), UserDialogText.Localized("SimpleLaunchercannotperform")), UserDialogText.Localized("SecurityPolicyBlocked")));
                        _logger.Information(win32Ex, "Antivirus software blocked launching emulator");
                        return;
                    }
                    else if (CheckApplicationControlPolicyService.IsElevationRequired(win32Ex))
                    {
                        await _messageBox.ShowAsync(UserDialogRequest.Error("Therewasanerrorlaunchingthisgame", "Error", additionalMessageKeys: ["ElevationRequired", "CannotRunProgramsRequiringElevation"]));
                        // Expected user-environment condition (the emulator requires admin rights): not a bug.
                        _logger.Information(win32Ex, "Elevation required to launch emulator");
                        return;
                    }
                    else if (CheckApplicationControlPolicyService.IsOperationCanceledByUser(win32Ex))
                    {
                        // User cancelled the operation (e.g., clicked Cancel on the UAC
                        // prompt) — do nothing and don't offer the AI fix.
                        _logger.Information(win32Ex, "User cancelled the emulator launch (UAC prompt)");
                        return;
                    }
                    else if (CheckApplicationControlPolicyService.IsInvalidExecutableFormat(win32Ex))
                    {
                        // Expected user-error condition (the file is not a valid executable for
                        // this OS platform): not a bug, don't log as error or offer the AI fix.
                        _logger.Information(win32Ex, "Invalid executable format launching emulator");
                        await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("InvalidExecutableFileDetails1"), UserDialogText.Literal("\n\n"), UserDialogText.Localized("InvalidExecutableFileDetails2"), UserDialogText.Literal("\n"), UserDialogText.Localized("InvalidExecutableFileDetails3")), UserDialogText.Localized("InvalidExecutableFile")));
                        return;
                    }
                }

                // Genuinely unexpected launch failure: report it (and offer the AI fix).
                _logger.Error(launchException, "Failed to launch emulator process {EmulatorPath}",
                    resolvedEmulatorPath);
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);

                // Offer the AI parameter fix (ported from the original launcher)
                await _askAiToFixParameters.ExecuteAsync(
                    selectedSystemManager, selectedEmulatorManager, loadingStateProvider);

                return;
            }

            // ── Post-exit error analysis (ported from the WPF GameLauncherService) ──
            if (!string.IsNullOrWhiteSpace(stderrOutput))
            {
                _logger.Debug("Emulator stderr for {Emulator}: {Stderr}", emulatorName,
                    stderrOutput.Length > 2000 ? stderrOutput[..2000] : stderrOutput);
            }

            await _exitAnalyzer.AnalyzeProcessExitAsync(
                processExitCode, stdoutOutput, stderrOutput,
                resolvedEmulatorPath, arguments,
                emulatorName, emulatorLocation,
                selectedEmulatorManager, selectedSystemManager,
                loadingStateProvider);

            // ── Play history & stats are recorded by the launch pipeline
            // (HandleButtonClickAsync) for every path, using the original game path.
        }
        finally
        {
            // Closes the single reference-counted show taken at the start of this method:
            // every return/exception path above leaves the overlay hidden. The launch
            // session then unmounts drives and removes temporary directories.
            loadingStateProvider?.SetLoadingState(false);
            if (ownsLaunchSession) await launchSession.DisposeAsync();
        }
    }
}
