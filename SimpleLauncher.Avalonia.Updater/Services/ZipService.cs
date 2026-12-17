using System.Diagnostics;
using System.Security;
using SharpCompress.Common;
using SharpCompress.Readers;
using SharpCompress.Readers.Zip;

namespace SimpleLauncher.Avalonia.Updater.Services;

/// <summary>
///     Service for extracting ZIP archives with security checks and progress reporting.
/// </summary>
internal class ZipService
{
    private const int FileBufferSize = 81920; // 80KB buffer for efficient file I/O
    private const int FileWriteRetryAttempts = 5; // Number of retry attempts for locked files
    private const int FileWriteRetryDelayMs = 500; // Delay between retry attempts
    private const int FileUnlockWaitTimeoutMs = 30000; // Max wait for a file held by another process to be released
    private const int FileUnlockPollIntervalMs = 500; // Poll interval while waiting for file locks to clear

    private readonly string _appDirectory;

    /// <summary>
    ///     Initializes a new instance of the ZipService class.
    /// </summary>
    /// <param name="appDirectory">The directory where files should be extracted.</param>
    public ZipService(string appDirectory)
    {
        _appDirectory = appDirectory;
    }

    /// <summary>
    ///     Gets or sets the array of filenames to exclude from extraction.
    ///     These are typically files that should not be overwritten (like the updater itself).
    /// </summary>
    public string[] IgnoredFiles { get; set; } = Array.Empty<string>();

    /// <summary>
    ///     Event raised when extraction progress changes.
    /// </summary>
    public event EventHandler<EventArgs<ExtractionProgressInfo>>? ProgressChanged;

    /// <summary>
    ///     Event raised when a log message needs to be displayed.
    /// </summary>
    public event EventHandler<EventArgs<string>>? LogMessage;

