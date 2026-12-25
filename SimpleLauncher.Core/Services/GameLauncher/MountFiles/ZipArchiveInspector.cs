using SharpCompress.Archives;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Core.Services.GameLauncher.MountFiles;

/// <summary>
///     Archive inspection, path-traversal validation, extraction, and mounted-tree lookup
///     helpers for ZIP/7Z/RAR game archives. Separated from <see cref="MountZipFiles" /> so
///     archive format handling stays independent from SimpleZipDrive process orchestration.
/// </summary>
internal sealed class ZipArchiveInspector
{
    private readonly ILogger _logger;
    private readonly IPlatformCapabilities _platformCapabilities;

    /// <summary>Initializes a new instance of the <see cref="ZipArchiveInspector" /> class.</summary>
    /// <param name="logger">The logger used for archive diagnostics.</param>
    /// <param name="platformCapabilities">Host platform capabilities for path case-sensitivity.</param>
    internal ZipArchiveInspector(ILogger logger, IPlatformCapabilities platformCapabilities)
    {
        _logger = logger;
        _platformCapabilities = platformCapabilities;
    }

    /// <summary>
    ///     Platform-neutral root used by the path-traversal simulation. A Windows-only root
    ///     (e.g. "D:\MOCKROOT") is a relative path on Unix, where Path.GetFullPath prefixes the
    ///     current directory instead, making every archive entry look like an escape (LB-01).
    /// </summary>
    private static readonly string SimulatedExtractionRoot =
        Path.Combine(Path.GetTempPath(), "SimpleLauncher", "SimulatedExtractionRoot");

    internal void ValidateZipForPathTraversal(string archivePath)
    {
        if (!File.Exists(archivePath))
        {
            _logger.Debug($"[MountZipFiles] Compressed file not found: {archivePath}");
            throw new FileNotFoundException($"Compressed file not found: {archivePath}", archivePath);
        }

        try
        {
            using var archive = ArchiveFactory.Open(archivePath);

            foreach (var entry in archive.Entries)
            {
                // Skip directory entries
                if (entry.IsDirectory)
                    continue;

                var entryName = entry.Key;

                if (string.IsNullOrEmpty(entryName))
                    continue;

                // Check for common path traversal indicators. Match an exact ".." path
                // segment so legitimate names like "game..iso" are not rejected.
                if (HasDotDotSegment(entryName) ||
                    Path.IsPathRooted(entryName) ||
                    entryName.StartsWith('/') ||
                    entryName.StartsWith('\\'))
                {
                    _logger.Debug($"[MountZipFiles] Archive contains path traversal entry: '{entryName}'");
                    throw new InvalidOperationException($"Archive contains path traversal entry: '{entryName}'");
                }

                // Additional thorough check: simulate extraction path normalization under a
                // platform-neutral root. Backslashes are normalized first so Windows-authored
                // entries (DIR\FILE.BIN) get directory semantics on Unix as well.
                var normalizedEntryName = entryName
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var simulatedFullPath = Path.GetFullPath(Path.Combine(SimulatedExtractionRoot, normalizedEntryName));
                if (!IsPathContainedIn(simulatedFullPath, SimulatedExtractionRoot))
                {
                    _logger.Debug(
                        $"[MountZipFiles] Archive entry escapes simulated root: '{entryName}' -> '{simulatedFullPath}'");
                    throw new InvalidOperationException($"Archive entry escapes root: '{entryName}'");
                }
            }
        }
        catch (Exception ex) when (ex is not (FileNotFoundException or InvalidOperationException))
        {
            // Archive is corrupted or in an unsupported format — skip validation.
            // SharpCompress cannot open the archive, so there are no entries to check
            // for path traversal. The caller should notify the user that the file is corrupt.
            _logger.Debug(
                $"[MountZipFiles] Skipping path traversal validation — unable to open archive: {archivePath}. Error: {ex.Message}");
            throw new InvalidOperationException($"Archive is corrupted or unsupported: {archivePath}", ex);
        }
    }

