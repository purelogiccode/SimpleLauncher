using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Archives.Tar;
using SharpCompress.Common;
using SharpCompress.Compressors.Xz;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CleanAndDeleteFiles;
using FileLock = SimpleLauncher.Core.Services.CheckForFileLock.CheckForFileLockService;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Core.Services.ExtractFiles;

/// <summary>
///     Extracts compressed game archives (7z, ZIP, RAR) to temporary or permanent locations,
///     with support for path traversal protection, disk space checks, and a 7-Zip fallback.
/// </summary>
public class ExtractionService : IExtractionService
{
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBoxLibrary;
    private readonly IExternalLinkService _externalLinks;
    private readonly string _tempFolder = Path.Combine(Path.GetTempPath(), "SimpleLauncher");

    /// <summary>
    ///     Initializes a new instance of <see cref="ExtractionService" />.
    /// </summary>
    /// <param name="messageBoxLibrary">Service for displaying user-facing message boxes.</param>
    /// <param name="logger">Error logging service.</param>
    /// <param name="externalLinks">Optional external-link adapter used to open the temporary folder.</param>
    public ExtractionService(IUserDialogService messageBoxLibrary, ILogger logger,
        IExternalLinkService? externalLinks = null)
    {
        _messageBoxLibrary = messageBoxLibrary;
        _logger = logger;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
    }

    /// <summary>
    ///     Extracts an archive to a temporary folder and returns the path of a suitable game file within it, if one is found.
    /// </summary>
    /// <param name="archivePath">The full path to the archive file.</param>
    /// <param name="fileFormatsToLaunch">The list of file formats to look for after extraction.</param>
    /// <param name="cancellationToken">Token to cancel extraction and clean up temporary staging.</param>
    /// <returns>
    ///     A tuple containing the path of the game file to launch and the temporary extraction directory, or null values
    ///     on failure.
    /// </returns>
    public async Task<(string? gameFilePath, string? tempDirectoryPath)> ExtractToTempAndGetLaunchFileAsync(
        string archivePath, IList<string> fileFormatsToLaunch, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pathToExtractionDirectory = await ExtractToTempAsync(archivePath, cancellationToken);

        if (string.IsNullOrEmpty(pathToExtractionDirectory) || !Directory.Exists(pathToExtractionDirectory))
        {
            _logger.Debug(
                $"[ExtractionService] Extraction failed for {archivePath}. No temp directory created or invalid path returned.");
            return (null, null);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extractedFileToLaunch = await ValidateAndFindGameFileAsync(pathToExtractionDirectory,
                fileFormatsToLaunch, cancellationToken);
            if (!string.IsNullOrEmpty(extractedFileToLaunch)) return (extractedFileToLaunch, pathToExtractionDirectory);

            _logger.Debug(
                $"[ExtractionService] No suitable game file found in extracted directory {pathToExtractionDirectory}.");
            return (null, pathToExtractionDirectory);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanTempFolder.CleanupTempDirectoryAsync(pathToExtractionDirectory);
            throw;
        }
    }