    /// <summary>
    ///     Extracts a ZIP archive from a memory stream to the application directory.
    ///     Uses streaming extraction without upfront indexing for faster start.
    ///     UPD-05: extraction is staged, never in-place. Every entry is validated and
    ///     written to a sibling staging directory first; only after the whole archive
    ///     is staged is each file swapped onto the live install with a <c>.updbak</c>
    ///     backup and rollback on failure — a mid-update failure (cancel, disk-full,
    ///     lock, power loss) can no longer leave half-old/half-new binaries behind.
    /// </summary>
    /// <param name="zipStream">The memory stream containing the ZIP archive.</param>
    /// <param name="cancellationToken">Token to cancel the extraction operation.</param>
    /// <returns>The number of files extracted.</returns>
    /// <exception cref="SecurityException">Thrown when a ZIP entry attempts to escape the target directory.</exception>
    /// <exception cref="IOException">Thrown when staging/swap fails (including insufficient disk space).</exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled.</exception>
    public async Task<int> ExtractFromStreamAsync(MemoryStream zipStream, CancellationToken cancellationToken = default)
    {
        LogMessage?.Invoke(this, new EventArgs<string>("Extracting update files..."));

        zipStream.Position = 0;
        var extractedCount = 0;

        var appDirectoryFullPath = EnsureTrailingSeparator(Path.GetFullPath(_appDirectory));

        // UPD-05: sibling staging directory — same volume as the install, so the later
        // per-file swaps are atomic moves. Leftovers from a crashed run are removed first.
        // TrimEndingDirectorySeparator keeps a volume root intact ("C:\", "/"); a plain
        // TrimEnd would turn "C:\" into "C:" — a drive-relative path that resolves against
        // the process's current directory instead of the install directory.
        var stagingRoot =
            Path.TrimEndingDirectorySeparator(appDirectoryFullPath) + ".update-staging";
        var stagingRootFullPath = EnsureTrailingSeparator(Path.GetFullPath(stagingRoot));
        CleanupDirectoryQuietly(stagingRoot);
        Directory.CreateDirectory(stagingRoot);

        try
        {
            // Phase 1: validate every entry and extract into staging (live install untouched).
            // The archive's Unix mode (when present) is carried along so a brand-new
            // executable installed by this update gets its execute bit applied too.
            var stagedFiles = new List<(string RelativePath, string StagedPath, UnixFileMode? ArchiveMode)>();

            // UPD-25: reject archives that contain two entries for the same destination.
            // The swap would treat the second entry as a replacement of the first: it
            // overwrites the first entry's .updbak, so a failure between the two moves
            // could restore a staged copy instead of the user's original file.
            var destinations = new HashSet<string>(
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

            // Use ZipReader for streaming extraction - no upfront indexing needed
            using (var reader = ZipReader.Open(zipStream, new ReaderOptions { LeaveStreamOpen = true }))
            {
                while (reader.MoveToNextEntry())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entryKey = reader.Entry.Key;

                    try
                    {
                        // Skip entries without keys
                        if (string.IsNullOrEmpty(entryKey))
                            continue;

                        // UPD-04: reject symbolic-link entries at the archive level. SharpCompress
                        // surfaces the link target; materializing links would let a later entry
                        // (or a FileMode.Create write) escape AppDirectory through the link.
                        if (!string.IsNullOrEmpty(reader.Entry.LinkTarget))
                        {
                            throw new SecurityException(
                                $"Zip entry is a symbolic link, refusing to extract: {entryKey}");
                        }

                        // UPD-04: reject Windows alternate data streams. Entry keys are relative,
                        // so any ':' can only be an ADS (e.g. "file.exe:hidden").
                        if (entryKey.Contains(':'))
                        {
                            throw new SecurityException(
                                $"Zip entry contains an alternate data stream, refusing to extract: {entryKey}");
                        }

                        // Validate and sanitize entry path to prevent path traversal attacks.
                        // The same relative path is resolved under BOTH roots — a ".." that
                        // escapes the install dir would escape staging too, so both are checked.
                        // Normalize: remove leading slashes, collapse "."/".." segments so a
                        // non-canonical entry cannot masquerade as a non-root path below.
                        var trimmedEntry = NormalizeEntryPath(entryKey.TrimStart('/', '\\'));

                        // Skip directory entries (created implicitly with their files)
                        if (reader.Entry.IsDirectory)
                            continue;

                        // UPD-23: only skip updater-owned files at the ARCHIVE ROOT.
                        // Matching on the bare file name also skipped e.g.
                        // "subdir/Updater.dll" (overbroad); matching is
                        // case-insensitive so case/extension variants at the root
                        // are still covered.
                        var isRootEntry = !trimmedEntry.Contains('/') && !trimmedEntry.Contains('\\');
                        var fileName = Path.GetFileName(trimmedEntry);
                        if (isRootEntry && !string.IsNullOrEmpty(fileName) &&
                            IgnoredFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                        {
                            LogMessage?.Invoke(this,
                                new EventArgs<string>($"Skipping self-update file: {entryKey}"));
                            continue;
                        }

                        var stagedPath = Path.GetFullPath(Path.Combine(stagingRoot, trimmedEntry));
                        var destinationPath = Path.GetFullPath(Path.Combine(_appDirectory, trimmedEntry));

                        // Security check: ensure the resolved destination path is within AppDirectory
                        // This is the actual guard — it catches all traversal attempts including encoded or multi-level ".."
                        if (!stagedPath.StartsWith(stagingRootFullPath, PathComparison) ||
                            !destinationPath.StartsWith(appDirectoryFullPath, PathComparison))
                        {
                            throw new SecurityException(
                                $"Zip entry attempts to escape target directory: {entryKey}");
                        }

                        // UPD-25: two entries resolving to the same live file would corrupt
                        // the backup/rollback chain (see the destinations declaration above).
                        // Comparison follows the target filesystem's case sensitivity.
                        if (!destinations.Add(destinationPath))
                        {
                            throw new SecurityException(
                                $"Zip archive contains multiple entries for the same file: {entryKey}");
                        }

                        // UPD-04: refuse to write through (or overwrite) a reparse point / symlink
                        // planted by an earlier entry of this same archive or a previous run —
                        // FileMode.Create would otherwise follow it outside AppDirectory even
                        // though this entry's own path passed the containment check above.
                        ThrowIfPathContainsLink(stagedPath, entryKey, stagingRootFullPath);
                        ThrowIfPathContainsLink(destinationPath, entryKey, appDirectoryFullPath);

                        var stagingDirectory = Path.GetDirectoryName(stagedPath);

                        if (!string.IsNullOrEmpty(stagingDirectory) && !Directory.Exists(stagingDirectory))
                            Directory.CreateDirectory(stagingDirectory);

                        // UPD-21: fail fast on a full disk instead of burning five
                        // lock-retries per file and then blaming file locks.
                        ThrowIfInsufficientSpace(stagingRoot, reader.Entry.Size, entryKey);

                        // Extract with retry logic for locked files
                        await ExtractFileWithRetryAsync(reader, stagedPath, entryKey, cancellationToken);
                        stagedFiles.Add((trimmedEntry, stagedPath, TryGetUnixFileModeFromEntry(reader.Entry)));

                        // UPD-22: count and announce only AFTER the bytes hit the disk —
                        // a failed/aborted write must not inflate the progress count.
                        extractedCount++;

                        // Report extraction progress (current file only, no percentage)
                        ProgressChanged?.Invoke(this, new EventArgs<ExtractionProgressInfo>(new ExtractionProgressInfo
                        {
                            CurrentFile = entryKey,
                            ExtractedCount = extractedCount
                        }));

                        LogMessage?.Invoke(this, new EventArgs<string>($"Extracted: {entryKey}"));
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // User cancel (Cancel button / window close) is not a bug and not an
                        // error: keep it below the bug-report sink's Warning threshold.
                        // Bugs #66949/#66950: user-cancelled extractions were reported as errors.
                        Log.Information("Extraction cancelled by user while processing: {EntryKey}", entryKey);
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // UPD-24: log here with entry context, but report the bug ONCE
                        // at the UpdateService level — reporting here too spammed the
                        // bug API twice per file (including for malicious zips).
                        // A locked staging file is an expected user-environment condition
                        // (bugs #67442-67445) — Information level, never a bug report.
                        // Disk-full, ACL and path-length failures are equally expected when
                        // updating a live installation (bug 71049) and stay at Information;
                        // only genuine defects (for example a malicious archive) are errors.
                        if (ex is FileLockedException)
                        {
                            Log.Information(ex, "File locked while extracting: {EntryKey}", entryKey);
                        }
                        else if (ex is IOException or UnauthorizedAccessException)
                        {
                            Log.Information(ex, "Error extracting file: {EntryKey}", entryKey);
                        }
                        else
                        {
                            // Report genuine defects once at the UpdateService level; log the
                            // entry context at Debug here so one failure cannot file multiple bugs.
                            Log.Debug(ex, "Error extracting file: {EntryKey}", entryKey);
                        }

                        throw;
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Phase 2: swap the fully-staged tree onto the live install (UPD-05).
            await SwapStagedFilesAsync(stagedFiles, appDirectoryFullPath, cancellationToken);
        }
        finally
        {
            CleanupDirectoryQuietly(stagingRoot);
        }

        // Report completion
        ProgressChanged?.Invoke(this, new EventArgs<ExtractionProgressInfo>(new ExtractionProgressInfo
        {
            CurrentFile = null,
            ExtractedCount = extractedCount
        }));

        LogMessage?.Invoke(this, new EventArgs<string>($"Extraction complete ({extractedCount} files extracted)"));
        return extractedCount;
    }

    /// <summary>
    ///     Swaps fully-staged files onto the live install (UPD-05). Each existing file is
    ///     moved to a <c>.updbak</c> backup first, then the staged file is moved into place
    ///     (same-volume move = atomic). If any swap fails, already-swapped files are rolled
    ///     back from their backups; on success the backups are deleted.
    /// </summary>
    private async Task SwapStagedFilesAsync(
        List<(string RelativePath, string StagedPath, UnixFileMode? ArchiveMode)> stagedFiles,
        string appDirectoryFullPath, CancellationToken cancellationToken)
    {
        // UPD-06 (disk-full): the staged payload is already on the install volume and the
        // swap only renames files, so do not charge stagedBytes again — Phase 1 checked the
        // payload plus this safety reserve before every write. Just verify the reserve is
        // still available before touching a single live file.
        const long reserveBytes = 64L * 1024 * 1024;
        if (TryGetAvailableFreeSpace(appDirectoryFullPath, out var availableFreeSpace, out var volumeName) &&
            availableFreeSpace < reserveBytes)
        {
            throw new IOException(
                $"Insufficient free disk space to finish the update on {volumeName}: keep at least " +
                $"{DownloadService.FormatBytes(reserveBytes)} free, only {DownloadService.FormatBytes(availableFreeSpace)} available.");
        }

        // Recover .updbak files left by a previously interrupted swap for exactly the
        // files this update replaces. The old drive-wide recursive search could abort on
        // protected system directories (e.g. "D:\System Volume Information", bugs
        // #68274/#68441) and was unbounded when the app directory is a drive root.
        RecoverPreviousBackups(stagedFiles, appDirectoryFullPath);

        // Wait for any live file that is still held open (the application not fully exited
        // yet, an antivirus scan, a second instance) to be released before the swap — a
        // locked file aborted the update with "used by another process" (bugs #67442-67445).
        await WaitForLockedTargetFilesAsync(stagedFiles, cancellationToken);

        LogMessage?.Invoke(this,
            new EventArgs<string>($"Staged {stagedFiles.Count} files — installing onto live application..."));
        // Track every file this swap touches so a failed install can be undone completely:
        // pre-existing files record their .updbak as soon as it is created (a failure of
        // the staged move itself must not orphan the original), and brand-new files are
        // recorded so rollback removes them again.
        var installed = new List<(string FinalPath, string? BackupPath)>();
        try
        {
            foreach (var (relativePath, stagedPath, archiveMode) in stagedFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var finalPath = Path.GetFullPath(Path.Combine(_appDirectory, relativePath));

                if (!finalPath.StartsWith(appDirectoryFullPath, PathComparison))
                {
                    throw new SecurityException(
                        $"Zip entry attempts to escape target directory: {relativePath}");
                }

                ThrowIfPathContainsLink(finalPath, relativePath, appDirectoryFullPath);

                var finalDirectory = Path.GetDirectoryName(finalPath);
                if (!string.IsNullOrEmpty(finalDirectory) && !Directory.Exists(finalDirectory))
                    Directory.CreateDirectory(finalDirectory);

                string? backupPath = null;
                UnixFileMode? previousMode = null;
                if (File.Exists(finalPath))
                {
                    // UPD-04: archive mode bits are never applied, but on Unix the replaced
                    // file's mode must survive the swap — losing it would strip the
                    // executable bit from the app/updater and tools after an update.
                    previousMode = TryGetUnixFileMode(finalPath);
                    ClearReadOnlyAttribute(finalPath);
                    backupPath = finalPath + ".updbak";
                    if (File.Exists(backupPath))
                    {
                        ClearReadOnlyAttribute(backupPath);
                        File.Delete(backupPath);
                    }

                    await MoveFileWithRetryAsync(finalPath, backupPath, relativePath, cancellationToken);

                    // Record the backup before moving the staged file into place: if that
                    // move fails, the rollback below must still restore the original.
                    installed.Add((finalPath, backupPath));
                }

                await MoveFileWithRetryAsync(stagedPath, finalPath, relativePath, cancellationToken);

                // A replaced file keeps its live mode; a brand-new file gets the mode the
                // release zip carries (0755 for executables), so updates that add an
                // executable do not install it without the execute bit.
                TryApplyUnixFileMode(finalPath, previousMode ?? archiveMode);
                if (backupPath == null)
                    installed.Add((finalPath, null));

                ProgressChanged?.Invoke(this, new EventArgs<ExtractionProgressInfo>(new ExtractionProgressInfo
                {
                    CurrentFile = relativePath,
                    ExtractedCount = installed.Count
                }));
            }
        }
        catch
        {
            // Best-effort rollback: delete files that did not exist before the update and
            // restore every original from its backup (including backups whose staged move
            // never completed).
            foreach (var (finalPath, backupPath) in installed)
            {
                try
                {
                    if (File.Exists(finalPath))
                    {
                        ClearReadOnlyAttribute(finalPath);
                        File.Delete(finalPath);
                    }

                    if (backupPath != null && File.Exists(backupPath))
                    {
                        ClearReadOnlyAttribute(backupPath);
                        File.Move(backupPath, finalPath);
                    }
                }
                catch (Exception rollbackEx)
                {
                    Log.Warning(rollbackEx, "Failed to roll back file after failed update: {FinalPath}", finalPath);
                }
            }

            throw;
        }

        // Success — backups are no longer needed.
        foreach (var (_, backupPath) in installed)
        {
            if (backupPath == null) continue;
            try
            {
                if (File.Exists(backupPath))
                    File.Delete(backupPath);
            }
            catch (Exception ex)
            {
                // Best effort: a leftover .updbak is harmless and is recovered/removed by
                // the next update. Expected environment condition (AV/OneDrive lock).
                Log.Information(ex, "Failed to delete update backup file: {BackupPath}", backupPath);
            }
        }

        LogMessage?.Invoke(this, new EventArgs<string>($"Installed {installed.Count} files onto live application."));
    }

    /// <summary>
    ///     Waits (bounded) for files that are about to be replaced to be released by any other
    ///     process before the swap starts. The main application is force-closed before the
    ///     updater runs, but its handles (or an antivirus scan of the new binary) can outlive
    ///     it — writing through such a lock aborted the update with "used by another process"
    ///     (bugs #67442-67445). Throws <see cref="FileLockedException" /> when a file stays
    ///     locked past the wait; callers treat that as an expected user condition.
    /// </summary>
    private async Task WaitForLockedTargetFilesAsync(
        List<(string RelativePath, string StagedPath, UnixFileMode? ArchiveMode)> stagedFiles,
        CancellationToken cancellationToken)
    {
        var lockedFiles = new List<(string RelativePath, string FinalPath)>();
        foreach (var (relativePath, _, _) in stagedFiles)
        {
            var finalPath = Path.GetFullPath(Path.Combine(_appDirectory, relativePath));
            if (File.Exists(finalPath) && !IsFileUnlocked(finalPath))
                lockedFiles.Add((relativePath, finalPath));
        }

        if (lockedFiles.Count == 0)
            return;

        LogMessage?.Invoke(this,
            new EventArgs<string>(
                $"Waiting for {lockedFiles.Count} file(s) still in use by another process to be released..."));
        foreach (var (relativePath, _) in lockedFiles)
            LogMessage?.Invoke(this, new EventArgs<string>($"File in use: {relativePath}"));

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < FileUnlockWaitTimeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(FileUnlockPollIntervalMs, cancellationToken);

            lockedFiles.RemoveAll(file => IsFileUnlocked(file.FinalPath));
            if (lockedFiles.Count == 0)
            {
                LogMessage?.Invoke(this,
                    new EventArgs<string>("All update files have been released. Installing..."));
                return;
            }
        }

        var lockedNames = string.Join(", ", lockedFiles.Select(file => file.RelativePath));
        throw new FileLockedException(
            "The update cannot be installed because the following file(s) are still in use by another process: " +
            $"{lockedNames}. Close Simple Launcher (and any antivirus scan of the install folder) and try again.");
    }

    /// <summary>
    ///     Probes whether a file can be opened exclusively — i.e. no other process holds it.
    ///     Read-only files are reported as unlocked: the swap clears the read-only attribute
    ///     before moving them, so their ACL state must not stall the wait.
    /// </summary>
    private static bool IsFileUnlocked(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException ex) when (IsFileLockError(ex))
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Deterministic I/O or ACL failures are not lock conditions — let the swap
            // surface their real cause instead of stalling the wait.
            return true;
        }
    }

    /// <summary>
    ///     Moves a file with retry logic for locked or transiently-denied files (same-volume
    ///     moves are atomic). UPD-21: file LOCK errors and access denials caused by a closing
    ///     handle / antivirus / OneDrive filter are retried; deterministic failures (disk
    ///     full, path too long) throw immediately with their real cause. The read-only
    ///     attribute is cleared on both ends first — extracted installs frequently carry
    ///     read-only files (bugs #68287/#68288), and the swap must be able to replace them.
    /// </summary>
    private async Task MoveFileWithRetryAsync(string sourcePath, string destinationPath, string entryKey,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= FileWriteRetryAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ClearReadOnlyAttribute(sourcePath);
            ClearReadOnlyAttribute(destinationPath);

            try
            {
                File.Move(sourcePath, destinationPath);
                return; // Success, exit the method
            }
            catch (IOException ex)
            {
                if (!IsFileLockError(ex) || attempt >= FileWriteRetryAttempts)
                {
                    if (IsFileLockError(ex))
                    {
                        throw new FileLockedException(
                            $"Failed to move file after {FileWriteRetryAttempts} attempts: {entryKey}. " +
                            "The file is locked by another process.",
                            ex);
                    }

                    throw new IOException($"Failed to move file '{entryKey}': {ex.Message}", ex);
                }

                // File is locked by another process, retry after delay
                LogMessage?.Invoke(this,
                    new EventArgs<string>(
                        $"File locked ({attempt}/{FileWriteRetryAttempts}): {entryKey} - retrying in {FileWriteRetryDelayMs * attempt}ms..."));
                await Task.Delay(FileWriteRetryDelayMs * attempt, cancellationToken);
            }
            catch (UnauthorizedAccessException ex)
            {
                // Access denied while a swap is in flight is often transient: an antivirus
                // scan, the closing application or OneDrive still holds/filters the file.
                // Retry; only a persistent denial becomes the actionable permissions error.
                if (attempt >= FileWriteRetryAttempts)
                {
                    throw new IOException(
                        $"Cannot move file '{entryKey}': access denied. " +
                        "Check the install folder permissions and run the updater with sufficient rights.",
                        ex);
                }

                LogMessage?.Invoke(this,
                    new EventArgs<string>(
                        $"File access denied ({attempt}/{FileWriteRetryAttempts}): {entryKey} - retrying in {FileWriteRetryDelayMs * attempt}ms..."));
                await Task.Delay(FileWriteRetryDelayMs * attempt, cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Reads a file's Unix permission mode (null on Windows or when it cannot be read).
    /// </summary>
    private static UnixFileMode? TryGetUnixFileMode(string path)
    {
        if (OperatingSystem.IsWindows()) return null;

        try
        {
            return File.GetUnixFileMode(path);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    ///     Reads the Unix permission bits stored in a ZIP entry's external attributes (the
    ///     release packaging script stamps 0755/0644 with a Unix "made by" host). Returns
    ///     null for entries without Unix mode data, so the staged file mode is left alone.
    /// </summary>
    private static UnixFileMode? TryGetUnixFileModeFromEntry(IEntry? entry)
    {
        if (OperatingSystem.IsWindows() || entry?.Attrib is not { } attrib) return null;

        // External attributes (32-bit): the high 16 bits are the Unix st_mode when packed
        // on Unix (0x81ED = 0100755); the permissions are the low 9 bits of that mode.
        var mode = ((uint)attrib >> 16) & 0xFFFF;
        var permissions = mode & 0x1FF;
        return permissions == 0 ? null : (UnixFileMode)permissions;
    }

    /// <summary>
    ///     Re-applies a preserved Unix permission mode to a swapped file (best effort).
    /// </summary>
    private static void TryApplyUnixFileMode(string path, UnixFileMode? mode)
    {
        if (mode is null || OperatingSystem.IsWindows()) return;

        try
        {
            File.SetUnixFileMode(path, mode.Value);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to preserve Unix file mode after update: {Path}", path);
        }
    }

    /// <summary>
    ///     Clears the read-only attribute on an existing file (best effort).
    /// </summary>
    private static void ClearReadOnlyAttribute(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
        catch
        {
            // Best effort — the move will report the error if this fails
        }
    }

    /// <summary>
    ///     Containment comparisons must follow the target filesystem's case rules: on Linux a
    ///     case-insensitive prefix check accepts "/HOME/USER/App/pwn" for "/home/user/app" and
    ///     lets a crafted entry write outside the install directory (LB-17 parity with the
    ///     app's updater-package extraction).
    /// </summary>
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string EnsureTrailingSeparator(string fullPath)
    {
        // UPD-03: the containment prefix must end in a separator — without it,
        // e.g. "C:\AppEvil\pwn.exe" passes StartsWith("C:\App") and escapes.
        return fullPath.EndsWith(Path.DirectorySeparatorChar) ? fullPath : fullPath + Path.DirectorySeparatorChar;
    }

    /// <summary>
    ///     Normalizes a ZIP entry path before the security checks: collapses "." and ".."
    ///     segments so entries like "./Updater.exe" or "sub/../Updater.exe" (which resolve
    ///     to the archive root) cannot bypass the updater self-protection check (UPD-23).
    ///     A leading ".." is kept so the containment check below still rejects it.
    /// </summary>
    private static string NormalizeEntryPath(string entry)
    {
        var segments = entry.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var normalized = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            switch (segment)
            {
                case ".":
                    continue;
                case "..":
                    // Pop an ordinary segment, but preserve ALL leading ".." segments: the
                    // previous condition popped the first preserved ".." on the second one,
                    // turning "../../evil" into an in-root "evil" instead of rejecting it.
                    if (normalized.Count > 0 &&
                        !string.Equals(normalized[^1], "..", StringComparison.Ordinal))
                        normalized.RemoveAt(normalized.Count - 1);
                    else
                        normalized.Add(segment);
                    continue;
                default:
                    normalized.Add(segment);
                    break;
            }
        }

        return string.Join(Path.DirectorySeparatorChar, normalized);
    }

    /// <summary>
    ///     Deletes a staging directory quietly (leftovers from a crashed run). Read-only
    ///     files that survive from a previous extraction would make the recursive delete
    ///     fail with access denied on Windows (bug #68416), so their attributes are cleared
    ///     first. A directory still locked by OneDrive/antivirus is an expected environment
    ///     condition — logged at Information, never reported as a bug.
    /// </summary>
    private void CleanupDirectoryQuietly(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                ClearReadOnlyAttributesRecursively(directory);
                Directory.Delete(directory, true);
                LogMessage?.Invoke(this, new EventArgs<string>("Removed stale update staging directory."));
            }
        }
        catch (Exception ex)
        {
            Log.Information(ex, "Failed to clean staging directory: {Directory}", directory);
        }
    }

    /// <summary>
    ///     Clears the read-only attribute of every file in a directory tree (best effort).
    ///     Inaccessible subdirectories (system/OneDrive metadata) are skipped so the caller
    ///     still gets a chance to delete the remaining tree.
    /// </summary>
    private static void ClearReadOnlyAttributesRecursively(string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var file in Directory.EnumerateFiles(directory, "*", options))
            ClearReadOnlyAttribute(file);
    }

    /// <summary>
    ///     Recovers <c>.updbak</c> files left by a previously interrupted swap of the files
    ///     this update is about to replace: when the live file exists the backup is
    ///     orphaned (the swap completed) and is deleted; when the live file is missing the
    ///     backup is the only remaining copy of the original and is restored instead of
    ///     being destroyed. Only the exact destinations of the staged payload are probed,
    ///     so protected system directories can never abort the update (bugs #68274/#68441).
    /// </summary>
    private void RecoverPreviousBackups(
        List<(string RelativePath, string StagedPath, UnixFileMode? ArchiveMode)> stagedFiles,
        string appDirectoryFullPath)
    {
        foreach (var (relativePath, _, _) in stagedFiles)
        {
            var finalPath = Path.GetFullPath(Path.Combine(_appDirectory, relativePath));
            if (!finalPath.StartsWith(appDirectoryFullPath, PathComparison))
                continue; // the swap re-validates containment before touching the file

            var backupPath = finalPath + ".updbak";
            try
            {
                if (!File.Exists(backupPath))
                    continue;

                if (!File.Exists(finalPath))
                {
                    ClearReadOnlyAttribute(backupPath);
                    File.Move(backupPath, finalPath);
                    Log.Information("Restored a file left by an interrupted update: {LivePath}", finalPath);
                }
                else
                {
                    ClearReadOnlyAttribute(backupPath);
                    File.Delete(backupPath);
                }
            }
            catch (Exception ex)
            {
                // Expected environment condition (antivirus/OneDrive lock, ACL): the swap
                // below reports the real error if the file is actually in the way.
                Log.Information(ex, "Could not clean up a stale update backup: {BackupPath}", backupPath);
            }
        }
    }

    /// <summary>
    ///     Throws when <paramref name="destinationPath" /> itself, or any existing
    ///     component of its directory chain, is a symbolic link, junction, or other
    ///     reparse point (UPD-04). Checked immediately before the write so an entry
    ///     extracted earlier in this same pass cannot redirect a later one.
    /// </summary>
    /// <exception cref="SecurityException">A link was found on the destination path.</exception>
    private static void ThrowIfPathContainsLink(string destinationPath, string entryKey, string? stopAtRoot = null)
    {
        // The final component (may exist from a previous run).
        if (IsLink(destinationPath))
            throw new SecurityException($"Zip entry targets a symbolic link, refusing to extract: {entryKey}");

        // Each existing ancestor directory. The install/staging root itself is exempt: a user
        // may legitimately install into a junction/symlink (D:\Games\SL -> C:\Apps\SL) or a
        // OneDrive-hydrated folder, and rejecting that made every update impossible. Links
        // planted *inside* the root are still rejected.
        var directory = Path.GetDirectoryName(destinationPath);
        while (!string.IsNullOrEmpty(directory))
        {
            if (stopAtRoot is not null && IsSameDirectory(directory, stopAtRoot))
                break;

            if (IsLink(directory))
            {
                throw new SecurityException(
                    $"Zip entry path traverses a symbolic link, refusing to extract: {entryKey}");
            }

            directory = Path.GetDirectoryName(directory);
        }
    }

    private static bool IsSameDirectory(string first, string second)
    {
        return string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
            PathComparison);
    }

    private static bool IsLink(string path)
    {
        try
        {
            // LinkTarget uses lstat semantics: detects symlinks/junctions on both
            // platforms, including dangling ones that Exists checks would miss.
            if (new FileInfo(path).LinkTarget != null || new DirectoryInfo(path).LinkTarget != null)
                return true;

            // Unix GetAttributes stats the link target, so this only fires on Windows —
            // kept for junctions/mount points LinkTarget may not report.
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
        }
        catch
        {
            // Path does not exist (yet) — nothing to follow.
            return false;
        }
    }

    /// <summary>
    ///     Extracts a file from the ZIP reader with retry logic for locked files.
    ///     Files are created with default ACLs/mode — archive permission bits
    ///     (including Unix setuid/setgid) are never applied (UPD-04). The swap
    ///     later restores the replaced file's previous Unix mode.
    ///     UPD-05: the destination is inside the staging directory; the live
    ///     install is only touched later by <see cref="SwapStagedFilesAsync" />.
    ///     UPD-20: written with <see cref="FileShare.None" /> — a concurrent reader
    ///     (Explorer, AV scanner, second updater, not-yet-exited app) must never
    ///     observe or load a half-written binary.
    ///     UPD-21: only transient file LOCK errors are retried — deterministic
    ///     failures (disk full, ACL, path too long) throw immediately with their
    ///     real cause instead of burning retries and blaming locks.
    /// </summary>
    /// <param name="reader">The ZIP reader positioned at the entry to extract.</param>
    /// <param name="destinationPath">The destination file path.</param>
    /// <param name="entryKey">The ZIP entry key for logging purposes.</param>
    /// <param name="cancellationToken">Token to cancel the extraction operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="IOException">Thrown when the file cannot be written after all retry attempts.</exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled.</exception>
    private async Task ExtractFileWithRetryAsync(IReader reader, string destinationPath, string entryKey,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= FileWriteRetryAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Clear read-only attribute if the file already exists (e.g., from a previous installation)
            if (File.Exists(destinationPath))
                ClearReadOnlyAttribute(destinationPath);

            try
            {
                await using var destinationFileStream = new FileStream(
                    destinationPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    FileBufferSize,
                    true);
                await using var entryStream = reader.OpenEntryStream();
                await entryStream.CopyToAsync(destinationFileStream, cancellationToken);
                return; // Success, exit the method
            }
            catch (IOException ex)
            {
                if (!IsFileLockError(ex) || attempt >= FileWriteRetryAttempts)
                {
                    if (IsFileLockError(ex))
                    {
                        throw new FileLockedException(
                            $"Failed to extract file after {FileWriteRetryAttempts} attempts: {entryKey}. " +
                            "The file is locked by another process.",
                            ex);
                    }

                    throw new IOException($"Failed to write file '{entryKey}': {ex.Message}", ex);
                }

                // File is locked by another process, retry after delay
                LogMessage?.Invoke(this,
                    new EventArgs<string>(
                        $"File locked ({attempt}/{FileWriteRetryAttempts}): {entryKey} - retrying in {FileWriteRetryDelayMs * attempt}ms..."));
                await Task.Delay(FileWriteRetryDelayMs * attempt,
                    cancellationToken); // Increasing delay for each attempt
            }
            catch (UnauthorizedAccessException ex)
            {
                // A transient denial (antivirus/OneDrive filter, handle closing) is retried;
                // only a persistent one is surfaced with the actionable permissions error.
                if (attempt >= FileWriteRetryAttempts)
                {
                    throw new IOException(
                        $"Cannot write file '{entryKey}': access denied. " +
                        "Check the install folder permissions and run the updater with sufficient rights.",
                        ex);
                }

                LogMessage?.Invoke(this,
                    new EventArgs<string>(
                        $"File access denied ({attempt}/{FileWriteRetryAttempts}): {entryKey} - retrying in {FileWriteRetryDelayMs * attempt}ms..."));
                await Task.Delay(FileWriteRetryDelayMs * attempt, cancellationToken);
            }
        }
    }

