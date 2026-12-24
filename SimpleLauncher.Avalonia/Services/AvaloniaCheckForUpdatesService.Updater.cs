using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services;

internal partial class AvaloniaCheckForUpdatesService
{
    /// <summary>
    ///     Downloads/launches the updater and shuts the application down on success.
    /// </summary>
    /// <returns>
    ///     <c>true</c> when the updater started and application shutdown was initiated;
    ///     <c>false</c> when the update failed and the caller should keep running.
    /// </returns>
    private async Task<bool> LaunchUpdaterAndShutdownAsync(string? updaterZipAssetUrl, Window? ownerToHide = null)
    {
        var updaterPath = Path.Combine(_updaterDirectory, UpdaterExecutableName);

        try
        {
            // WPF parity (QuitSimpleLauncher.ShutdownForUpdateAsync): always download a
            // fresh updater when a URL is known — overwriting any existing copy — and fall
            // back to the local copy only when the download fails or no URL is available.
            if (!string.IsNullOrWhiteSpace(updaterZipAssetUrl))
            {
                _logger.Information("Downloading a fresh updater package from the release assets");
                if (!await DownloadAndExtractUpdaterAsync(updaterZipAssetUrl, _updaterDirectory))
                    _logger.Information("Updater download failed; falling back to the local copy");
            }

            if (!File.Exists(updaterPath))
            {
                // Expected condition (offline / missing asset); the user is already
                // notified via the message box below — not a bug report.
                _logger.Information("Could not obtain the updater package; guiding the user to a manual update");
                await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
                return false;
            }

            try
            {
                var startInfo = new ProcessStartInfo(updaterPath)
                {
                    Arguments =
                        $"{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)} {AppExecutableName}",
                    // Shell-execute is only needed on Windows (UAC elevation for the updater);
                    // on Unix the updater is executed directly.
                    UseShellExecute = OperatingSystem.IsWindows(),
                    WorkingDirectory = _updaterDirectory
                };
                using var startedProcess = Process.Start(startInfo);
                if (startedProcess == null)
                {
                    // Shell-execute can report success without creating a process (e.g. an
                    // existing-instance handler); do not hide/shutdown for a failed start.
                    _logger.Information("The updater process did not start from {UpdaterPath}", updaterPath);
                    await _messageBoxLibrary.UpdaterLaunchFailedAsync(_externalLinks, _configuration, _logger);
                    return false;
                }

                // Hide the owner only now that the updater really started: hiding it
                // earlier left the failure dialogs below without a visible owner, and
                // Avalonia refuses to show a window owned by a hidden one (AV-26).
                if (ownerToHide is not null)
                    await RunOnUiThreadAsync(ownerToHide.Hide);

                _logger.Information("Updater launched (PID {ProcessId}); shutting down for the update",
                    Environment.ProcessId);
                // Avalonia's desktop lifetime Shutdown() is synchronous: the main window is
                // closed/disposed before this call returns, so the caller must not touch it.
                _applicationLifetime.Shutdown();
                return true;
            }
            catch (Exception ex)
            {
                // Expected condition (broken/corrupt updater, access denied); the user is
                // already notified via the message box below — not a bug report.
                _logger.Information(ex, "Failed to launch the updater at {UpdaterPath}", updaterPath);
                await _messageBoxLibrary.UpdaterLaunchFailedAsync(_externalLinks, _configuration, _logger);
                return false;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to prepare the updater");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
            return false;
        }
    }

    /// <summary>
    ///     WPF parity (<c>CheckForUpdatesService.ShowUpdateWindowAsync</c>): shows the
    ///     update log window, hides the owner window once the updater has actually been
    ///     launched, and logs manual-download guidance when the updater fails to launch.
    ///     On success the process exits, so the finally block only runs on failure paths.
    /// </summary>
    private async Task ShowUpdateWindowAsync(string? releasePackageUrl, string? updaterZipAssetUrl, Window? owner)
    {
        UpdateLogWindow? logWindow = null;
        var shuttingDown = false;

        try
        {
            logWindow = TryResolveUpdateLogWindow();
            if (logWindow is not null)
            {
                await RunOnUiThreadAsync(logWindow.Show);
                // AV-25: awaited — burst callers keep ordering and observe failures.
                await logWindow.LogAsync("Starting update process...");
            }

            if (logWindow is not null)
            {
                await logWindow.LogAsync(
                    $"Launching {UpdaterExecutableName} (auto-downloads from the release assets if needed)...");
            }

            // Give the log window a moment to paint before the process exits (WPF parity).
            if (logWindow is not null) await Task.Delay(500);

            // The owner is hidden inside LaunchUpdaterAndShutdownAsync, only after the
            // updater process has started — failure dialogs need a visible owner (AV-26).
            // A successful launch shuts the application down synchronously, disposing the
            // owner/log windows before this call returns: do not touch them afterwards.
            shuttingDown = await LaunchUpdaterAndShutdownAsync(updaterZipAssetUrl, owner);
            if (shuttingDown) return;

            // The update failed — an error was already shown to the user.
            if (logWindow is not null)
            {
                await logWindow.LogAsync("Updater launch failed.");
                if (!string.IsNullOrEmpty(releasePackageUrl))
                {
                    await logWindow.LogAsync(
                        $"Please download the update package manually from: {releasePackageUrl}");
                }
                else
                {
                    await logWindow.LogAsync(
                        $"The update package URL was not found. Please visit the GitHub releases page for {RepoOwners[0]}/{RepoName}.");
                }
            }
        }
        catch (Exception ex)
        {
            const string contextMessage = "There was an error preparing for the application update.";
            _logger.Error(ex, contextMessage);
            if (logWindow is not null)
                await logWindow.LogAsync($"An unexpected error occurred during the update process: {ex.Message}");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
        }
        finally
        {
            // Failure paths only — a successful launch shuts the process down and disposes
            // the windows synchronously, so re-showing the owner would throw.
            if (!shuttingDown)
            {
                if (logWindow is not null) await RunOnUiThreadAsync(logWindow.Close);
                if (owner is not null) await RunOnUiThreadAsync(owner.Show);
            }
        }
    }


    /// <summary>
    ///     Resolves the optional update log window from the injected service provider.
    ///     Returns null when the provider is not available (unit tests) - the log window
    ///     is optional UX, never a hard dependency of the update flow.
    /// </summary>
    private UpdateLogWindow? TryResolveUpdateLogWindow()
    {
        try
        {
            return _serviceProvider?.GetService<UpdateLogWindow>();
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Update log window unavailable; continuing the update without it");
            return null;
        }
    }

    private static Window? TryGetMainWindow()
    {
        return (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
    }

    private static async Task RunOnUiThreadAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action);
    }