    /// <summary>
    ///     Extracts an archive to the specified destination folder with retry logic for file locks,
    ///     disk space validation, and path traversal protection.
    /// </summary>
    /// <param name="archivePath">The full path to the archive file.</param>
    /// <param name="destinationFolder">The target folder for extraction.</param>
    /// <param name="cancellationToken">Token to cancel extraction and remove files written by this run.</param>
    /// <returns>True if extraction succeeded; otherwise false.</returns>
    public async Task<bool> ExtractToFolderAsync(string archivePath, string destinationFolder,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath) || new FileInfo(archivePath).Length == 0)
        {
            // Notify developer
            const string contextMessage = "File path is invalid.";
            // Expected user condition (missing/empty download): Information, not a bug.
            _logger.Information(contextMessage);

            // Notify user
            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("Downloadedfileismissing", "Error", additionalMessageKeys: ["oneDriveIssue"]));

            return false;
        }

        // Resolve the destination folder using PathHelper
        var resolvedDestinationFolder = PathHelper.ResolveRelativeToAppDirectory(destinationFolder);

        if (string.IsNullOrEmpty(resolvedDestinationFolder))
        {
            // Notify developer
            const string contextMessage = "Destination folder path resolution failed.";
            // Expected user condition (invalid configured path): Information, not a bug.
            _logger.Information(contextMessage);

            // Notify user
            await _messageBoxLibrary.ExtractionFailedAsync();

            return false;
        }

        // Add a retry loop to handle transient file locks (e.g., from antivirus)
        const int maxRetries = 10;
        const int retryDelayMs = 1000;
        for (var i = 0; i < maxRetries; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!FileLock.IsFileLocked(archivePath)) break; // File is not locked, proceed

            if (i == maxRetries - 1)
            {
                // Last attempt failed
                // Notify developer
                var contextMessage =
                    $"The downloaded file appears to be locked after {maxRetries} retries: {archivePath}";
                // Expected user-environment condition (antivirus/OneDrive lock): Information.
                _logger.Information(contextMessage);

                // Notify user, passing the directory of the locked archive
                await _messageBoxLibrary.ExtractionFileLockedAsync(_externalLinks, Path.GetDirectoryName(archivePath),
                    _logger);

                return false;
            }

            await Task.Delay(retryDelayMs, cancellationToken); // Wait before retrying
        }

        var extension = Path.GetExtension(archivePath).ToLowerInvariant();
        if (!IsSupportedArchivePath(archivePath))
        {
            // Notify developer
            // Expected user-error condition (unsupported input): per repo policy it must not be
            // reported as a bug, so log it at Information, below the bug-report sink threshold
            // (bug #67537 reported this as a Warning).
            var contextMessage =
                $"Only 7z, ZIP, RAR, tar.gz, tgz, tar.xz, and txz files are supported by this extraction method.\n" +
                $"File type: {extension}";
            _logger.Information(contextMessage);

            // Notify user
            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("Theselectedfilecannotbe"), UserDialogText.Localized("Toextractafileitneedstobe"), UserDialogText.Localized("PleasefixthatintheEditwindow")], UserDialogText.Localized("Warning"), MessageBoxButton.Ok, MessageBoxImage.Warning));

            return false;
        }

        // Tracks only files written by this extraction run so failure cleanup
        // never deletes pre-existing user files (CORE-01).
        var extractedFiles = new List<string>();

        // Set when one of this method's own guards (disk space / disk-space check)
        // aborts the run: the 7za fallback performs no such check, so it must not
        // run after a guard failure and bypass the guard (CORE-13).
        var guardFailure = false;
        // Set when a guard already logged at Information and showed its own dialog:
        // the outer catch must not log it as Error or show a second generic dialog.
        var expectedEnvironmentFailure = false;
        var failureDialogShown = false;

        try
        {
            try
            {
                // Use the resolved destination folder for creation
                Directory.CreateDirectory(resolvedDestinationFolder);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
            {
                // The app is running from a protected folder (Program Files, a read-only
                // volume, an ACL-restricted portable folder). This is an environment/user
                // condition, never a bug: Information keeps it out of the bug-report API.
                _logger.Information(ex,
                    "Cannot create extraction directory '{DestinationFolder}': the folder is not writable. " +
                    "The application appears to be installed in a protected location.",
                    resolvedDestinationFolder);

                // Only blame the application folder when the destination is inside it.
                // A protected ROM/download destination needs its own permission fix.
                var appOwnedDestination = PathHelper.IsPathContainedInBaseFolder(
                    resolvedDestinationFolder, AppDomain.CurrentDomain.BaseDirectory);
                if (appOwnedDestination)
                    await _messageBoxLibrary.ShowAsync(UserDialogRequest.Warning("ItlookslikeSimpleLauncherisinstalled", "Warning", additionalMessageKeys: ["Itneedswriteaccesstoitsfolder", "Pleasemovetheapplicationfolder", "Ifpossiblerunitwithadministrative"]));
                else
                    await _messageBoxLibrary.ExtractionFailedAsync();

                return false;
            }
            catch (IOException ex)
            {
                // Invalid/blocked path, a file in the way, or a transient I/O condition.
                // Expected enough to stay out of the bug-report API.
                _logger.Information(ex,
                    "Cannot create extraction directory '{DestinationFolder}' because of an I/O error",
                    resolvedDestinationFolder);

                // Do not continue when the destination cannot be created (CORE-01).
                await _messageBoxLibrary.ExtractionFailedAsync();

                return false;
            }
            catch (Exception ex)
            {
                // Unexpected failure (for example a malformed path that is not an I/O error).
                _logger.Error(ex, "Failed to create directory: {DestinationFolder}", resolvedDestinationFolder);

                // Do not continue when the destination cannot be created (CORE-01).
                await _messageBoxLibrary.ExtractionFailedAsync();

                return false;
            }

            // Create a tracking file in the resolved destination folder
            var extractionTrackingFile = Path.Combine(resolvedDestinationFolder, ".extraction_in_progress");
            try
            {
                await File.WriteAllTextAsync(extractionTrackingFile,
                    DateTime.Now.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                // Expected environment condition (protected/read-only destination): do not
                // let the outer catch misclassify this permission error as a file lock.
                _logger.Information(ex,
                    "Cannot write the extraction tracking file in '{DestinationFolder}': the folder is not writable.",
                    resolvedDestinationFolder);
                await _messageBoxLibrary.ExtractionFailedAsync();
                return false;
            }

            await Task.Run(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var openedArchive = OpenArchive(archivePath, _logger);
                var archive = openedArchive.Archive;
                var entries = archive.Entries.ToList();

                if (entries.Count == 0) throw new InvalidDataException("The archive file contains no entries.");

                var estimatedSize = (long)(entries.Where(static e => !e.IsDirectory).Sum(static e => e.Size) * 1.2);

                // Check disk space using the resolved destination folder. UNC roots
                // (\\server\share) cannot be represented by DriveInfo — the constructor
                // throws and would abort a valid extraction — so the advisory pre-check
                // is skipped for network destinations.
                var rootPath = Path.GetPathRoot(resolvedDestinationFolder);
                var isUncDestination = !string.IsNullOrEmpty(rootPath) &&
                                       rootPath.StartsWith(@"\\", StringComparison.Ordinal);
                if (!string.IsNullOrEmpty(rootPath) && !isUncDestination)
                {
                    try
                    {
                        var drive = PathHelper.GetDriveInfoForPath(resolvedDestinationFolder);
                        if (drive is { IsReady: true } && drive.AvailableFreeSpace < estimatedSize)
                        {
                            // Notify developer
                            var contextMessage =
                                $"Not enough disk space for extraction. Required: {estimatedSize / (1024 * 1024)} MB, Available: {drive.AvailableFreeSpace / (1024 * 1024)} MB";
                            // Expected environment condition (full disk): Information, not a bug.
                            _logger.Information(contextMessage);

                            // Notify user
                            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("Notenoughdiskspaceforextraction", "Error"));

                            guardFailure = true;
                            expectedEnvironmentFailure = true;
                            failureDialogShown = true;
                            throw new IOException("Insufficient disk space.");
                        }
                    }
                    catch (ArgumentException ex)
                    {
                        // Notify developer
                        _logger.Information(ex,
                            $"Unable to check disk space for path {resolvedDestinationFolder}: {ex.Message}");

                        // Notify user
                        await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("SimpleLaunchercouldnotcheckdiskspace", "Error"));

                        guardFailure = true;
                        expectedEnvironmentFailure = true;
                        failureDialogShown = true;
                        throw new IOException($"Unable to check disk space for path {resolvedDestinationFolder}", ex);
                    }
                }

                // Path traversal check
                var fullResolvedDestFolder = PathHelper.ResolveRelativeToAppDirectory(resolvedDestinationFolder);
                if (fullResolvedDestFolder != null &&
                    !fullResolvedDestFolder.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                {
                    fullResolvedDestFolder += Path.DirectorySeparatorChar;
                }

                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.Key != null)
                    {
                        // Fail closed: any unresolvable path is treated as dangerous (CORE-02).
                        var entryDestinationPath =
                            GetSafeEntryPath(resolvedDestinationFolder, fullResolvedDestFolder, entry.Key);
                        if (entryDestinationPath == null)
                        {
                            // Notify user
                            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("PathManipulationDetected"), UserDialogText.Localized("ZipSlipExplanation"), UserDialogText.Concat(UserDialogText.Localized("ArchivePathMessage"), UserDialogText.Literal(" " + archivePath)), UserDialogText.Localized("ActionTaken"), UserDialogText.Localized("ReportedToDeveloper")], UserDialogText.Localized("SecurityWarning"), MessageBoxButton.Ok, MessageBoxImage.Warning));
                            throw new SecurityException($"Potentially dangerous zip entry path: {entry.Key}");
                        }
                    }
                }

                // Extract all entries. Solid archives (7z) must be read in a single forward
                // pass: opening entries randomly re-decompresses the solid block from the
                // start for every entry, which turns a 20-second extraction into hours for
                // bundles like RetroArch (19,797 files).
                if (archive.IsSolid)
                {
                    await ExtractSolidEntriesToFolderAsync(archive, resolvedDestinationFolder,
                        fullResolvedDestFolder, extractedFiles, archivePath, cancellationToken);
                }
                else
                {
                    foreach (var entry in entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (entry.IsDirectory) continue;

                        if (entry.Key != null)
                        {
                            // Re-validate per entry: never trust the first pass alone (CORE-02).
                            var destinationPath =
                                GetSafeEntryPath(resolvedDestinationFolder, fullResolvedDestFolder, entry.Key);
                            if (destinationPath == null)
                            {
                                await _messageBoxLibrary.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("PathManipulationDetected"), UserDialogText.Localized("ZipSlipExplanation"), UserDialogText.Concat(UserDialogText.Localized("ArchivePathMessage"), UserDialogText.Literal(" " + archivePath)), UserDialogText.Localized("ActionTaken"), UserDialogText.Localized("ReportedToDeveloper")], UserDialogText.Localized("SecurityWarning"), MessageBoxButton.Ok, MessageBoxImage.Warning));
                                throw new SecurityException($"Potentially dangerous zip entry path: {entry.Key}");
                            }

                            var directory = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                                Directory.CreateDirectory(directory);

                            // Track only files this run CREATED: a pre-existing file may be
                            // overwritten by the extraction, but the failure cleanup below must
                            // never delete it (CORE-01) — a missing config/executable is worse
                            // than a partially updated one.
                            var destinationExistedBefore = File.Exists(destinationPath);

                            await using (var entryStream = await entry.OpenEntryStreamAsync())
                            await using (var fileStream = File.Create(destinationPath))
                            {
                                if (!destinationExistedBefore) extractedFiles.Add(destinationPath);
                                await entryStream.CopyToAsync(fileStream, cancellationToken);
                            }

                            // Preserve file time if available
                            if (entry.LastModifiedTime.HasValue)
                                TryPreserveLastWriteTime(destinationPath, entry.LastModifiedTime.Value);

                            // Tar archives carry Unix permission bits; restore them so extracted
                            // emulator binaries (e.g. Redream's `redream`) stay executable.
                            ApplyTarUnixPermissions(destinationPath, entry);
                        }
                    }
                }
            }, cancellationToken);

            if (File.Exists(extractionTrackingFile)) await DeleteFiles.TryDeleteFileAsync(extractionTrackingFile, _logger);

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanupPartialExtractionAsync(resolvedDestinationFolder, extractedFiles);
            throw;
        }
        catch (Exception ex)
        {
            // For .7z files, try fallback extraction with 7za executable.
            // Never fall back after one of our own guards fired: 7za performs neither the
            // path traversal check nor the disk space check, so it would bypass them (CORE-13).
            // A locked destination file is also not a decompressor failure; retrying with 7za
            // cannot unlock it and would only print a second failure.
            if (string.Equals(extension, ".7z", StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(resolvedDestinationFolder) &&
                ex is not SecurityException &&
                !guardFailure &&
                !IsFileLockedError(ex))
            {
                _logger.Debug(
                    $"[ExtractionService] SharpCompress failed for .7z file, trying 7za fallback: {archivePath}");
                // 7za writes directly into the user destination and does not report which
                // entries it created. Snapshot the existing files first so a failed/cancelled
                // fallback can still remove only the files this run added (CORE-01).
                var filesBefore7Zip = SnapshotDestinationFiles(resolvedDestinationFolder);
                bool fallbackSuccess;
                try
                {
                    fallbackSuccess = await ExtractWith7ZipAsync(archivePath, resolvedDestinationFolder,
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    TrackNewDestinationFiles(resolvedDestinationFolder, filesBefore7Zip, extractedFiles);
                    await CleanupPartialExtractionAsync(resolvedDestinationFolder, extractedFiles);
                    throw;
                }

                if (fallbackSuccess)
                {
                    _logger.Debug($"[ExtractionService] 7za fallback extraction succeeded for: {archivePath}");
                    var extractionTrackingFile = Path.Combine(resolvedDestinationFolder, ".extraction_in_progress");
                    if (File.Exists(extractionTrackingFile))
                        await DeleteFiles.TryDeleteFileAsync(extractionTrackingFile, _logger);

                    return true;
                }

                TrackNewDestinationFiles(resolvedDestinationFolder, filesBefore7Zip, extractedFiles);
                _logger.Debug($"[ExtractionService] 7za fallback extraction also failed for: {archivePath}");
            }

            await CleanupPartialExtractionAsync(resolvedDestinationFolder, extractedFiles);

            // Notify developer
            var exceptionDetails = GetDetailedExceptionInfo(ex);
            if (expectedEnvironmentFailure)
            {
                // Guard already logged at Information and showed its own dialog.
                _logger.Information(ex, "Extraction stopped by an environment guard: {Message}", ex.Message);
                return false;
            }

            if (IsFileLockedError(ex))
            {
                // Expected user-environment condition (an emulator/game is still running and
                // holds a destination DLL/executable open): never a bug report (bug 71156).
                _logger.Information(ex,
                    "Could not extract the archive because a destination file is in use. Close the program using it and try again.\nArchive: {ArchivePath}\n{ExceptionDetails}",
                    archivePath, exceptionDetails);
            }
            else
            {
                _logger.Error(ex, $"Error extracting the file: {archivePath}\n{exceptionDetails}");
            }

            // Notify user
            if (!failureDialogShown)
                await _messageBoxLibrary.ExtractionFailedAsync();

            return false;
        }
    }

    /// <summary>
    ///     Captures the files that already exist in the destination before a 7za fallback run,
    ///     so cancellation/failure cleanup can distinguish files created by this run from
    ///     pre-existing user files (CORE-01).
    /// </summary>
    private HashSet<string> SnapshotDestinationFiles(string destinationFolder)
    {
        var snapshot = new HashSet<string>(ArchivePathComparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists(destinationFolder)) return snapshot;
            foreach (var file in Directory.EnumerateFiles(destinationFolder, "*", SearchOption.AllDirectories))
                snapshot.Add(Path.GetRelativePath(destinationFolder, file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Debug(ex,
                "[ExtractionService] Could not snapshot destination folder before 7za fallback: {Folder}",
                destinationFolder);
        }

        return snapshot;
    }

    /// <summary>
    ///     Adds files that appeared in the destination after the 7za fallback to the current
    ///     run's cleanup list. Pre-existing files are never added.
    /// </summary>
    private void TrackNewDestinationFiles(string destinationFolder, HashSet<string> filesBefore,
        List<string> extractedFiles)
    {
        try
        {
            if (!Directory.Exists(destinationFolder)) return;
            foreach (var file in Directory.EnumerateFiles(destinationFolder, "*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(destinationFolder, file);
                if (!filesBefore.Contains(relativePath) && !extractedFiles.Contains(file, ArchivePathComparer))
                    extractedFiles.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Debug(ex,
                "[ExtractionService] Could not enumerate destination folder after 7za fallback: {Folder}",
                destinationFolder);
        }
    }

    private static StringComparer ArchivePathComparer => ArchivePathComparison == StringComparison.OrdinalIgnoreCase
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    ///     Removes only the files written by the current extraction run plus the tracking
    ///     marker. Never wipes the destination folder: it may contain pre-existing user files
    ///     (CORE-01). The marker is removed last so a failed cleanup stays recognizable.
    /// </summary>
    private async Task CleanupPartialExtractionAsync(string? resolvedDestinationFolder, List<string> extractedFiles)
    {
        if (string.IsNullOrEmpty(resolvedDestinationFolder)) return;

        try
        {
            foreach (var extractedFile in extractedFiles)
            {
                try
                {
                    if (File.Exists(extractedFile))
                        await DeleteFiles.TryDeleteFileAsync(extractedFile, _logger);
                }
                catch (Exception cleanupEx)
                {
                    _logger.Error(cleanupEx, $"Failed to clean up partial extraction file: {extractedFile}");
                }
            }

            var extractionTrackingFile = Path.Combine(resolvedDestinationFolder, ".extraction_in_progress");
            if (File.Exists(extractionTrackingFile))
                await DeleteFiles.TryDeleteFileAsync(extractionTrackingFile, _logger);
        }
        catch (Exception cleanupEx)
        {
            _logger.Error(cleanupEx, $"Failed to clean up partial extraction in: {resolvedDestinationFolder}");
        }
    }

    /// <summary>
    ///     True for transient file-locking failures caused by another process holding a
    ///     destination file open: Win32 ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION as
    ///     IOException HResults, or a denied open/replace. These are expected user-environment
    ///     conditions, not application defects.
    /// </summary>
    private static bool IsFileLockedError(Exception ex)
    {
        return ex is UnauthorizedAccessException ||
               ex is IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) };
    }

    /// <summary>
    ///     Best-effort restoration of an archive entry's last-write time. Timestamp metadata is
    ///     optional: the file can disappear or its parent can become temporarily unavailable
    ///     between the write and this attribute update (antivirus quarantine, removable/network
    ///     destination). That previously aborted the whole extraction with
    ///     <see cref="DirectoryNotFoundException" /> (bug #70890); extraction now continues.
    /// </summary>
    /// <param name="destinationPath">The extracted file.</param>
    /// <param name="lastModifiedTime">The timestamp stored in the archive.</param>
    internal void TryPreserveLastWriteTime(string destinationPath, DateTime lastModifiedTime)
    {
        try
        {
            // A missing file/directory is not an extraction failure: the content was already
            // written successfully, and the next entry creates its own directories.
            if (!File.Exists(destinationPath)) return;
            File.SetLastWriteTime(destinationPath, lastModifiedTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or SecurityException)
        {
            _logger.Debug(ex, "Could not preserve the last-write time for extracted file {File}", destinationPath);
        }
    }

    /// <summary>
    ///     Restores the Unix permission bits stored in a tar entry (tar.gz/tgz emulator
    ///     downloads) so extracted binaries keep their execute bits. No-op on Windows and
    ///     for non-tar archives.
    /// </summary>
    private void ApplyTarUnixPermissions(string destinationPath, IEntry entry)
    {
        if (OperatingSystem.IsWindows() || entry is not TarArchiveEntry tarEntry) return;

        // Keep only the permission bits (rwxrwxrwx); never apply setuid/setgid/sticky.
        var permissions = (UnixFileMode)(tarEntry.Mode & 0x1FF);
        if (permissions == UnixFileMode.None) return;

        try
        {
            File.SetUnixFileMode(destinationPath, permissions);
        }
        catch (Exception ex)
        {
            _logger.Debug(
                $"[ExtractionService] Could not restore Unix permissions on {destinationPath}: {ex.Message}");
        }
    }

    /// <summary>
    ///     Extracts a solid archive in a single forward pass. Random access into a solid
    ///     archive re-decompresses the block from the start for every entry (O(n²)), so the
    ///     reader API is the only practical way to install bundles such as the 19,797-file
    ///     RetroArch package. Path traversal is validated per entry before each write.
    /// </summary>
    private async Task ExtractSolidEntriesToFolderAsync(
        IArchive archive,
        string resolvedDestinationFolder,
        string? fullResolvedDestFolder,
        List<string> extractedFiles,
        string archivePath,
        CancellationToken cancellationToken)
    {
        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = reader.Entry;
            if (entry.IsDirectory) continue;
            if (entry.Key == null) continue;

            var destinationPath = GetSafeEntryPath(resolvedDestinationFolder, fullResolvedDestFolder, entry.Key);
            if (destinationPath == null)
            {
                await _messageBoxLibrary.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("PathManipulationDetected"), UserDialogText.Localized("ZipSlipExplanation"), UserDialogText.Concat(UserDialogText.Localized("ArchivePathMessage"), UserDialogText.Literal(" " + archivePath)), UserDialogText.Localized("ActionTaken"), UserDialogText.Localized("ReportedToDeveloper")], UserDialogText.Localized("SecurityWarning"), MessageBoxButton.Ok, MessageBoxImage.Warning));
                throw new SecurityException($"Potentially dangerous zip entry path: {entry.Key}");
            }

            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            // Track only files this run CREATED: a pre-existing file may be overwritten
            // by the extraction, but the failure cleanup must never delete it (CORE-01).
            var destinationExistedBefore = File.Exists(destinationPath);

            await using (var entryStream = reader.OpenEntryStream())
            await using (var fileStream = File.Create(destinationPath))
            {
                // Track the file as soon as it exists on disk: if the copy fails
                // halfway the partial file must still be cleaned up.
                if (!destinationExistedBefore) extractedFiles.Add(destinationPath);
                await entryStream.CopyToAsync(fileStream, cancellationToken);
            }

            // Preserve file time if available
            if (entry.LastModifiedTime.HasValue)
                TryPreserveLastWriteTime(destinationPath, entry.LastModifiedTime.Value);

            ApplyTarUnixPermissions(destinationPath, entry);
        }
    }

    private async Task<string?> ExtractToTempAsync(string archivePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
        {
            // Expected user condition (missing/unsupported archive input): Information
            // keeps it out of the bug-report service.
            const string contextMessage = "Archive path cannot be null, empty, or file not found.";
            _logger.Information(contextMessage);

            // Notify user
            await _messageBoxLibrary.ExtractionFailedAsync();

            return null;
        }

        var extension = Path.GetExtension(archivePath).ToLowerInvariant();
        if (!IsSupportedArchivePath(archivePath))
        {
            // Expected user-error condition (unsupported input): log at Information so it is
            // never picked up by the bug-report service (bug #67537); the user already gets
            // a message box explaining the supported formats.
            _logger.Information(
                $"Only 7z, ZIP, RAR, tar.gz, tgz, tar.xz, and txz files are supported by this extraction method. File type: {extension}");

            // Notify user
            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("Theselectedfilecannotbe"), UserDialogText.Localized("Toextractafileitneedstobe"), UserDialogText.Localized("PleasefixthatintheEditwindow")], UserDialogText.Localized("Warning"), MessageBoxButton.Ok, MessageBoxImage.Warning));

            return null;
        }

        string? tempDirectory = null;

        try
        {
            if (string.IsNullOrEmpty(_tempFolder))
            {
                // Expected environment condition (temp folder unavailable): Information.
                const string contextMessage = "Temp folder resolution failed.";
                _logger.Information(contextMessage);

                // Notify user
                await _messageBoxLibrary.ExtractionFailedAsync();

                return null;
            }

            var randomName = Path.GetRandomFileName();
            if (randomName.Contains("..", StringComparison.Ordinal) || randomName.Contains('/') ||
                randomName.Contains('\\'))
            {
                randomName = Guid.NewGuid().ToString("N");
            }

            tempDirectory = Path.Combine(_tempFolder, randomName);
            Directory.CreateDirectory(tempDirectory);

            await Task.Run(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var openedArchive = OpenArchive(archivePath, _logger);
                var archive = openedArchive.Archive;

                // First, validate for path traversal before extracting
                var fullTempDir = Path.GetFullPath(tempDirectory);
                if (!fullTempDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                    fullTempDir += Path.DirectorySeparatorChar;

                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.IsDirectory) continue;

                    if (entry.Key != null)
                    {
                        var fullDestPath = Path.GetFullPath(
                            Path.Combine(fullTempDir, NormalizeArchiveEntryName(entry.Key)));
                        if (!fullDestPath.StartsWith(fullTempDir, ArchivePathComparison))
                        {
                            throw new SecurityException(
                                $"Potential path traversal detected in archive entry: {entry.Key}");
                        }
                    }
                }

                // If validation passes, extract the archive. Solid archives are read in a
                // single forward pass (random access re-decompresses the solid block per entry).
                if (archive.IsSolid)
                {
                    using var reader = archive.ExtractAllEntries();
                    while (reader.MoveToNextEntry())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var entry = reader.Entry;
                        if (entry.IsDirectory) continue;
                        if (entry.Key == null) continue;

                        var fullDestPath = Path.GetFullPath(
                            Path.Combine(fullTempDir, NormalizeArchiveEntryName(entry.Key)));
                        if (!fullDestPath.StartsWith(fullTempDir, ArchivePathComparison))
                        {
                            throw new SecurityException(
                                $"Potential path traversal detected in archive entry: {entry.Key}");
                        }

                        var destinationPath = Path.Combine(tempDirectory, NormalizeArchiveEntryName(entry.Key));
                        var directory = Path.GetDirectoryName(destinationPath);
                        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                            Directory.CreateDirectory(directory);

                        await using (var entryStream = reader.OpenEntryStream())
                        await using (var fileStream = File.Create(destinationPath))
                        {
                            await entryStream.CopyToAsync(fileStream, cancellationToken);
                        }

                        // Preserve file time if available
                        if (entry.LastModifiedTime.HasValue)
                            TryPreserveLastWriteTime(destinationPath, entry.LastModifiedTime.Value);
                    }
                }
                else
                {
                    foreach (var entry in archive.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (entry.IsDirectory) continue;

                        if (entry.Key != null)
                        {
                            var destinationPath = Path.Combine(tempDirectory, NormalizeArchiveEntryName(entry.Key));
                            var directory = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                                Directory.CreateDirectory(directory);

                            await using (var entryStream = entry.OpenEntryStream())
                            await using (var fileStream = File.Create(destinationPath))
                            {
                                await entryStream.CopyToAsync(fileStream, cancellationToken);
                            }

                            // Preserve file time if available
                            if (entry.LastModifiedTime.HasValue)
                                TryPreserveLastWriteTime(destinationPath, entry.LastModifiedTime.Value);
                        }
                    }
                }
            }, cancellationToken);

            return tempDirectory;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanTempFolder.CleanupTempDirectoryAsync(tempDirectory);
            throw;
        }
        catch (Exception ex)
        {
            // For .7z files, try fallback extraction with 7za executable.
            // A path traversal rejection must not fall through to 7za: it performs no
            // such check, so the archive would be extracted anyway (CORE-13).
            if (string.Equals(extension, ".7z", StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(tempDirectory) &&
                ex is not SecurityException)
            {
                _logger.Debug(
                    $"[ExtractionService] SharpCompress failed for .7z file, trying 7za fallback: {archivePath}");
                bool fallbackSuccess;
                try
                {
                    fallbackSuccess = await ExtractWith7ZipAsync(archivePath, tempDirectory, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await CleanTempFolder.CleanupTempDirectoryAsync(tempDirectory);
                    throw;
                }

                if (fallbackSuccess)
                {
                    _logger.Debug($"[ExtractionService] 7za fallback extraction succeeded for: {archivePath}");
                    return tempDirectory;
                }

                _logger.Debug($"[ExtractionService] 7za fallback extraction also failed for: {archivePath}");
            }

            await CleanTempFolder.CleanupTempDirectoryAsync(tempDirectory);

            // Notify developer
            const string contextMessage =
                "Extraction of the compressed file failed. The file may be corrupted or a security issue was detected.";
            _logger.Error(ex, contextMessage);

            // Notify user
            await _messageBoxLibrary.ExtractionFailedAsync();

            return null;
        }
    }

    internal static string GetSevenZipExecutableName(Architecture architecture, bool isWindows)
    {
        if (isWindows)
            return architecture == Architecture.Arm64 ? "7za_arm64.exe" : "7za.exe";

        return architecture == Architecture.Arm64 ? "7zz_arm64" : "7zz";
    }

    /// <summary>
    ///     Returns true when the path carries an archive extension this service can extract
    ///     (7z, ZIP, RAR, tar.gz/tgz, tar.xz/txz). Everything else — e.g. a Linux .AppImage
    ///     emulator download — must not be routed through the extraction methods (bug #67537).
    ///     The compressed Tar formats are required because the Linux Easy Mode manifest ships
    ///     emulators in those formats (e.g. Redream as .tar.gz, DOSBox Staging as .tar.xz).
    /// </summary>
    internal static bool IsSupportedArchivePath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".7z", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".rar", StringComparison.OrdinalIgnoreCase) ||
               IsTarGzArchivePath(path) ||
               IsTarXzArchivePath(path);
    }

    /// <summary>
    ///     Returns true for the compressed Tar formats (.tar.gz/.tgz) that
    ///     <see cref="ArchiveFactory" /> cannot open from a path directly.
    /// </summary>
    internal static bool IsTarGzArchivePath(string path)
    {
        return path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Returns true for the XZ-compressed Tar formats (.tar.xz/.txz) that
    ///     <see cref="ArchiveFactory" /> cannot open from a path directly.
    /// </summary>
    internal static bool IsTarXzArchivePath(string path)
    {
        return path.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".txz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Opens an archive for reading. SharpCompress's ArchiveFactory cannot open a
    ///     .tar.gz/.tgz/.tar.xz/.txz from its path (it detects the compression container but
    ///     not the nested Tar), so the compressed layer is decompressed to a seekable
    ///     temporary file first; the returned handle deletes that file when disposed.
    /// </summary>
    private static ArchiveHandle OpenArchive(string archivePath, ILogger logger)
    {
        if (IsTarGzArchivePath(archivePath))
        {
            return OpenCompressedTarArchive(archivePath,
                static input => new GZipStream(input, CompressionMode.Decompress), logger);
        }

        if (IsTarXzArchivePath(archivePath))
        {
            return OpenCompressedTarArchive(archivePath, static input => new XZStream(input), logger);
        }

        return new ArchiveHandle(ArchiveFactory.Open(archivePath), null, logger);
    }

    private static ArchiveHandle OpenCompressedTarArchive(string archivePath, Func<Stream, Stream> decompressor,
        ILogger logger)
    {
        var temporaryTarPath = Path.Combine(Path.GetTempPath(), $"sl-tar-{Guid.NewGuid():N}.tar");
        try
        {
            using (var inputStream = File.OpenRead(archivePath))
            using (var decompressedStream = decompressor(inputStream))
            using (var outputStream = File.Create(temporaryTarPath))
            {
                decompressedStream.CopyTo(outputStream);
            }

            return new ArchiveHandle(TarArchive.Open(temporaryTarPath), temporaryTarPath, logger);
        }
        catch
        {
            DeleteTemporaryTarFile(temporaryTarPath, logger);
            throw;
        }
    }

    private static void DeleteTemporaryTarFile(string temporaryTarPath, ILogger logger)
    {
        try
        {
            if (File.Exists(temporaryTarPath)) File.Delete(temporaryTarPath);
        }
        catch (Exception ex)
        {
            logger.Debug($"[ExtractionService] Could not delete temporary tar file {temporaryTarPath}: {ex.Message}");
        }
    }

    /// <summary>
    ///     Wraps an open <see cref="IArchive" /> together with the temporary decompressed tar
    ///     file (if any) created for .tar.gz/.tgz archives, deleting it on dispose.
    /// </summary>
    private sealed class ArchiveHandle(IArchive archive, string? temporaryTarPath, ILogger logger) : IDisposable
    {
        private readonly string? _temporaryTarPath = temporaryTarPath;
        public IArchive Archive { get; } = archive;

        public void Dispose()
        {
            Archive.Dispose();

            if (_temporaryTarPath != null) DeleteTemporaryTarFile(_temporaryTarPath, logger);
        }
    }

    /// <summary>
    ///     Archive entry names authored on Windows use backslashes ("DIR\FILE.BIN"); on Unix
    ///     they are ordinary characters, so the entry would extract as a single flat file with
    ///     a literal backslash in its name. Normalize to the platform separator before
    ///     combining or validating destinations (LB-16).
    /// </summary>
    internal static string NormalizeArchiveEntryName(string entryKey)
    {
        return entryKey.Contains('\\') ? entryKey.Replace('\\', Path.DirectorySeparatorChar) : entryKey;
    }

    private static StringComparison ArchivePathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    ///     Adds the execute bits to a file on Unix (best effort): git stores the bundled 7zz
    ///     as 100644 and only release packaging restores it, so Debug/dotnet-run builds would
    ///     fail with EACCES — swallowed at Debug level, leaving only a generic extraction
    ///     error (LB-15). Public so the Easy Mode install flow can also fix the execute bits
    ///     of an emulator binary extracted from an archive that does not carry Unix modes
    ///     (zip), which would otherwise fail to launch with EACCES (LB-18 family).
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    public static void EnsureExecuteBits(string exePath)
    {
        const UnixFileMode executeBits =
            UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        var mode = File.GetUnixFileMode(exePath);
        if ((mode & executeBits) != executeBits)
            File.SetUnixFileMode(exePath, mode | executeBits);
    }

    [UnsupportedOSPlatform("windows")]
    private void TryMakeExecutable(string exePath)
    {
        try
        {
            EnsureExecuteBits(exePath);
        }
        catch (Exception ex)
        {
            _logger.Debug($"[ExtractionService] Could not set the execute bit on {exePath}: {ex.Message}");
        }
    }

    private async Task<bool> ExtractWith7ZipAsync(string archivePath, string destinationFolder,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var exeName = GetSevenZipExecutableName(RuntimeInformation.ProcessArchitecture, OperatingSystem.IsWindows());
        var exePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "SevenZip", exeName);

        if (!File.Exists(exePath))
        {
            _logger.Debug($"[ExtractionService] 7-Zip executable not found at: {exePath}");
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            TryMakeExecutable(exePath);
        }

        try
        {
            Directory.CreateDirectory(destinationFolder);

            // ArgumentList (not a concatenated string): a Linux file name can legally
            // contain '"', which would otherwise split into attacker-chosen arguments.
            var processStartInfo = new ProcessStartInfo
            {
                FileName = exePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            processStartInfo.ArgumentList.Add("x");
            processStartInfo.ArgumentList.Add($"-o{destinationFolder}");
            processStartInfo.ArgumentList.Add("-y");
            processStartInfo.ArgumentList.Add(archivePath);

            using var process = new Process();
            process.StartInfo = processStartInfo;

            var outputBuilder = new StringBuilder();
            var errorBuilder = new StringBuilder();

            // WaitForExitAsync does not guarantee the asynchronous output pumps have
            // delivered their final null callback, and StringBuilder is not thread-safe.
            // Signal completion per stream so the builders are only read after the pumps
            // are done (CORE-EXTRACT-OUTPUT).
            var outputCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var errorCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    outputCompleted.TrySetResult();
                    return;
                }

                if (e.Data.Length != 0) outputBuilder.AppendLine(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    errorCompleted.TrySetResult();
                    return;
                }

                if (e.Data.Length != 0) errorBuilder.AppendLine(e.Data);
            };

            _logger.Debug($"[ExtractionService] Running 7za fallback for: {archivePath}");
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(30));
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                var canceledByCaller = cancellationToken.IsCancellationRequested;
                if (!canceledByCaller)
                    _logger.Debug("[ExtractionService] 7za extraction timed out after 30 minutes");
                try
                {
                    process.Kill();
                }
                catch (Exception ex)
                {
                    _logger.Debug($"[ExtractionService] process.Kill() failed: {ex.Message}");
                }

                if (canceledByCaller) cancellationToken.ThrowIfCancellationRequested();
                return false;
            }

            if (process.ExitCode == 0)
            {
                _logger.Debug($"[ExtractionService] 7za extraction succeeded for: {archivePath}");
                return true;
            }

            // Give the output pumps a moment to deliver their final callbacks. A stuck
            // descendant can keep a pipe open, so never block indefinitely just to log.
            string errorText;
            string outputText;
            try
            {
                await Task.WhenAll(outputCompleted.Task, errorCompleted.Task)
                    .WaitAsync(TimeSpan.FromSeconds(2));
                errorText = errorBuilder.ToString();
                outputText = outputBuilder.ToString();
            }
            catch (TimeoutException)
            {
                // Do not read the builders while the pumps may still be appending.
                errorText = "(timed out collecting output)";
                outputText = "(timed out collecting output)";
            }

            _logger.Debug(
                $"[ExtractionService] 7za extraction failed. ExitCode: {process.ExitCode}. Error: {errorText} Output: {outputText}");
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[ExtractionService] 7za extraction exception: {ex.Message}");
            _logger.Error(ex, $"Error extracting with 7za: {archivePath}");
            return false;
        }
    }

    /// <summary>
    ///     Resolves an archive entry to a destination path contained in the destination folder.
    ///     Returns null when the entry is missing, unresolvable, or escapes the folder (fail closed).
    /// </summary>
    private static string? GetSafeEntryPath(string resolvedDestinationFolder, string? fullResolvedDestFolder,
        string entryKey)
    {
        if (string.IsNullOrEmpty(entryKey) || fullResolvedDestFolder == null)
            return null;

        string entryDestinationPath;
        try
        {
            entryDestinationPath = Path.GetFullPath(
                Path.Combine(resolvedDestinationFolder, NormalizeArchiveEntryName(entryKey)));
        }
        catch
        {
            return null;
        }

        var fullDestPath = PathHelper.ResolveRelativeToAppDirectory(entryDestinationPath);
        if (fullDestPath == null)
            return null;

        if (!fullDestPath.StartsWith(fullResolvedDestFolder, ArchivePathComparison))
            return null;

        return entryDestinationPath;
    }

    private static string GetDetailedExceptionInfo(Exception ex)
    {
        var sb = new StringBuilder();

        var currentEx = ex;
        var level = 0;

        while (currentEx != null)
        {
            // Corrected the ambiguous invocation by using FormattableString.Invariant
            sb.AppendLine(
                FormattableString.Invariant($"[Level {level}] {currentEx.GetType().Name}: {currentEx.Message}"));
            level++;
            currentEx = currentEx.InnerException;
        }

        return sb.ToString();
    }

    private async Task<string?> ValidateAndFindGameFileAsync(string tempExtractLocation,
        IList<string> fileFormatsToLaunch, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _logger.Debug($"[ValidateAndFindGameFileAsync] Validating extracted path: {tempExtractLocation}");
        if (string.IsNullOrEmpty(tempExtractLocation) || !Directory.Exists(tempExtractLocation))
        {
            // Expected user condition (missing/invalid extracted folder): Information.
            var contextMessage = $"Extracted path is invalid: {tempExtractLocation}";
            _logger.Information(contextMessage);
            _logger.Debug($"[ValidateAndFindGameFileAsync] Error: {contextMessage}");

            // Notify user
            await _messageBoxLibrary.ExtractionFailedAsync();

            return null;
        }

        string? foundFile = null;

        // First, try to find a file matching the specified formats, if any are provided.
        if (fileFormatsToLaunch is { Count: > 0 })
        {
            _logger.Debug(
                $"[ValidateAndFindGameFileAsync] Searching for formats: {string.Join(", ", fileFormatsToLaunch)} in {tempExtractLocation}");
            foreach (var formatToLaunch in fileFormatsToLaunch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var searchPattern = $"*{formatToLaunch}";
                    if (!formatToLaunch.StartsWith('.')) searchPattern = $"*.{formatToLaunch}";

                    // MatchCasing.CaseInsensitive: Windows-authored scene archives routinely use
                    // upper-case names (GAME.EXE, DISC.CUE), which a case-sensitive "*.cue" glob
                    // would miss on Linux. AttributesToSkip.None keeps hidden/system entries
                    // discoverable like the old SearchOption.AllDirectories overload did.
                    var files = Directory.EnumerateFiles(tempExtractLocation, searchPattern, new EnumerationOptions
                    {
                        MatchCasing = MatchCasing.CaseInsensitive,
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.None
                    }).ToList();
                    if (files.Count > 0)
                    {
                        foundFile = files[0]; // Take the first match
                        _logger.Debug(
                            $"[ValidateAndFindGameFileAsync] Found file matching format '{formatToLaunch}': {foundFile}");
                        return foundFile;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex,
                        $"Error searching for file format '{formatToLaunch}' in '{tempExtractLocation}'.");
                    _logger.Debug(
                        $"[ValidateAndFindGameFileAsync] Exception searching for {formatToLaunch}: {ex.Message}");
                    // Continue to next format or fallback if this one fails
                }
            }
        }
        else
        {
            _logger.Debug(
                $"[ValidateAndFindGameFileAsync] fileFormatsToLaunch is null or empty. Attempting to find any file in {tempExtractLocation}.");
        }

        // If no specific format was found, or no formats were specified, try to find any file.
        if (string.IsNullOrEmpty(foundFile))
        {
            try
            {
                var allFiles = Directory.EnumerateFiles(tempExtractLocation, "*", SearchOption.AllDirectories)
                    .OrderBy(static f => f, StringComparer.Ordinal).ToList();
                if (allFiles.Count > 0)
                {
                    foundFile = allFiles.First();
                    _logger.Debug(
                        $"[ValidateAndFindGameFileAsync] No specific format found/specified, picked first file: {foundFile}");
                    return foundFile;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, $"Error enumerating all files in {tempExtractLocation} as a fallback.");
                _logger.Debug($"[ValidateAndFindGameFileAsync] Error enumerating all files: {ex.Message}");
            }
        }

        // If still no file found after all attempts
        const string notFoundContext =
            "Could not find a file with any of the specified extensions (or any file at all) after extraction.";
        // Expected user-input condition (archive has no launchable file): Information keeps
        // it out of the bug-report service while still showing the dedicated guidance dialog.
        _logger.Information(new FileNotFoundException(notFoundContext), notFoundContext);
        _logger.Debug($"[ValidateAndFindGameFileAsync] Error: {notFoundContext}");

        await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"])); // This message is now more general.

        return null;
    }
}
