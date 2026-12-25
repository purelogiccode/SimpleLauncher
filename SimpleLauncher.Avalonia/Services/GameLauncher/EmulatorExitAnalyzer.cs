using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.InjectEmulatorConfig;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

/// <summary>
///     Post-exit emulator error analysis and dialog/AI-fix coordination, ported from the WPF
///     GameLauncherService pipeline. Kept separate from <see cref="LauncherService" /> so
///     process launch and exit diagnosis can evolve and be tested independently.
/// </summary>
internal sealed class EmulatorExitAnalyzer
{
    private readonly AskAiToFixParameters _askAiToFixParameters;
    private readonly IConfiguration _configuration;
    private readonly HashSet<string> _emulatorsToSkipErrorChecking;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly IExternalLinkService _externalLinks;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EmulatorExitAnalyzer" /> class.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logger">The logger used for outcome reporting.</param>
    /// <param name="messageBox">The message box service used for error dialogs.</param>
    /// <param name="askAiToFixParameters">The AI parameter-fix workflow.</param>
    /// <param name="externalLinks">The platform adapter used for help/download links.</param>
    public EmulatorExitAnalyzer(IConfiguration configuration, ILogger logger,
        IUserDialogService messageBox, AskAiToFixParameters askAiToFixParameters,
        IExternalLinkService externalLinks)
    {
        _configuration = configuration;
        _logger = logger;
        _messageBox = messageBox;
        _askAiToFixParameters = askAiToFixParameters;
        _externalLinks = externalLinks;

        // WPF parity: read EmulatorsToSkipErrorChecking from config with hardcoded fallback
        var configEmulatorsToSkip = configuration
            .GetSection("EmulatorsToSkipErrorChecking")
            .Get<string[]>();
        if (configEmulatorsToSkip is { Length: > 0 })
        {
            _emulatorsToSkipErrorChecking = configEmulatorsToSkip.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            // Hardcoded fallback matching WPF DoNotCheckErrorsOnSpecificEmulators
            _emulatorsToSkipErrorChecking = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Kega Fusion", "KegaFusion", "Kega", "Fusion", "Fusion.exe",
                "Project64", "Project 64", "Project64.exe",
                "Emulicious", "Emulicious.exe",
                "Speccy", "Speccy.exe",
                "ProSystem.exe", "ProSystem",
                "fMSX.exe", "fMSX"
            };
        }
    }

    /// <summary>
    ///     Whether the emulator is in the configured (or default) skip list for error-code analysis.
    /// </summary>
    /// <param name="emulatorName">The emulator display name or executable file name.</param>
    /// <returns>True when error-code diagnostics are skipped for this emulator.</returns>
    public bool IsInEmulatorsToSkipList(string? emulatorName)
    {
        if (string.IsNullOrWhiteSpace(emulatorName)) return false;

        // WPF parity: substring matching (any skip-list entry contained in the emulator name)
        return _emulatorsToSkipErrorChecking.Any(skip =>
            emulatorName.Contains(skip, StringComparison.OrdinalIgnoreCase));
    }

    private string LogFilePath()
    {
        return PathHelper.ResolveLogFilePath(_configuration);
    }
    // ── Post-exit error analysis constants ──
    private const int MemoryAccessViolation = -1073741819;
    private const int DepViolation = -1073740791;

    /// <summary>
    ///     Post-exit error analysis — port of the WPF GameLauncherService's
    ///     DoNotCheckErrorsOnSpecificEmulators + CheckForMemoryAccessViolationAsync +
    ///     CheckForDepViolationAsync + CheckForExitCodeWithErrorAnyAsync pipeline.
    /// </summary>
    internal async Task AnalyzeProcessExitAsync(
        int exitCode,
        string stdout,
        string stderr,
        string emulatorPath,
        string arguments,
        string emulatorName,
        string? emulatorLocation,
        Emulator selectedEmulatorManager,
        ISystemManager selectedSystemManager,
        ILoadingState? loadingStateProvider)
    {
        // Skip error checking for known problematic emulators
        if (IsInEmulatorsToSkipList(emulatorName) || IsInEmulatorsToSkipList(Path.GetFileName(emulatorPath)))
        {
            _logger.Information(
                "User just ran {Emulator}. Simple Launcher does not track error codes for this emulator.\n" +
                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}",
                emulatorName, exitCode, emulatorPath, arguments);
            return;
        }

        switch (exitCode)
        {
            // Success — nothing to analyze
            case 0:
                return;
            // Memory access violation — log only, no user notification.
            // Information (not Warning): an emulator-side crash is an expected
            // condition, never a bug — keeps it out of the bug report service.
            case MemoryAccessViolation:
                _logger.Information(
                    "Memory access violation error running the emulator.\n" +
                    "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                    "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);
                return;
            // DEP violation — log only, no user notification
            case DepViolation:
                _logger.Information("Data Execution Prevention (DEP) violation error running the emulator.\n" +
                                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                                "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);
                return;
        }

        var combinedOutput = stdout + "\n" + stderr;

        // Emulator-reported access violation (e.g. RPCS3 "VM: Access violation ...",
        // which aborts with a non-classic exit code such as 0xC0000425, bugs #68224/#68223):
        // same handling as a native access violation — Information only, never a bug report.
        if (combinedOutput.Contains("Access violation", StringComparison.OrdinalIgnoreCase))
        {
            _logger.Information("Memory access violation error running the emulator.\n" +
                            "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                            "Stdout: {Stdout}\nStderr: {Stderr}",
                exitCode, emulatorPath, arguments, stdout, stderr);
            return;
        }

        // Ignore RetroArch "File open/read error" — not actionable
        if (combinedOutput.Contains("File open/read error", StringComparison.OrdinalIgnoreCase))
        {
            _logger.Debug("Ignored exit code {ExitCode} due to 'File open/read error' in output", exitCode);
            return;
        }

        var isRetroArch = emulatorName.Contains("retroarch", StringComparison.OrdinalIgnoreCase) ||
                          (emulatorLocation ?? "").Contains("retroarch", StringComparison.OrdinalIgnoreCase);
        var isMame = emulatorName.Contains("MAME", StringComparison.OrdinalIgnoreCase) ||
                     (emulatorLocation ?? "").Contains("mame", StringComparison.OrdinalIgnoreCase) ||
                     (emulatorLocation ?? "").Contains("mame64", StringComparison.OrdinalIgnoreCase) ||
                     (emulatorLocation ?? "").Contains("arcade", StringComparison.OrdinalIgnoreCase);

        switch (isRetroArch)
        {
            // RetroArch mkdir permission denied (special characters in path)
            case true when
                combinedOutput.Contains("mkdir(", StringComparison.OrdinalIgnoreCase) &&
                combinedOutput.Contains("Permission denied", StringComparison.OrdinalIgnoreCase):
            {
                _logger.Debug("RetroArch mkdir permission denied due to special characters in path");
                // Expected user-environment condition (path characters / permissions): keep
                // it at Information so it never reaches the bug-report API.
                _logger.Information(
                    "RetroArch special characters error.\n" +
                    "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                    "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);

                if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
                {
                    await _messageBox.ShowAsync(UserDialogRequest.Error("RetroArchSpecialCharactersInPath1", "Error", additionalMessageKeys: ["RetroArchSpecialCharactersInPath2", "RetroArchSpecialCharactersInPath3"]));
                    await _messageBox.WouldYouLikeToOpenTheLogAsync(LogFilePath(), _logger);
                    await _askAiToFixParameters.ExecuteAsync(
                        selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
                }

                return;
            }
            // RetroArch generic parameter issues
            case true:
            {
                _logger.Debug("RetroArch parameter issues detected");
                // An emulator the app launched successfully but which then died is an
                // emulator-side/environment outcome, not an app bug (bugs 67748/67749:
                // the RetroArch AppImage died with exit code 135 before producing output) —
                // Information only, so it never files a bug report. The user-facing
                // parameter-issue dialog and AI fix flow below are unchanged.
                _logger.Information(
                    "RetroArch parameter issue.\n" +
                    "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                    "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);

                if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
                {
                    await _messageBox.RetroArchParameterIssueAsync(LogFilePath(), _logger);
                    await _askAiToFixParameters.ExecuteAsync(
                        selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
                }

                return;
            }
        }

        switch (isMame)
        {
            // MAME ROM set error
            case true when
                combinedOutput.Contains("Not Found", StringComparison.OrdinalIgnoreCase) ||
                combinedOutput.Contains("WRONG LENGTH", StringComparison.OrdinalIgnoreCase) ||
                combinedOutput.Contains("Required files are missing", StringComparison.OrdinalIgnoreCase):
            {
                _logger.Debug("MAME ROM set error detected");
                _logger.Information("MAME ROM set error.\n" +
                                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                                "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);

                if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
                {
                    await _messageBox.MameRomSetErrorAsync(_externalLinks, _configuration, _logger);
                    await _messageBox.WouldYouLikeToOpenTheLogAsync(LogFilePath(), _logger);
                    await _askAiToFixParameters.ExecuteAsync(selectedSystemManager, selectedEmulatorManager,
                        loadingStateProvider);
                }

                return;
            }
            // MAME Unknown system
            case true when
                combinedOutput.Contains("Unknown system", StringComparison.OrdinalIgnoreCase) ||
                combinedOutput.Contains("approximately matches the following", StringComparison.OrdinalIgnoreCase):
            {
                _logger.Debug("MAME Unknown system error detected");

                // MAME echoes the unresolved argument (bugs 67522/67529): when it contains a
                // directory separator the user passed a full ROM path instead of the bare
                // machine name. Surface the diagnosis in the log and hand it — together with
                // MAME's own output — to the AI parameter resolver so its suggestion is
                // grounded in the actual failure instead of the config alone.
                var mameDiagnosis = DiagnoseMameFullPathArgument(combinedOutput);
                if (mameDiagnosis != null)
                    _logger.Information("[MAME Parameter Hint] {Hint}", mameDiagnosis);

                _logger.Information("MAME Unknown system error.\n" +
                                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                                "Stdout: {Stdout}\nStderr: {Stderr}", exitCode, emulatorPath, arguments, stdout,
                    stderr);

                if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
                {
                    await _messageBox.MameUnknownSystemErrorAsync(_externalLinks, _configuration, _logger);
                    await _messageBox.WouldYouLikeToOpenTheLogAsync(LogFilePath(), _logger);

                    var launchFailureContext = BuildMameLaunchFailureContext(exitCode, stdout, stderr, mameDiagnosis);
                    await _askAiToFixParameters.ExecuteAsync(selectedSystemManager, selectedEmulatorManager,
                        loadingStateProvider, launchFailureContext);
                }

                return;
            }
            // MAME Unable to load image
            case true when
                combinedOutput.Contains("Unable to load image", StringComparison.OrdinalIgnoreCase) ||
                combinedOutput.Contains("No such file or directory", StringComparison.OrdinalIgnoreCase):
            {
                _logger.Debug("MAME Unable to load image error detected");
                _logger.Information("MAME Unable to load image error.\n" +
                                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                                "Stdout: {Stdout}\nStderr: {Stderr}",
                    exitCode, emulatorPath, arguments, stdout, stderr);

                if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
                {
                    await _messageBox.MameUnableToLoadImageAsync(_externalLinks, _configuration, _logger);
                    await _messageBox.WouldYouLikeToOpenTheLogAsync(LogFilePath(), _logger);
                    await _askAiToFixParameters.ExecuteAsync(selectedSystemManager, selectedEmulatorManager,
                        loadingStateProvider);
                }

                return;
            }
            // MAME corrupted INI (auto-restore from sample)
            case true when
                stderr.Contains("Warning: unknown option in INI", StringComparison.OrdinalIgnoreCase):
            {
                _logger.Debug("MAME unknown option in INI detected. Attempting to restore mame.ini from sample");
                var restored = MameConfigurationService.RestoreMameIniFromSample(emulatorPath, _logger);
                _logger.Debug(restored
                    ? "mame.ini restored successfully. User should retry"
                    : "Failed to restore mame.ini from sample");

                return;
            }
        }

        var isRpcs3 = emulatorName.Contains("rpcs3", StringComparison.OrdinalIgnoreCase) ||
                      (emulatorLocation ?? "").Contains("rpcs3", StringComparison.OrdinalIgnoreCase);

        // RPCS3 failing to decrypt the game (truncated/corrupt PS3 dump, bug #68231:
        // "SELFDecrypter ... Reached the end of the file"): user-side content issue, not an
        // app bug — Information only, so it never files a bug report.
        if (isRpcs3 &&
            (combinedOutput.Contains("SELFDecrypter", StringComparison.OrdinalIgnoreCase) ||
             combinedOutput.Contains("Reached the end of the file", StringComparison.OrdinalIgnoreCase)))
        {
            _logger.Debug("RPCS3 corrupt game dump error detected");
            _logger.Information("RPCS3 corrupt game dump error.\n" +
                            "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                            "Stdout: {Stdout}\nStderr: {Stderr}",
                exitCode, emulatorPath, arguments, stdout, stderr);

            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
                await _askAiToFixParameters.ExecuteAsync(
                    selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
            }

            return;
        }

        // RPCS3 being unable to write its own log file (bug #68096: "Log file open failed"):
        // read-only/protected emulator folder — user environment, not an app bug —
        // Information only, so it never files a bug report.
        if (isRpcs3 &&
            combinedOutput.Contains("Log file open failed", StringComparison.OrdinalIgnoreCase))
        {
            _logger.Debug("RPCS3 log file open error detected");
            _logger.Information("RPCS3 log file open error.\n" +
                            "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                            "Stdout: {Stdout}\nStderr: {Stderr}",
                exitCode, emulatorPath, arguments, stdout, stderr);

            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
                await _askAiToFixParameters.ExecuteAsync(
                    selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
            }

            return;
        }

        // The emulator died on startup with STATUS_DLL_NOT_FOUND (0xC0000135, bugs
        // 67810-67812: RetroArch with a missing system DLL): user environment, not an
        // app bug — Information only, so it never files a bug report.
        const int statusDllNotFound = -1073741515;
        if (exitCode == statusDllNotFound)
        {
            _logger.Debug("Emulator missing system DLL error detected for {Emulator}", emulatorName);
            _logger.Information(
                "Emulator missing system DLL error.\n" +
                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                "Stdout: {Stdout}\nStderr: {Stderr}",
                exitCode, emulatorPath, arguments, stdout, stderr);

            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
            }

            return;
        }

        // The emulator failed to convert the (Unicode) ROM path to its ANSI code page —
        // Windows error 1113 ERROR_NO_UNICODE_TRANSLATION (bug 67583: Ymir on a Japanese
        // path, "No mapping for the Unicode character exists in the target multi-byte code
        // page"). The launcher passes a correct Unicode command line; the emulator's own
        // narrow-char conversion failed — user path/environment, not an app bug —
        // Information only, so it never files a bug report.
        const int errorNoUnicodeTranslation = 1113;
        if (exitCode == errorNoUnicodeTranslation ||
            (stdout + "\n" + stderr).Contains("No mapping for the Unicode character",
                StringComparison.OrdinalIgnoreCase))
        {
            _logger.Debug("Emulator Unicode/ANSI path conversion error detected for {Emulator}", emulatorName);
            _logger.Information(
                "Emulator Unicode/ANSI path conversion error.\n" +
                "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
                "Stdout: {Stdout}\nStderr: {Stderr}",
                exitCode, emulatorPath, arguments, stdout, stderr);

            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
            }

            return;
        }

        // Generic fallback — any other non-zero exit code: the emulator was launched
        // successfully but died on its own (environment, signal, bad content — not an
        // app bug), so Information only, never a bug report. The user-facing
        // could-not-launch dialog and AI fix flow below are unchanged.
        _logger.Debug("Exit code {ExitCode} detected for {Emulator}", exitCode, emulatorName);
        _logger.Information(
            "Emulator exited with error.\n" +
            "Exit code: {ExitCode}, Emulator: {EmulatorPath}, Parameters: {Arguments}\n" +
            "Stdout: {Stdout}\nStderr: {Stderr}",
            exitCode, emulatorPath, arguments, stdout, stderr);

        if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
        {
            await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
            await _askAiToFixParameters.ExecuteAsync(
                selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
        }
    }

    /// <summary>
    ///     Diagnoses the MAME "Unknown system" failure when a full ROM path was passed as
    ///     the system name (bugs 67522/67529): MAME echoes the unresolved argument, so a
    ///     directory separator in it proves a path was used instead of the bare machine
    ///     name. Returns the user-facing diagnosis, or null for any other unknown-system
    ///     cause (e.g. a wrong ROM-set name), where no path hint applies.
    /// </summary>
    internal static string? DiagnoseMameFullPathArgument(string combinedOutput)
    {
        const string marker = "Unknown system '";
        var markerIndex = combinedOutput.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0) return null;

        var start = markerIndex + marker.Length;
        var end = combinedOutput.IndexOf('\'', start);
        if (end <= start) return null;

        var argument = combinedOutput[start..end];
        if (!argument.Contains('\\') && !argument.Contains('/')) return null;

        return "MAME was passed a full ROM path as the system name (" + argument +
               "). MAME expects the bare machine name without path or extension — remove the ROM placeholder " +
               "from Emulator Parameters (Simple Launcher appends the machine name automatically).";
    }

    /// <summary>
    ///     Builds the launch-failure context handed to the AI parameter resolver for the
    ///     MAME Unknown-system branch: exit code, MAME's own output (capped) and the
    ///     optional full-path diagnosis.
    /// </summary>
    internal static string BuildMameLaunchFailureContext(int exitCode, string stdout, string stderr, string? diagnosis)
    {
        var diagnostics = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();

        const int maxDiagnosticsLength = 1500;
        if (diagnostics.Length > maxDiagnosticsLength)
            diagnostics = diagnostics[..maxDiagnosticsLength] + "…";

        var context = $"MAME exited with code {exitCode}. MAME output: {diagnostics}";
        if (diagnosis != null) context += $" Diagnosis: {diagnosis}";
        return context;
    }

}
