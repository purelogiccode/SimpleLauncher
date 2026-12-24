using System.ComponentModel;
using System.Diagnostics;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher;
using CheckApplicationControlPolicyService = SimpleLauncher.Core.Services.CheckApplicationControlPolicyService;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

internal partial class LauncherService
{
    #region Standard launches

    /// <summary>
    ///     Runs a generated Linux/macOS shell shortcut through <c>/bin/sh</c>. Store scanners use
    ///     these for native desktop entries and CrossOver bottles; inside a Flatpak the launch
    ///     goes through <c>flatpak-spawn --host</c> via <see cref="HostProcess" />.
    /// </summary>
    private async Task RunShellScriptAsync(string scriptPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug("RunShellScriptAsync: {ScriptPath}", scriptPath);
        try
        {
            await Task.Run(() =>
            {
                using var process = new Process();
                process.StartInfo = HostProcess.Create("/bin/sh", "",
                    Path.GetDirectoryName(scriptPath) ?? AppDomain.CurrentDomain.BaseDirectory,
                    useShellExecute: false);
                process.StartInfo.ArgumentList.Add(scriptPath);
                process.Start();
                MarkGameLaunchStarted();
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.Information(ex, "Unable to launch shell shortcut: {ScriptPath}", scriptPath);
            await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
        }
    }

    /// <inheritdoc />
    public Task RunBatchFileAsync(
        string resolvedFilePath,
        Emulator selectedEmulatorManager,
        IWindowContext windowContext,
        CancellationToken cancellationToken = default)
    {
        return RunBatchFileAsync(resolvedFilePath, selectedEmulatorManager, windowContext, null, cancellationToken);
    }

    /// <summary>
    ///     Runs a batch file with launch feedback (toast + status text) when the caller
    ///     provides an <see cref="ILoadingState" /> that also implements
    ///     <see cref="SimpleLauncher.Avalonia.Interfaces.ILaunchFeedback" />.
    /// </summary>
    public async Task RunBatchFileAsync(
        string resolvedFilePath,
        Emulator selectedEmulatorManager,
        IWindowContext windowContext,
        ILoadingState? loadingStateProvider,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // WPF parity (GameLauncherService.LaunchBatchFileAsync): batch launches emit a
        // success/failure toast + status-bar text when the caller provides an
        // ILaunchFeedback surface.
        var launchFeedback = loadingStateProvider as ILaunchFeedback;
        var batchShortName = Path.GetFileName(resolvedFilePath);
        var launchedText = _localization.GetString("Launched", "launched");

        // Detect broken quoted paths inside the .bat file before running it
        // (port of the WPF launcher pre-flight check).
        IList<string> invalidPaths;
        try
        {
            invalidPaths = ValidateBatchFile.FindInvalidQuotedPathsSimple(resolvedFilePath);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Batch file validation could not complete for {Path}", resolvedFilePath);
            invalidPaths = [];
        }

        if (invalidPaths.Count > 0)
        {
            // Expected user condition (broken/moved paths referenced by the .bat) — Information level.
            _logger.Information("Batch file references {Count} missing path(s): {Paths}",
                invalidPaths.Count, string.Join("; ", invalidPaths));
            var missingPathsText = string.Join("\n", invalidPaths.Select(static p => $"  - {p}"));
            var shouldContinue = await _messageBox.ShowDialogAsync(UserDialogRequest.Compose(
                [
                    UserDialogText.Localized("Batchfilepathsmissing"),
                    UserDialogText.Literal(missingPathsText),
                    UserDialogText.Localized("ThismaycausethebatchfiletofailNotallpathsmaybedetectedthisisabesteffortcheck"),
                    UserDialogText.Localized("Doyouwanttocontinueanyway")
                ],
                UserDialogText.Localized("Warning"), MessageBoxButton.YesNo, MessageBoxImage.Question)) == MessageBoxResult.Yes;
            if (!shouldContinue) return;
        }

        var batchWorkingDirectory = Path.GetDirectoryName(resolvedFilePath) ?? "";
        if (!string.IsNullOrEmpty(batchWorkingDirectory) && !Directory.Exists(batchWorkingDirectory))
        {
            // Expected user condition (batch file folder moved/deleted) — Information level (WPF parity).
            _logger.Information("The working directory for the batch file does not exist: {WorkingDirectory}",
                batchWorkingDirectory);
            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.BatchFileFailedAsync(resolvedFilePath,
                    $"Working directory not found: {batchWorkingDirectory}", LogFilePath(), logger: _logger);
            }

            return;
        }

        _logger.Debug("RunBatchFileAsync:\n\n");
        _logger.Debug("Command: {Command}", resolvedFilePath);
        _logger.Debug("Working Directory: {WorkingDirectory}\n", batchWorkingDirectory);

        Exception? error = null;
        var timedOut = false;
        string? failureReason = null;
        int? failureExitCode = null;
        await Task.Run(async () =>
        {
            try
            {
                using var process = new Process();
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = resolvedFilePath,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(resolvedFilePath) ?? ""
                };
                cancellationToken.ThrowIfCancellationRequested();
                process.Start();
                MarkGameLaunchStarted();

                // 5-minute timeout (matches the original launcher), then kill
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300_000));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
                try
                {
                    await process.WaitForExitAsync(linkedCts.Token);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    TryKillProcessQuietly(process);
                    throw;
                }
                catch (OperationCanceledException)
                {
                    // WPF parity: the timeout path returns without a success toast.
                    try
                    {
                        // Expected user condition (a hung or long-running batch file) -
                        // Information level so it is never reported as a bug (WPF parity).
                        // Kill the whole tree (WPF parity): children would otherwise keep
                        // running and lock the files the batch file started.
                        process.Kill(true);
                        _logger.Information("Batch file timed out after 5 minutes and was killed: {Path}",
                            resolvedFilePath);
                    }
                    catch (Exception killEx)
                    {
                        _logger.Debug(killEx, "Failed to kill timed-out batch file {Path}", resolvedFilePath);
                    }

                    timedOut = true;
                    return;
                }

                if (process.ExitCode != 0 && !_exitAnalyzer.IsInEmulatorsToSkipList(selectedEmulatorManager.EmulatorName))
                {
                    // Expected user condition (the batch file's emulator/tool failed, e.g. an
                    // incomplete ROM set) — Information level so it is never reported as a bug.
                    // The user still gets the error toast/status below.
                    _logger.Information("Batch file exited with code {ExitCode}: {Path}", process.ExitCode,
                        resolvedFilePath);
                    LogBatchFileContentsOnError(resolvedFilePath);
                    failureReason = $"Exit code: {process.ExitCode}";
                    failureExitCode = process.ExitCode;
                    launchFeedback?.ShowToast("Simple Launcher", $"Error: {batchShortName} failed");
                    launchFeedback?.SetStatusText($"Error: {batchShortName} failed");
                    return;
                }

                launchFeedback?.ShowToast("Simple Launcher", $"{batchShortName} {launchedText}");
                launchFeedback?.SetStatusText($"{batchShortName} {launchedText}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (ex is Win32Exception win32Ex)
                {
                    // Expected user-environment/user-error Win32 conditions must not fall
                    // through to the generic Error log below — that reported them as bugs.
                    if (CheckApplicationControlPolicyService.IsApplicationControlPolicyBlocked(win32Ex))
                    {
                        _logger.Information(win32Ex, "Application control policy blocked launching batch file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsBlockedByAntivirus(win32Ex))
                    {
                        _logger.Information(win32Ex, "Antivirus software blocked launching batch file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsElevationRequired(win32Ex))
                    {
                        _logger.Information(win32Ex, "Elevation required to launch batch file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsOperationCanceledByUser(win32Ex))
                    {
                        _logger.Information(win32Ex, "User cancelled launching batch file (UAC prompt)");
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsInvalidExecutableFormat(win32Ex))
                    {
                        _logger.Information(win32Ex, "Invalid executable format: {Path}", resolvedFilePath);
                        error = ex;
                        return;
                    }
                }

                _logger.Error(ex, "Failed to launch {Path}", resolvedFilePath);
                LogBatchFileContentsOnError(resolvedFilePath);
                error = ex;
            }
        });

        // Show the error on the UI thread (continuation of the awaited Task.Run)
        if (error is not null)
        {
            launchFeedback?.SetStatusText($"Error: {batchShortName} failed");
            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.BatchFileFailedAsync(resolvedFilePath, error.Message, LogFilePath(), logger: _logger);
            }
            else
            {
                await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
            }

            return;
        }

        if (timedOut)
        {
            if (selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
            {
                await _messageBox.BatchFileFailedAsync(resolvedFilePath,
                    "Process timed out after 5 minutes", LogFilePath(), logger: _logger);
            }

            return;
        }

        if (failureReason is not null && selectedEmulatorManager.ReceiveANotificationOnEmulatorError)
        {
            await _messageBox.BatchFileFailedAsync(resolvedFilePath, failureReason, LogFilePath(),
                failureExitCode, _logger);
        }
    }

    /// <inheritdoc />
    public Task LaunchShortcutFileAsync(
        string resolvedFilePath,
        Emulator selectedEmulatorManager,
        IWindowContext windowContext,
        CancellationToken cancellationToken = default)
    {
        return LaunchShortcutFileAsync(resolvedFilePath, selectedEmulatorManager, windowContext, null, cancellationToken);
    }

    /// <summary>
    ///     Launches a shortcut file (.LNK or .URL) with launch feedback (toast + status
    ///     text) when the caller provides an <see cref="ILoadingState" /> that also
    ///     implements <see cref="SimpleLauncher.Avalonia.Interfaces.ILaunchFeedback" />.
    /// </summary>
    public async Task LaunchShortcutFileAsync(
        string resolvedFilePath,
        Emulator selectedEmulatorManager,
        IWindowContext windowContext,
        ILoadingState? loadingStateProvider,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // WPF parity (GameLauncherService.LaunchShortcutFileAsync): optimistic
        // "{fileName} launched" toast + status text before the launch attempt.
        if (loadingStateProvider is ILaunchFeedback launchFeedback)
        {
            var launchedText = _localization.GetString("Launched", "launched");
            var fileName = Path.GetFileName(resolvedFilePath);
            launchFeedback.ShowToast("Simple Launcher", $"{fileName} {launchedText}");
            launchFeedback.SetStatusText($"{fileName} {launchedText}");
        }

        // Validate the shortcut itself exists (long-path safe on Windows)
        var shortcutExists = File.Exists(resolvedFilePath) ||
                             (OperatingSystem.IsWindows() && File.Exists(PathHelper.GetLongPath(resolvedFilePath)));
        if (!shortcutExists)
        {
            _logger.Information("Shortcut file not found: {Path}", resolvedFilePath);
            await _messageBox.ShowAsync(UserDialogRequest.Compose($"Shortcut file not found: {resolvedFilePath}",
                _localization.GetString("LaunchErrorTitle", "Launch Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
            return;
        }

        string? targetUrl = null;
        if (Path.GetExtension(resolvedFilePath).Equals(".url", StringComparison.OrdinalIgnoreCase))
        {
            targetUrl = ExtractUrlFromShortcutFile(resolvedFilePath);
            if (string.IsNullOrWhiteSpace(targetUrl))
            {
                _logger.Information("Invalid .url file format or missing URL in: {Path}", resolvedFilePath);
                await _messageBox.ShowAsync(UserDialogRequest.Compose($"Invalid .url file: {resolvedFilePath}",
                    _localization.GetString("LaunchErrorTitle", "Launch Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
                return;
            }

            // Verify the protocol handler is registered ONLY for real URIs (contains "://")
            // so drive letters (C:\) are not treated as protocols. Windows-only: the
            // HKEY_CLASSES_ROOT shell-registration concept does not exist on Linux.
            var protocolIndex = targetUrl.IndexOf("://", StringComparison.Ordinal);
            if (protocolIndex > 0 && OperatingSystem.IsWindows())
            {
                var protocol = targetUrl[..protocolIndex];
                if (!IsProtocolRegistered(protocol))
                {
                    _logger.Information(
                        "Protocol handler '{Protocol}' is not registered. Cannot launch: {Url}",
                        protocol, targetUrl);
                    await _messageBox.ShowAsync(UserDialogRequest.Warning("ProtocolHandlerNotRegistered", "LaunchErrorTitle", arguments: [protocol]));
                    return;
                }
            }
        }

        if (targetUrl is not null)
        {
            _logger.Debug("LaunchShortcutFileAsync (.URL): Shortcut File: {ShortcutFile}, Target URL: {TargetUrl}",
                resolvedFilePath, targetUrl);
        }
        else
        {
            _logger.Debug(
                "LaunchShortcutFileAsync (.LNK): Shortcut File: {ShortcutFile}, Working Directory: {WorkingDirectory}",
                resolvedFilePath, Path.GetDirectoryName(resolvedFilePath) ?? AppDomain.CurrentDomain.BaseDirectory);
        }

        Exception? error = null;
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var process = new Process();
                if (!OperatingSystem.IsWindows())
                {
                    // Unix has no shell-execute equivalent for a URI. The platform opener
                    // handles steam://, heroic://, lutris:, file:// and .app bundles.
                    // Inside a Flatpak the opener must run on the host, otherwise the
                    // sandbox's xdg-open cannot see the host's protocol handlers (Steam,
                    // Heroic, Lutris) and store shortcuts silently do nothing.
                    process.StartInfo = HostProcess.Create(
                        OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open", "", "");
                    process.StartInfo.ArgumentList.Add(targetUrl ?? resolvedFilePath);
                }
                else
                {
                    process.StartInfo = new ProcessStartInfo
                    {
                        // Launch the extracted URL directly for .url files, not the shortcut itself
                        FileName = targetUrl ?? resolvedFilePath,
                        UseShellExecute = true,
                        // WPF parity: shortcuts may resolve relative targets from their own folder.
                        WorkingDirectory = targetUrl is null
                            ? Path.GetDirectoryName(resolvedFilePath) ?? AppDomain.CurrentDomain.BaseDirectory
                            : ""
                    };
                }

                process.Start();
                MarkGameLaunchStarted();
            }
            catch (Exception ex)
            {
                // Expected user-environment/user-error Win32 conditions must not fall
                // through to the generic Error log below — that reported them as bugs.
                if (ex is Win32Exception win32Ex)
                {
                    if (CheckApplicationControlPolicyService.IsApplicationControlPolicyBlocked(win32Ex))
                    {
                        _logger.Information(win32Ex, "Application control policy blocked launching shortcut file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsBlockedByAntivirus(win32Ex))
                    {
                        _logger.Information(win32Ex, "Antivirus software blocked launching shortcut file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsElevationRequired(win32Ex))
                    {
                        _logger.Information(win32Ex, "Elevation required to launch shortcut file");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsOperationCanceledByUser(win32Ex))
                    {
                        _logger.Information(win32Ex, "User cancelled launching shortcut file (UAC prompt)");
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsInvalidExecutableFormat(win32Ex))
                    {
                        _logger.Information(win32Ex, "Invalid executable format: {Path}", resolvedFilePath);
                        error = ex;
                        return;
                    }
                }

                _logger.Error(ex, "Failed to launch {Path}", resolvedFilePath);
                error = ex;
            }
        });

        // Show the error on the UI thread (continuation of the awaited Task.Run)
        if (error is not null) await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
    }

    public async Task LaunchExecutableAsync(
        string resolvedFilePath,
        Emulator selectedEmulatorManager,
        IWindowContext windowContext,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startTime = _timeProvider.GetUtcNow().UtcDateTime;
        _logger.Debug("LaunchExecutableAsync:\n\n");
        _logger.Debug("Executable File: {ExecutableFile}", resolvedFilePath);
        _logger.Debug("Working Directory: {WorkingDirectory}\n", Path.GetDirectoryName(resolvedFilePath) ?? "");
        Exception? error = null;
        await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var process = new Process();
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = resolvedFilePath,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(resolvedFilePath) ?? ""
                };
                process.Start();
                MarkGameLaunchStarted();
                await process.WaitForExitAsync();

                if (process.ExitCode != 0 && !_exitAnalyzer.IsInEmulatorsToSkipList(selectedEmulatorManager.EmulatorName))
                    // Expected user condition (the launched executable failed) — Information level
                    // so it is never reported as a bug.
                    _logger.Information("Executable exited with code {ExitCode}: {Path}", process.ExitCode,
                        resolvedFilePath);
            }
            catch (Exception ex)
            {
                // Expected user-environment/user-error Win32 conditions must not fall
                // through to the generic Error log below — that reported them as bugs.
                if (ex is Win32Exception win32Ex)
                {
                    if (CheckApplicationControlPolicyService.IsApplicationControlPolicyBlocked(win32Ex))
                    {
                        _logger.Information(win32Ex, "Application control policy blocked launching executable");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsBlockedByAntivirus(win32Ex))
                    {
                        _logger.Information(win32Ex, "Antivirus software blocked launching executable");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsElevationRequired(win32Ex))
                    {
                        _logger.Information(win32Ex, "Elevation required to launch executable");
                        error = ex;
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsOperationCanceledByUser(win32Ex))
                    {
                        _logger.Information(win32Ex, "User cancelled launching executable (UAC prompt)");
                        return;
                    }

                    if (CheckApplicationControlPolicyService.IsInvalidExecutableFormat(win32Ex))
                    {
                        _logger.Information(win32Ex, "Invalid executable format: {Path}", resolvedFilePath);
                        error = ex;
                        return;
                    }
                }

                _logger.Error(ex, "Failed to launch {Path}", resolvedFilePath);
                error = ex;
            }
        });
        LastPlayTime = _timeProvider.GetUtcNow().UtcDateTime - startTime;

        // Show the error on the UI thread (continuation of the awaited Task.Run)
        if (error is not null) await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
    }

    private static void TryKillProcessQuietly(Process process)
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

    #endregion
}
