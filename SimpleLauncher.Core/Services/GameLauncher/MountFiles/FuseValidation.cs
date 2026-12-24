using System.Diagnostics;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Validates whether FUSE is available for the Linux CHDMounter build. The FUSE device node
///     only exists when the kernel module is loaded and the user can access it, so it doubles as
///     a cheap availability probe before launching the tool.
/// </summary>
internal static class FuseValidation
{
    private const string FuseDevicePath = "/dev/fuse";

    /// <summary>
    ///     Checks whether the FUSE device node exists (Linux only). macOS uses macFUSE and is not
    ///     covered because the launcher ships no macOS payload. Flatpak is excluded on purpose:
    ///     a mount created inside the sandbox is not visible to emulators launched on the host,
    ///     so the extraction/conversion fallbacks are used instead.
    /// </summary>
    public static bool IsFuseAvailable() =>
        OperatingSystem.IsLinux() && !PackagingEnvironment.IsFlatpak && File.Exists(FuseDevicePath);

    /// <summary>
    ///     Releases a FUSE mount. Needed when the CHDMounter process was killed instead of
    ///     shutting down cleanly: the kernel keeps the mount registered as a disconnected
    ///     "Transport endpoint is not connected" stub until it is explicitly unmounted, which
    ///     would otherwise leave the mount-point directory behind. Tries fusermount3 first, then
    ///     umount; failures are logged at Debug level and ignored.
    /// </summary>
    /// <param name="mountPoint">The mount-point directory passed to CHDMounter.</param>
    /// <param name="logger">The logger used for Debug-level diagnostics.</param>
    public static void TryUnmount(string mountPoint, ILogger logger)
    {
        var candidates = new[]
        {
            ("fusermount3", "-u"),
            ("umount", null)
        };

        foreach (var (command, flag) in candidates)
        {
            try
            {
                using var unmount = new Process();
                unmount.StartInfo = new ProcessStartInfo
                {
                    FileName = command,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                if (flag is not null) unmount.StartInfo.ArgumentList.Add(flag);
                unmount.StartInfo.ArgumentList.Add(mountPoint);

                if (!unmount.Start()) continue;

                // Drain both redirected streams asynchronously: a chatty unmount tool must
                // not block on a full pipe, and abandoned reads after a timeout/kill must be
                // observed so they cannot surface as unobserved task exceptions.
                var stdoutTask = unmount.StandardOutput.ReadToEndAsync();
                var stderrTask = unmount.StandardError.ReadToEndAsync();
                ObserveReadTask(stdoutTask);
                ObserveReadTask(stderrTask);

                if (!unmount.WaitForExit(5000))
                {
                    try
                    {
                        unmount.Kill(true);
                        unmount.WaitForExit(2000);
                    }
                    catch (InvalidOperationException ex)
                    {
                        logger.Debug($"[FuseValidation] Could not kill {command}: {ex.Message}");
                    }

                    logger.Debug($"[FuseValidation] {command} timed out unmounting '{mountPoint}'.");
                    continue;
                }

                if (unmount.ExitCode == 0)
                {
                    logger.Debug($"[FuseValidation] Unmounted '{mountPoint}' with {command}.");
                    return;
                }
            }
            catch (Exception ex)
            {
                logger.Debug($"[FuseValidation] {command} could not unmount '{mountPoint}': {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Observes a redirected-stream read task so killing/disposing a timed-out process
    ///     cannot surface a faulted read as an unobserved task exception.
    /// </summary>
    private static void ObserveReadTask(Task<string>? task)
    {
        if (task is null) return;

        _ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
