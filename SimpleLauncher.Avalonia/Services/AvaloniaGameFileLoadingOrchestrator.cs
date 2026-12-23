using SimpleLauncher.Core.Models;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Orchestrates game file loading for the library: resolves system folders, scans
///     the disk tolerantly (per-directory access failures never abort the scan), and
///     caches the resulting file lists per system so navigation between systems does
///     not re-enumerate the disk. Also owns cache invalidation for the file watcher.
///     Avalonia port of the WPF <c>GameFileLoadingOrchestratorService</c> + cache logic.
/// </summary>
internal class AvaloniaGameFileLoadingOrchestrator
{
    private static readonly string[] DefaultSearchExtensions =
        [".zip", ".7z", ".rar", ".iso", ".chd", ".cue", ".bin", ".exe", ".bat"];

    private readonly AvaloniaGameCacheService _cache;
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaGameFileLoadingOrchestrator" /> class.
    /// </summary>
    /// <param name="cache">The per-system game file cache.</param>
    /// <param name="logger">The Serilog logger.</param>
    public AvaloniaGameFileLoadingOrchestrator(AvaloniaGameCacheService cache, ILogger logger)
    {
        _cache = cache;
        _logger = logger;
    }

    /// <summary>
    ///     Returns the game file paths for the system, using the cached list when
    ///     available and scanning the disk otherwise (same rules as the WPF
    ///     GetListOfFilesService: recursion stays on when GroupByFolder is enabled).
    /// </summary>
    /// <param name="system">The system configuration.</param>
    /// <param name="cancellationToken">Cancels the disk scan when the caller supersedes or exits.</param>
    public List<string> GetGameFiles(SystemManagerConfig system, CancellationToken cancellationToken = default)
    {
        return _cache.GetCachedOrScan(system, s => BuildFileList(s, cancellationToken), cancellationToken);
    }

    /// <summary>
    ///     Enumerates the system files, de-duplicates paths shared by overlapping
    ///     configured folders, and collapses subfolders into one entry when the system
    ///     has "Group Files by Folder" enabled (WPF GameFileLoadingOrchestrator parity).
    /// </summary>
    private List<string> BuildFileList(SystemManagerConfig system, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var files = EnumerateSystemFiles(system, cancellationToken)
            .Distinct(pathComparer)
            .ToList();

        if (!system.GroupByFolder) return files;

        static string EnsureTrailingSlash(string path)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                   Path.DirectorySeparatorChar;
        }

        var rootFolders = system.SystemFolders
            .Select(static path => PathHelper.ResolveRelativeToAppDirectory(path))
            .Where(static path => !string.IsNullOrEmpty(path))
            .Select(path => EnsureTrailingSlash(path!))
            .ToHashSet(pathComparer);