    internal string? FindNestedFile(string directoryPath, ILogger logErrors)
    {
        const string targetFolderName = "000D0000";
        try
        {
            _logger.Debug($"[FindNestedFile] Searching for directory '{targetFolderName}' in {directoryPath}...");
            var targetDirs = Directory.GetDirectories(directoryPath, targetFolderName, SearchOption.AllDirectories);

            if (targetDirs.Length > 0)
            {
                var nestedDirPath = targetDirs[0];
                _logger.Debug(
                    $"[FindNestedFile] Found directory at: {nestedDirPath}. Searching for first file inside...");

                var filesInNestedDir = Directory.GetFiles(nestedDirPath, "*", SearchOption.TopDirectoryOnly);
                if (filesInNestedDir.Length > 0)
                {
                    var fileToLaunch = filesInNestedDir[0];
                    _logger.Debug($"[FindNestedFile] Found file to launch in nested directory: {fileToLaunch}");
                    return fileToLaunch;
                }

                _logger.Debug(
                    $"[FindNestedFile] Directory '{nestedDirPath}' was found but is empty. Will check other folders.");
            }
            else
            {
                _logger.Debug(
                    $"[FindNestedFile] Directory '{targetFolderName}' not found in {directoryPath}. Will check other folders.");
            }

            // Check other folders if the nested folder doesn't exist or is empty
            var filesInRootDir = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
            if (filesInRootDir.Length > 0)
            {
                var fileToLaunch = filesInRootDir[0];
                _logger.Debug($"[FindNestedFile] Found file to launch: {fileToLaunch}");
                return fileToLaunch;
            }

            _logger.Debug(
                $"[FindNestedFile] No files found in nested directory '{targetFolderName}' or inside other folders.");
            return null;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[FindNestedFile] Error searching for nested file in {directoryPath}: {ex.Message}");

            // Notify developer
            logErrors.Error(ex, $"Error in FindNestedFile searching {directoryPath}");

            return null;
        }
    }

    internal string FindScummVmGamePath(string mountDriveRootForChecks, ILogger logErrors)
    {
        try
        {
            _logger.Debug($"[FindScummVmGamePath] Searching for game files in {mountDriveRootForChecks}...");

            var currentPath = mountDriveRootForChecks;

            while (true)
            {
                var directories = Directory.GetDirectories(currentPath);
                var files = Directory.GetFiles(currentPath);

                if (files.Length > 0)
                {
                    _logger.Debug($"[FindScummVmGamePath] Found files in: {currentPath}");
                    return currentPath;
                }

                switch (directories.Length)
                {
                    case 1:
                        _logger.Debug($"[FindScummVmGamePath] Single folder found, navigating into: {directories[0]}");
                        currentPath = directories[0];
                        continue;
                    case > 1:
                        _logger.Debug(
                            $"[FindScummVmGamePath] Multiple folders found, using current path: {currentPath}");
                        return currentPath;
                    default:
                        _logger.Debug($"[FindScummVmGamePath] Empty directory, returning current path: {currentPath}");
                        return currentPath;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"[FindScummVmGamePath] Error: {ex.Message}");

            // Notify developer
            logErrors.Error(ex, "Error in FindScummVmGamePath");

            return mountDriveRootForChecks;
        }
    }


    /// <summary>
    ///     Extracts an archive into a fresh directory under the system temp folder. Entry
    ///     separators are normalized so Windows-authored archives (DIR\FILE.BIN) keep their
    ///     directory structure on Unix, and every destination is containment-checked.
    /// </summary>
    internal string ExtractArchiveToTempDirectory(string archivePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tempDirectory = Path.Combine(Path.GetTempPath(), "SimpleLauncher", "ZipLaunch",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);

        try
        {
            using var archive = ArchiveFactory.Open(archivePath);

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;

                var entryName = entry.Key;
                if (string.IsNullOrEmpty(entryName)) continue;
                if (HasDotDotSegment(entryName) || Path.IsPathRooted(entryName) ||
                    entryName.StartsWith('/') || entryName.StartsWith('\\'))
                {
                    throw new InvalidOperationException($"Archive contains path traversal entry: '{entryName}'");
                }

                var normalizedEntryName = entryName
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var destinationPath = Path.GetFullPath(Path.Combine(tempDirectory, normalizedEntryName));

                if (!IsPathContainedIn(destinationPath, tempDirectory))
                    throw new InvalidOperationException(
                        $"Archive entry '{entryName}' escapes the extraction root.");

                var destinationDirectory = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(destinationDirectory)) Directory.CreateDirectory(destinationDirectory);

                using var entryStream = entry.OpenEntryStream();
                using var outputStream = File.Create(destinationPath);
                var buffer = new byte[81920];
                int bytesRead;
                while ((bytesRead = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    outputStream.Write(buffer, 0, bytesRead);
                }
            }

            return tempDirectory;
        }
        catch
        {
            TryDeleteDirectory(tempDirectory);
            throw;
        }
    }

