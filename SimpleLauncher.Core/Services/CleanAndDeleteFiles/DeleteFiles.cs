using System.Diagnostics;
using SimpleLauncher.Core.Services.CheckPaths;

namespace SimpleLauncher.Core.Services.CleanAndDeleteFiles;

/// <summary>
///     Provides file deletion helpers with retry logic for locked or read-only files.
/// </summary>
public static class DeleteFiles
{
    private const int MaxDeleteRetries = 15;
    private const int DeleteRetryDelayMs = 1000;

    /// <summary>
    ///     Synchronous version for backward compatibility. Use TryDeleteFileAsync in async contexts.
    /// </summary>
    /// <param name="filePath">The path of the file to delete.</param>
    /// <param name="logger">Optional logger for retry diagnostics.</param>
    public static void TryDeleteFile(string filePath, ILogger? logger = null)
    {
        if (string.IsNullOrEmpty(filePath)) return;

        var longPath = PathHelper.GetLongPath(filePath);
        if (!File.Exists(longPath)) return;

        for (var i = 0; i < MaxDeleteRetries; i++)
        {
            try
            {
                // Remove read-only attribute if needed. This is inside the retry
                // loop because modifying attributes on a locked file will throw -
                // if that happens we want to retry, not exit early.
                var fileInfo = new FileInfo(longPath);
                if (fileInfo.IsReadOnly) fileInfo.IsReadOnly = false;

                File.Delete(longPath);
                return;
            }
            catch (IOException ex)
            {
                if (IsFinalAttempt(i))
                {
                    logger?.Debug(
                        $"[DeleteFiles] Failed to delete file '{longPath}' after {MaxDeleteRetries} retries: {ex.Message}");
                    return;
                }

                Thread.Sleep(DeleteRetryDelayMs);
            }
            catch (UnauthorizedAccessException ex)
            {
                if (ShouldSkipLockedUpdater(filePath)) return;

                if (IsFinalAttempt(i))
                {
                    logger?.Debug(
                        $"[DeleteFiles] Failed to delete file '{longPath}' after {MaxDeleteRetries} retries (permissions): {ex.Message}");
                    return;
                }

                Thread.Sleep(DeleteRetryDelayMs);
            }
            catch (Exception ex)
            {
                logger?.Debug(
                    $"[DeleteFiles] Attempt {i + 1}/{MaxDeleteRetries}: Unexpected error deleting file '{longPath}': {ex.Message}");
                return;
            }
        }
    }

    /// <summary>
    ///     Async version for use in async contexts to avoid blocking.
    /// </summary>
    /// <param name="filePath">The path of the file to delete.</param>
    /// <param name="logger">Optional logger for retry diagnostics.</param>
    /// <param name="cancellationToken">A token that cancels retry waits.</param>
    /// <param name="timeProvider">Optional clock for retry delays; defaults to <see cref="TimeProvider.System" />.</param>
    public static async Task TryDeleteFileAsync(string filePath, ILogger? logger = null,
        CancellationToken cancellationToken = default, TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrEmpty(filePath)) return;
        cancellationToken.ThrowIfCancellationRequested();

        var longPath = PathHelper.GetLongPath(filePath);
        if (!File.Exists(longPath)) return;

        var clock = timeProvider ?? TimeProvider.System;
        for (var i = 0; i < MaxDeleteRetries; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Remove read-only attribute if needed. This is inside the retry
                // loop because modifying attributes on a locked file will throw -
                // if that happens we want to retry, not exit early.
                var fileInfo = new FileInfo(longPath);
                if (fileInfo.IsReadOnly) fileInfo.IsReadOnly = false;

                File.Delete(longPath);
                return;
            }
            catch (IOException ex)
            {
                if (IsFinalAttempt(i))
                {
                    logger?.Debug(
                        $"[DeleteFiles] Failed to delete file '{longPath}' after {MaxDeleteRetries} retries: {ex.Message}");
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(DeleteRetryDelayMs), clock, cancellationToken);
            }
            catch (UnauthorizedAccessException ex)
            {
                if (ShouldSkipLockedUpdater(filePath)) return;

                if (IsFinalAttempt(i))
                {
                    logger?.Debug(
                        $"[DeleteFiles] Failed to delete file '{longPath}' after {MaxDeleteRetries} retries (permissions): {ex.Message}");
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(DeleteRetryDelayMs), clock, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.Debug(
                    $"[DeleteFiles] Attempt {i + 1}/{MaxDeleteRetries}: Unexpected error deleting file '{longPath}': {ex.Message}");
                return;
            }
        }
    }

    /// <summary>
    ///     Attempts to delete the given directory recursively, ignoring failures.
    /// </summary>
    /// <param name="directoryPath">The path of the directory to delete.</param>
    /// <param name="logger">Optional logger for failure diagnostics.</param>
    public static void TryDeleteDirectory(string directoryPath, ILogger? logger = null)
    {
        if (string.IsNullOrEmpty(directoryPath) || !Directory.Exists(directoryPath))
            return;

        try
        {
            Directory.Delete(directoryPath, true);
        }
        catch (Exception ex)
        {
            logger?.Debug($"[DeleteFiles] Failed to delete directory '{directoryPath}': {ex.Message}");
        }
    }

    private static bool IsFinalAttempt(int attempt)
    {
        return attempt == MaxDeleteRetries - 1;
    }

    private static bool ShouldSkipLockedUpdater(string filePath)
    {
        // If the file is Updater.exe and an Updater process is still running,
        // skip silently - the file is locked and will be cleaned up on next launch.
        if (!Path.GetFileName(filePath).Equals("Updater.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            return Process.GetProcessesByName("Updater").Length != 0;
        }
        catch
        {
            // Process check failed, proceed with normal retry logic.
            return false;
        }
    }
}