    /// <summary>
    ///     True only for transient file-locking failures (another process holds the
    ///     file): Win32 ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION, surfaced as
    ///     IOException HResults. Everything else (disk full, ACL, path too long)
    ///     is deterministic and must fail fast (UPD-21).
    /// </summary>
    private static bool IsFileLockError(IOException ex)
    {
        return ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);
    }

    /// <summary>
    ///     Throws an <see cref="IOException" /> with real numbers when the drive
    ///     holding <paramref name="directory" /> cannot fit
    ///     <paramref name="bytesNeeded" /> plus a safety reserve (UPD-21: fail fast
    ///     on disk-full instead of retrying every file as "locked").
    /// </summary>
    private static void ThrowIfInsufficientSpace(string directory, long bytesNeeded, string entryKey)
    {
        if (bytesNeeded <= 0)
            return; // Unknown size — the write itself will report ENOSPC fail-fast.

        const long reserveBytes = 64L * 1024 * 1024;
        if (!TryGetAvailableFreeSpace(directory, out var availableFreeSpace, out var volumeName))
            return; // Volume cannot be probed — the write itself is authoritative.

        if (availableFreeSpace < bytesNeeded + reserveBytes)
        {
            throw new IOException(
                $"Insufficient disk space to extract '{entryKey}': need " +
                $"{DownloadService.FormatBytes(bytesNeeded + reserveBytes)}, only " +
                $"{DownloadService.FormatBytes(availableFreeSpace)} free on {volumeName}.");
        }
    }

    /// <summary>
    ///     Returns the free space of the volume that holds <paramref name="directory" />.
    ///     Returns <c>false</c> when the volume cannot be probed: <see cref="DriveInfo" />
    ///     only accepts local volume roots and throws <see cref="ArgumentException" /> for
    ///     a UNC share root ("\\server\share"), which aborted every update installed from
    ///     a NAS share (bugs #69877-#69880). An unprobeable volume is not an error — the
    ///     write itself reports a real ENOSPC — so callers skip the advisory pre-check.
    /// </summary>
    private static bool TryGetAvailableFreeSpace(string directory, out long availableFreeSpace,
        out string volumeName)
    {
        availableFreeSpace = 0;
        volumeName = string.Empty;

        string? root;
        try
        {
            root = Path.GetPathRoot(Path.GetFullPath(directory));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                       or UnauthorizedAccessException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            return false;

        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady)
                return false;

            availableFreeSpace = drive.AvailableFreeSpace;
            volumeName = drive.Name;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}