        // Files directly inside a configured root folder stay individual entries;
        // files in subfolders collapse to one entry per folder (a directory path).
        return files
            .GroupBy(file =>
            {
                var fileDirectory = Path.GetDirectoryName(file) ?? "";
                var normalizedDirectory = EnsureTrailingSlash(fileDirectory);
                return rootFolders.Contains(normalizedDirectory) ? file : fileDirectory;
            }, StringComparer.Ordinal)
            .Select(static group => group.Key)
            .ToList();
    }

    /// <summary>
    ///     Computes per-system game counts from the cached-or-scanned file lists.
    /// </summary>
    /// <param name="systems">The systems to count.</param>
    /// <param name="cancellationToken">Cancels the scan when the caller supersedes or exits.</param>
    public Dictionary<string, int> ComputeSystemCounts(List<SystemManagerConfig> systems,
        CancellationToken cancellationToken = default)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var system in systems)
        {
            cancellationToken.ThrowIfCancellationRequested();
            counts[system.SystemName] = GetGameFiles(system, cancellationToken).Count;
        }

        _logger.Debug("[AvaloniaGameFileLoadingOrchestrator] Computed game counts for {Count} systems", systems.Count);
        return counts;
    }

    /// <summary>
    ///     Invalidates the cached file list for one system (called when its files
    ///     change on disk).
    /// </summary>
    /// <param name="systemName">The affected system name.</param>
    public void InvalidateSystem(string systemName)
    {
        _cache.Invalidate(systemName);
        _logger.Debug("[AvaloniaGameFileLoadingOrchestrator] Invalidated game file cache for '{System}'", systemName);
    }

    /// <summary>
    ///     Invalidates all cached file lists (called when the system configuration
    ///     changes or a full library refresh is forced).
    /// </summary>
    public void InvalidateAll()
    {
        _cache.Clear();
        _logger.Debug("[AvaloniaGameFileLoadingOrchestrator] Cleared all game file caches");
    }

    /// <summary>
    ///     Builds the normalized extension set used to filter game files. Shared with the
    ///     view model so a GroupByFolder entry can be classified without a filesystem probe.
    /// </summary>
    /// <param name="system">The system configuration.</param>
    /// <returns>The normalized extensions, including the leading dot.</returns>
    internal static HashSet<string> GetSearchExtensions(SystemManagerConfig system)
    {
        var extensions = system.FileFormatsToSearch.Count > 0
            ? system.FileFormatsToSearch
            : DefaultSearchExtensions;

        return extensions
            .Select(static e => e.StartsWith('.') ? e : $".{e}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Enumerates game files for a system from its configured folders,
    ///     resolving %BASEFOLDER% / relative paths to real directories first.
    /// </summary>
    private IEnumerable<string> EnumerateSystemFiles(SystemManagerConfig system, CancellationToken cancellationToken)
    {
        _logger.Debug("[AvaloniaGameFileLoadingOrchestrator] Populating from disk for '{System}'.", system.SystemName);
        var extensionSet = GetSearchExtensions(system);

        foreach (var folder in system.SystemFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolvedFolder = PathHelper.ResolveRelativeToAppDirectory(folder);
            if (resolvedFolder == null || !Directory.Exists(resolvedFolder))
            {
                _logger.Information("[AvaloniaGameFileLoadingOrchestrator] Directory does not exist: '{Folder}'",
                    resolvedFolder ?? folder);
                continue;
            }

            // Same rule as the WPF GetListOfFilesService: recursion stays on when
            // GroupByFolder is enabled even if DisableRecursiveSearch is set — games
            // must be found in subfolders to be grouped by folder.
            var doRecurse = system is not { DisableRecursiveSearch: true, GroupByFolder: false };

            foreach (var file in EnumerateFilesTolerant(resolvedFolder, doRecurse, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (extensionSet.Contains(Path.GetExtension(file)))
                    yield return file;
            }
        }
    }

    /// <summary>
    ///     Recursively enumerates files, tolerating per-directory access failures instead
    ///     of aborting the whole scan when one subfolder is inaccessible (mirrors the
    ///     per-directory error handling of the WPF GetListOfFilesService).
    /// </summary>
    private IEnumerable<string> EnumerateFilesTolerant(string directory, bool recurse,
        CancellationToken cancellationToken, HashSet<string>? visitedDirectories = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Directory enumeration follows symbolic links/junctions; a link cycle would loop
        // forever (or overflow the stack). Visit each physical directory at most once.
        visitedDirectories ??= new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        if (!visitedDirectories.Add(PathHelper.GetDirectoryIdentity(directory)))
            yield break;

        // Materialize inside the try: Directory.EnumerateFiles/Directories throw lazily
        // during MoveNext, which would otherwise escape the catch and abort the whole scan.
        string[] files;
        try
        {
            files = Directory.GetFiles(directory);
        }
        catch (Exception ex)
        {
            // Skip inaccessible folders instead of dropping the entire scan
            _logger.Debug(ex, "Skipping inaccessible folder {Folder}", directory);
            yield break;
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return file;
        }

        if (!recurse) yield break;

        string[] subDirectories;
        try
        {
            subDirectories = Directory.GetDirectories(directory);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Skipping inaccessible folder {Folder}", directory);
            yield break;
        }

        foreach (var subDirectory in subDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in EnumerateFilesTolerant(subDirectory, true, cancellationToken, visitedDirectories))
                yield return file;
        }
    }
}