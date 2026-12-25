using System.Diagnostics;
using System.Runtime.Versioning;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.ExtractFiles;

namespace SimpleLauncher.Core.Services.DownloadService;

/// <summary>
///     Installs macOS emulator bundles shipped as DMG images: mounts the image read-only,
///     copies every top-level <c>.app</c> bundle with <c>ditto</c>, clears the quarantine
///     attribute, restores execute bits, and always detaches/removes the mount point.
/// </summary>
internal sealed class MacDiskImageInstaller
{
    private readonly ILogger _logger;
    private readonly string _tempFolder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MacDiskImageInstaller" /> class.
    /// </summary>
    /// <param name="tempFolder">The temporary folder used for the transient mount point.</param>
    /// <param name="logger">The logger used for install and expected-environment diagnostics.</param>
    public MacDiskImageInstaller(string tempFolder, ILogger logger)
    {
        _tempFolder = tempFolder;
        _logger = logger;
    }

    /// <summary>
    ///     Installs the app bundle(s) contained in a macOS disk image into the destination folder.
    /// </summary>
    /// <param name="filePath">The downloaded .dmg file.</param>
    /// <param name="destinationPath">The folder that receives the .app bundle(s).</param>
    /// <returns>True when the bundles were installed; false for expected mount/copy failures.</returns>
    [SupportedOSPlatform("macos")]
    public async Task<bool> InstallAsync(string filePath, string destinationPath)
    {
        var resolvedDestinationPath = PathHelper.ResolveRelativeToAppDirectory(destinationPath);
        if (string.IsNullOrEmpty(resolvedDestinationPath))
        {
            _logger.Information(
                $"Error installing the macOS disk image: the destination path could not be resolved: {destinationPath}");
            return false;
        }

        var mountPoint = Path.Combine(_tempFolder, $"dmg-{Guid.NewGuid():N}");
        var attached = false;
        try
        {
            Directory.CreateDirectory(resolvedDestinationPath);
            Directory.CreateDirectory(mountPoint);

            var attach = await RunProcessAsync("hdiutil",
                ["attach", "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mountPoint, filePath],
                TimeSpan.FromMinutes(5));
            if (attach.ExitCode != 0)
            {
                // Expected user-environment condition (damaged/unsupported image): Information.
                _logger.Information(
                    $"Could not mount the macOS disk image: {filePath}. hdiutil exit code {attach.ExitCode}: {attach.StandardError.Trim()}");
                return false;
            }
            attached = true;

            var appBundles = Directory.EnumerateDirectories(mountPoint, "*.app", SearchOption.TopDirectoryOnly)
                .ToList();
            if (appBundles.Count == 0)
            {
                _logger.Information(
                    $"The macOS disk image does not contain a top-level .app bundle: {filePath}");
                return false;
            }

            foreach (var appBundle in appBundles)
            {
                var destinationApp = Path.Combine(resolvedDestinationPath, Path.GetFileName(appBundle));
                if (Directory.Exists(destinationApp))
                {
                    Directory.Delete(destinationApp, true);
                }

                var copy = await RunProcessAsync("ditto", [appBundle, destinationApp], TimeSpan.FromMinutes(10));
                if (copy.ExitCode != 0)
                {
                    _logger.Information(
                        $"Could not copy {Path.GetFileName(appBundle)} out of the macOS disk image. ditto exit code {copy.ExitCode}: {copy.StandardError.Trim()}");
                    return false;
                }

                // The image carries the quarantine flag from the download; without clearing it
                // Gatekeeper blocks the emulator the user just installed from Easy Mode.
                await RunProcessAsync("xattr",
                    ["-dr", "com.apple.quarantine", destinationApp], TimeSpan.FromMinutes(1));

                MakeAppBundleExecutable(destinationApp);
            }

            _logger.Information(
                $"Installed {appBundles.Count} macOS app bundle(s) from {Path.GetFileName(filePath)} into {resolvedDestinationPath}");
            return true;
        }
        catch (Exception ex)
        {
            // Expected user-environment condition (unmountable/corrupt image): Information.
            _logger.Information(ex, $"Error installing the macOS disk image: {filePath}");
            return false;
        }
        finally
        {
            if (attached)
            {
                await RunProcessAsync("hdiutil", ["detach", mountPoint, "-force"], TimeSpan.FromMinutes(1));
            }

            try
            {
                if (Directory.Exists(mountPoint)) Directory.Delete(mountPoint, true);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not remove the DMG mount point {mountPoint}: {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Restores the execute bits on every Mach-O executable inside a freshly copied
    ///     <c>.app</c> bundle (zip/DMG extraction does not always preserve them on Unix).
    /// </summary>
    [SupportedOSPlatform("macos")]
    private void MakeAppBundleExecutable(string appBundlePath)
    {
        var macOsDirectory = Path.Combine(appBundlePath, "Contents", "MacOS");
        if (!Directory.Exists(macOsDirectory)) return;

        foreach (var executable in Directory.EnumerateFiles(macOsDirectory, "*", SearchOption.AllDirectories))
        {
            try
            {
                ExtractionService.EnsureExecuteBits(executable);
            }
            catch (Exception ex)
            {
                _logger.Debug(
                    $"[DownloadManager] Could not set the execute bits on {executable}: {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Runs an external process with an argument list (never a shell string) and returns
    ///     its exit code and captured output. A timeout kills the process and reports -1.
    /// </summary>
    private async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process();
        process.StartInfo = startInfo;
        process.Start();
        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (Exception ex)
            {
                _logger.Debug($"[DownloadManager] process.Kill() failed: {ex.Message}");
            }

            return (-1, await standardOutputTask, $"timed out after {timeout.TotalSeconds:N0}s");
        }

        return (process.ExitCode, await standardOutputTask, await standardErrorTask);
    }
}