    /// <summary>
    ///     Deletes a temporary extraction directory (best effort); called after the emulator
    ///     exits and when extraction fails.
    /// </summary>
    internal void TryDeleteDirectory(string? directoryPath)
    {
        if (string.IsNullOrEmpty(directoryPath)) return;

        try
        {
            if (Directory.Exists(directoryPath)) Directory.Delete(directoryPath, true);
        }
        catch (Exception ex)
        {
            _logger.Debug($"[MountZipFiles] Could not delete temp directory {directoryPath}: {ex.Message}");
        }
    }

    /// <summary>
    ///     Containment test used by the traversal validation and the extraction fallback.
    ///     Case sensitivity follows the platform: file systems are case-sensitive on Unix.
    /// </summary>
    private static bool HasDotDotSegment(string entryName)
    {
        foreach (var segment in entryName.Split(['/', '\\']))
        {
            // Win32 strips trailing dots/spaces from path components, so ".. ", "..."
            // and similar variants can resolve as parent-directory segments even though
            // they are not literally "..". Reject any all-dots/spaces component with at
            // least two dots; ordinary names such as "game..iso" stay allowed.
            if (segment.Length > 0 &&
                segment.All(static c => c is '.' or ' ') &&
                segment.Count(static c => c == '.') >= 2)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsPathContainedIn(string candidatePath, string rootPath)
    {
        var comparison = _platformCapabilities.IsFileSystemCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));

        if (string.Equals(normalizedCandidate, normalizedRoot, comparison)) return true;

        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
            normalizedRoot += Path.DirectorySeparatorChar;

        return normalizedCandidate.StartsWith(normalizedRoot, comparison);
    }

    /// <summary>
    ///     Finds the first ISO in a mounted archive tree. PS3 disc games are often stored as
    ///     a single ISO inside a .7z instead of a PS3_GAME folder.
    /// </summary>
    /// <param name="root">The mounted volume root.</param>
    /// <returns>The ISO path, or null when none is present.</returns>
    internal string? FindIsoInMountedTree(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;

        var comparer = _platformCapabilities.IsFileSystemCaseInsensitive
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var visited = new HashSet<string>(comparer);
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((root, 0));

        while (pending.Count > 0 && visited.Count < 20_000)
        {
            var (directory, depth) = pending.Dequeue();
            if (!visited.Add(directory)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (string.Equals(Path.GetExtension(file), ".iso", StringComparison.OrdinalIgnoreCase))
                        return file;
                }

                if (depth >= 10) continue;
                foreach (var child in Directory.EnumerateDirectories(directory))
                    pending.Enqueue((child, depth + 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An unreadable folder must not abort the search for the playable ISO.
            }
        }

        return null;
    }
}