    /// <summary>
    ///     Downloads and extracts the updater package into the application directory,
    ///     guarding against zip-slip path traversal. Expected network/IO failures are
    ///     logged at Information level (the caller falls back to a manual update).
    /// </summary>
    private async Task<bool> DownloadAndExtractUpdaterAsync(string url, string destinationPath)
    {
        try
        {
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();
            await using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            var fullDestinationPath = Path.GetFullPath(destinationPath);
            if (!fullDestinationPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                fullDestinationPath += Path.DirectorySeparatorChar;

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry

                var destinationFileFullPath = Path.GetFullPath(Path.Combine(fullDestinationPath, entry.FullName));

                // Case-sensitive filesystems must use an ordinal prefix check, otherwise a
                // case-variant prefix ("/app/" vs "/APP/") passes the containment test (LB-17).
                var pathComparison = OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;

                if (!destinationFileFullPath.StartsWith(fullDestinationPath, pathComparison))
                {
                    _logger.Information(
                        "Security warning: path traversal attempt in updater package entry '{Entry}'. Aborting",
                        entry.FullName);
                    return false;
                }

                var entryDirectory = Path.GetDirectoryName(destinationFileFullPath);
                if (!string.IsNullOrEmpty(entryDirectory) && !Directory.Exists(entryDirectory))
                    Directory.CreateDirectory(entryDirectory);

                entry.ExtractToFile(destinationFileFullPath, true);
            }

            // ZIP distribution carries no Unix permissions, so the freshly extracted updater
            // must be made executable again before it can be launched on Linux/macOS.
            if (!OperatingSystem.IsWindows())
                TryMakeExecutable(Path.Combine(destinationPath, UpdaterExecutableName));

            return true;
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "Failed to download or extract the updater package");
            return false;
        }
    }

    /// <summary>
    ///     Adds the execute bits to a file on Unix (best effort): ZIP-based distribution does
    ///     not preserve the executable bit and the updater cannot be launched without it.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private void TryMakeExecutable(string path)
    {
        try
        {
            const UnixFileMode executeBits =
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            var mode = File.GetUnixFileMode(path);
            if ((mode & executeBits) != executeBits)
                File.SetUnixFileMode(path, mode | executeBits);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not set the executable bit on {Path}", path);
        }
    }

}
