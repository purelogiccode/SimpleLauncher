using System.Diagnostics;
using Avalonia.Controls;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services;

internal partial class AvaloniaCheckForUpdatesService
{
    /// <summary>
    ///     Updates an AppImage install: downloads the new AppImage beside the running file,
    ///     atomically replaces it and restarts the application. AppImages run from a
    ///     read-only squashfs mount, so the portable ZIP/Updater flow cannot be used.
    /// </summary>
    private async Task UpdateAppImageAsync(string? appImageUrl, string? latestVersion, Window? owner)
    {
        UpdateLogWindow? logWindow = null;
        var shuttingDown = false;
        var appImagePath = PackagingEnvironment.AppImagePath;

        if (string.IsNullOrWhiteSpace(appImageUrl) || string.IsNullOrWhiteSpace(appImagePath))
        {
            _logger.Information("AppImage update: no AppImage asset or APPIMAGE path is available");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
            return;
        }

        try
        {
            logWindow = TryResolveUpdateLogWindow();
            if (logWindow is not null)
            {
                await RunOnUiThreadAsync(logWindow.Show);
                await logWindow.LogAsync($"Downloading Simple Launcher {latestVersion} AppImage...");
            }

            if (!await DownloadAndReplaceAppImageAsync(appImageUrl, appImagePath))
            {
                await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
                return;
            }

            if (logWindow is not null)
                await logWindow.LogAsync("Restarting Simple Launcher...");

            var startInfo = new ProcessStartInfo(appImagePath)
            {
                Arguments = "--restarting",
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(appImagePath) ?? AppDomain.CurrentDomain.BaseDirectory
            };
            using var startedProcess = Process.Start(startInfo);
            if (startedProcess is null)
            {
                _logger.Information("The updated AppImage did not start from {Path}", appImagePath);
                await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
                return;
            }

            if (owner is not null) await RunOnUiThreadAsync(owner.Hide);
            _logger.Information("Updated AppImage launched from {Path}; shutting down for the update", appImagePath);
            shuttingDown = true;
            _applicationLifetime.Shutdown();
        }
        catch (Exception ex)
        {
            // Expected during updates (read-only install folder, failed restart); the user
            // is guided to the manual download page below.
            _logger.Information(ex, "AppImage update failed");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
        }
        finally
        {
            if (logWindow is not null) await RunOnUiThreadAsync(logWindow.Close);
            if (owner is not null && !shuttingDown) await RunOnUiThreadAsync(owner.Show);
        }
    }

    /// <summary>
    ///     Downloads an AppImage beside the current file and atomically renames it over the
    ///     running one. Internal so the replacement path can be tested without launching a
    ///     process or depending on the <c>APPIMAGE</c> environment variable.
    /// </summary>
    internal async Task<bool> DownloadAndReplaceAppImageAsync(string appImageUrl, string appImagePath)
    {
        var tempPath = appImagePath + ".new";

        try
        {
            using (var response = await _httpClient.GetAsync(appImageUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var target = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    81920, FileOptions.Asynchronous);
                await source.CopyToAsync(target);
            }

            if (!await IsValidAppImageAsync(tempPath))
            {
                // A proxy/captive portal can return an HTML error page with HTTP 200; never
                // replace a working AppImage with a file that cannot be launched.
                _logger.Information("Downloaded AppImage is not a valid ELF AppImage; keeping the current file");
                TryDeleteFile(tempPath);
                return false;
            }

            // ZIP/tar distribution carries no Unix modes; the downloaded AppImage must be
            // executable before the replacement can be launched.
            if (!OperatingSystem.IsWindows())
                TryMakeExecutable(tempPath);

            // Both paths live in the same folder, so this rename is atomic: the running
            // AppImage keeps its inode until it exits and the next launch uses the new file.
            File.Move(tempPath, appImagePath, true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "AppImage update download failed");
            TryDeleteFile(tempPath);
            return false;
        }
    }

    private static async Task<bool> IsValidAppImageAsync(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length < 1 * 1024 * 1024) return false;

        await using var stream = file.OpenRead();
        var header = new byte[4];
        var read = await stream.ReadAsync(header);
        return read == 4 &&
               header[0] == 0x7F &&
               header[1] == (byte)'E' &&
               header[2] == (byte)'L' &&
               header[3] == (byte)'F';
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not delete the temporary AppImage update file {Path}", path);
        }
    }

}
