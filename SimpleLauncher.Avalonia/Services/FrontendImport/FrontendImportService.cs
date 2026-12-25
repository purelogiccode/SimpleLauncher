using System.Globalization;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.FrontendImport;
using SimpleLauncher.Core.Services.SanitizeInputString;
using SimpleLauncher.Core.Services.UnifiedSettings;
using ILogger = Serilog.ILogger;

namespace SimpleLauncher.Avalonia.Services.FrontendImport;

/// <summary>
///     Progress reported while an imported library is written to Simple Launcher.
/// </summary>
/// <param name="Message">The human-readable step.</param>
/// <param name="Current">The current system/game index.</param>
/// <param name="Total">The total number of systems/games, or 0 when unknown.</param>
public sealed record FrontendImportProgress(string Message, int Current, int Total);

/// <summary>
///     Summary of a completed import.
/// </summary>
public sealed class FrontendImportResult
{
    /// <summary>Gets the number of systems created.</summary>
    public int SystemsCreated { get; init; }

    /// <summary>Gets the number of existing systems updated with new folders/formats.</summary>
    public int SystemsUpdated { get; init; }

    /// <summary>Gets the number of games seen in the source library.</summary>
    public int GamesSeen { get; init; }

    /// <summary>Gets the number of covers copied.</summary>
    public int CoversCopied { get; init; }

    /// <summary>Gets the number of favorites added.</summary>
    public int FavoritesImported { get; init; }

    /// <summary>Gets the number of play-history entries added or updated.</summary>
    public int HistoryImported { get; init; }

    /// <summary>Gets non-fatal problems encountered during the import.</summary>
    public List<string> Warnings { get; init; } = [];
}

/// <summary>
///     Reads a LaunchBox, ES-DE or Playnite library and merges it into Simple Launcher's
///     systems, cover folders, favorites and play history. The source frontend is never
///     modified.
/// </summary>
internal sealed class FrontendImportService
{
    private readonly IAppDataStore _appDataStore;
    private readonly FavoritesManager _favorites;
    private readonly PlayHistoryManager _history;
    private readonly ILogger _logger;
    private readonly IReadOnlyList<IFrontendImportReader> _readers;
    private readonly SystemManagerService _systemManager;
    private readonly ISystemConfigurationWriterService _writer;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FrontendImportService" /> class.
    /// </summary>
    /// <param name="readers">Frontend readers available to the service.</param>
    /// <param name="systemManager">System manager receiving imported systems.</param>
    /// <param name="writer">System configuration writer.</param>
    /// <param name="favorites">Favorites manager for imported favorites.</param>
    /// <param name="history">Play history manager for imported history.</param>
    /// <param name="logger">Logger for import diagnostics.</param>
    /// <param name="appDataStore">Optional storage boundary used to classify expected environment failures.</param>
    public FrontendImportService(
        IEnumerable<IFrontendImportReader> readers,
        SystemManagerService systemManager,
        ISystemConfigurationWriterService writer,
        FavoritesManager favorites,
        PlayHistoryManager history,
        ILogger logger,
        IAppDataStore? appDataStore = null)
    {
        _readers = readers.ToList();
        _systemManager = systemManager;
        _writer = writer;
        _favorites = favorites;
        _history = history;
        _logger = logger;
        _appDataStore = appDataStore ?? new UnifiedSettingsDatabaseStore();
    }

    /// <summary>
    ///     Reads the selected frontend and returns a preview grouped by the Simple Launcher
    ///     system names that will be created/updated.
    /// </summary>
    /// <param name="options">The import source and data folder.</param>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The mapped preview.</returns>
    public async Task<FrontendImportPreview> PreviewAsync(FrontendImportOptions options,
        CancellationToken cancellationToken = default)
    {
        var reader = GetReader(options.Source);
        var preview = await reader.ReadAsync(options, cancellationToken).ConfigureAwait(false);
        return MapPreview(preview);
    }

    /// <summary>
    ///     Imports the preview into the configuration. Existing systems keep their emulators
    ///     and flags; only missing ROM folders and file formats are merged in.
    /// </summary>
    /// <param name="preview">The mapped preview returned by <see cref="PreviewAsync" />.</param>
    /// <param name="options">The options used for the preview (cover/favorite/history switches).</param>
    /// <param name="progress">Optional progress receiver.</param>
    /// <param name="cancellationToken">Token used to cancel the import.</param>
    /// <returns>The import summary.</returns>
    public async Task<FrontendImportResult> ImportAsync(FrontendImportPreview preview,
        FrontendImportOptions options, IProgress<FrontendImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var existingSystems = _systemManager.LoadSystems()
            .ToDictionary(static system => system.SystemName, StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>(preview.Warnings);
        var systemsCreated = 0;
        var systemsUpdated = 0;
        var coversCopied = 0;
        var gamesSeen = 0;
        var favoriteEntries = new List<(string FilePath, string SystemName)>();
        var historyEntries = new List<PlayHistoryItem>();

        for (var systemIndex = 0; systemIndex < preview.Systems.Count; systemIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var importedSystem = preview.Systems[systemIndex];
            var systemName = importedSystem.SystemName.Trim();
            if (string.IsNullOrWhiteSpace(systemName)) continue;

            progress?.Report(new FrontendImportProgress(
                $"Importing {systemName} ({systemIndex + 1}/{preview.Systems.Count})", systemIndex + 1,
                preview.Systems.Count));

            var games = importedSystem.Games.Where(static game => game.FilePath is not null).ToList();
            gamesSeen += games.Count;
            existingSystems.TryGetValue(systemName, out var existing);
            var folders = MergeFolders(importedSystem.RomFolders, games, warnings);
            var formats = MergeFormats(importedSystem.FileExtensions, games);
            if (existing is not null)
            {
                folders = folders
                    .Concat(existing.SystemFolders ?? [])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var format in existing.FileFormatsToSearch ?? [])
                {
                    var normalized = format.Trim().TrimStart('.').ToLowerInvariant();
                    if (normalized.Length > 0) formats.Add(normalized);
                }
            }

            var imageFolder = string.IsNullOrWhiteSpace(existing?.SystemImageFolder)
                ? $"%BASEFOLDER%/images/{SanitizeInputSystemName.SanitizeFolderName(systemName)}"
                : existing.SystemImageFolder;

            var config = new SystemManagerConfig
            {
                SystemName = existing?.SystemName ?? systemName,
                SystemFolders = folders,
                SystemImageFolder = imageFolder,
                FileFormatsToSearch = formats.ToList(),
                FileFormatsToLaunch = existing is { FileFormatsToLaunch.Count: > 0 }
                    ? existing.FileFormatsToLaunch.ToList()
                    : formats.ToList(),
                ExtractFileBeforeLaunch = existing?.ExtractFileBeforeLaunch ?? false,
                GroupByFolder = existing?.GroupByFolder ?? false,
                DisableRecursiveSearch = existing?.DisableRecursiveSearch ?? false,
                Emulators = existing?.Emulators?.ToList() ?? []
            };

            try
            {
                await _writer.SaveSystemAsync(config, existing?.SystemName).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (_appDataStore.IsExpectedEnvironmentFailure(ex) ||
                    ex.InnerException is System.Xml.XmlException)
                    _logger.Information(ex, "Could not save imported system {System} (expected environment condition)",
                        systemName);
                else
                    _logger.Error(ex, "Failed to save imported system {System}", systemName);
                warnings.Add($"Could not save system '{systemName}': {ex.Message}");
                continue;
            }

            if (existing is null) systemsCreated++;
            else systemsUpdated++;

            if (options.CopyCovers)
                coversCopied += CopyCovers(imageFolder, games, warnings);

            if (options.ImportFavorites)
            {
                foreach (var game in games.Where(static game => game.IsFavorite))
                    favoriteEntries.Add((game.FilePath!, systemName));
            }

            if (options.ImportPlayHistory)
            {
                foreach (var game in games.Where(static game =>
                             game.PlayCount > 0 || game.PlayTimeSeconds > 0 || game.LastPlayed is not null))
                {
                    // Playnite stores LastActivity as a UTC instant while ES-DE stores local
                    // wall-clock time; history uses local date/time strings like the rest of
                    // Simple Launcher's play history.
                    var lastPlayed = ToLocalTime(game.LastPlayed);
                    historyEntries.Add(new PlayHistoryItem
                    {
                        FileName = game.FilePath!,
                        SystemName = systemName,
                        TimesPlayed = game.PlayCount,
                        TotalPlayTime = game.PlayTimeSeconds,
                        LastPlayDate = lastPlayed is null
                            ? ""
                            : lastPlayed.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        LastPlayTime = lastPlayed is null
                            ? ""
                            : lastPlayed.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                    });
                }
            }
        }

        _systemManager.InvalidateCache();

        if (systemsCreated > 0)
        {
            warnings.Add(
                $"{systemsCreated} new system(s) have no emulator configured yet. Use Edit System to add one before launching games.");
        }

        var favoritesImported = favoriteEntries.Count == 0
            ? 0
            : await _favorites.ImportFavoritesAsync(favoriteEntries).ConfigureAwait(false);
        var historyImported = historyEntries.Count == 0
            ? 0
            : await _history.ImportEntriesAsync(historyEntries).ConfigureAwait(false);

        return new FrontendImportResult
        {
            SystemsCreated = systemsCreated,
            SystemsUpdated = systemsUpdated,
            GamesSeen = gamesSeen,
            CoversCopied = coversCopied,
            FavoritesImported = favoritesImported,
            HistoryImported = historyImported,
            Warnings = warnings
        };
    }

    /// <summary>
    ///     Gets a value indicating whether the exception describes an expected import problem
    ///     (the selected folder is not a LaunchBox/ES-DE/Playnite data folder, the Playnite
    ///     library is locked, or a file cannot be read) instead of an application fault.
    ///     Callers log these as expected conditions, never as bugs.
    /// </summary>
    /// <param name="exception">The exception thrown while reading the frontend library.</param>
    /// <returns><c>true</c> when the exception is an expected user-input or environment error.</returns>
    public static bool IsUserInputError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException;
    }

    /// <summary>
    ///     Maps a source platform/system name to the canonical Simple Launcher system name.
    ///     ES-DE's short system identifiers and Playnite's stable specification ids are
    ///     translated first so they merge into the matching existing systems instead of
    ///     creating duplicates (Playnite platform names are user-editable).
    /// </summary>
    private static string MapSystemName(FrontendImportSource source, string systemName,
        string? sourceSystemId)
    {
        var platformName = source switch
        {
            FrontendImportSource.EsDe => FrontendSystemNameMapper.MapEsDeSystem(systemName),
            FrontendImportSource.Playnite =>
                FrontendSystemNameMapper.MapPlayniteSpecification(sourceSystemId) ?? systemName,
            _ => systemName
        };
        return AvaloniaHelpUserService.GetCanonicalSystemName(platformName);
    }

    /// <summary>
    ///     Converts a source timestamp to local wall-clock time for play history. ES-DE already
    ///     provides local time; Playnite provides an instant that LiteDB may surface as UTC.
    /// </summary>
    private static DateTime? ToLocalTime(DateTime? value)
    {
        return value?.Kind == DateTimeKind.Utc ? value.Value.ToLocalTime() : value;
    }

    private IFrontendImportReader GetReader(FrontendImportSource source)
    {
        return _readers.FirstOrDefault(reader => reader.Source == source)
               ?? throw new NotSupportedException($"No importer is registered for {source}.");
    }

    private static FrontendImportPreview MapPreview(FrontendImportPreview preview)
    {
        var grouped = new Dictionary<string, FrontendImportSystem>(StringComparer.OrdinalIgnoreCase);
        foreach (var system in preview.Systems)
        {
            var mappedName = MapSystemName(preview.Source, system.SystemName, system.SourceSystemId);
            if (string.IsNullOrWhiteSpace(mappedName)) continue;

            if (!grouped.TryGetValue(mappedName, out var target))
            {
                target = new FrontendImportSystem { SystemName = mappedName };
                grouped[mappedName] = target;
            }

            foreach (var folder in system.RomFolders)
                if (!target.RomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                    target.RomFolders.Add(folder);
            foreach (var extension in system.FileExtensions)
                if (!target.FileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    target.FileExtensions.Add(extension);
            target.Games.AddRange(system.Games);
        }

        return new FrontendImportPreview
        {
            Source = preview.Source,
            DataPath = preview.DataPath,
            Systems = grouped.Values.OrderBy(static system => system.SystemName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Warnings = preview.Warnings
        };
    }

    private static List<string> MergeFolders(IEnumerable<string> importedFolders,
        IEnumerable<FrontendImportGame> games, List<string> warnings)
    {
        var folders = importedFolders
            .Where(static folder => !string.IsNullOrWhiteSpace(folder))
            .Select(Path.GetFullPath)
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (folders.Count == 0)
        {
            folders = games
                .Select(static game => Path.GetDirectoryName(game.FilePath))
                .Where(static folder => !string.IsNullOrWhiteSpace(folder))
                .Select(folder => Path.GetFullPath(folder!))
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (folders.Count == 0)
            warnings.Add("No existing ROM folder could be resolved for one imported system.");

        return folders;
    }

    private static HashSet<string> MergeFormats(IEnumerable<string> importedFormats,
        IEnumerable<FrontendImportGame> games)
    {
        var formats = importedFormats
            .Select(static format => format.Trim().TrimStart('.').ToLowerInvariant())
            .Where(static format => format.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var game in games)
        {
            if (game.FilePath is null || game.IsDirectory) continue;
            var extension = Path.GetExtension(game.FilePath).TrimStart('.').ToLowerInvariant();
            if (extension.Length > 0) formats.Add(extension);
        }

        return formats;
    }

    private int CopyCovers(string systemImageFolder, IEnumerable<FrontendImportGame> games,
        List<string> warnings)
    {
        var resolvedImageFolder = PathHelper.ResolveRelativeToAppDirectory(systemImageFolder);
        if (string.IsNullOrWhiteSpace(resolvedImageFolder))
        {
            warnings.Add($"Could not resolve the cover folder for '{systemImageFolder}'.");
            return 0;
        }

        Directory.CreateDirectory(resolvedImageFolder);
        var copied = 0;
        foreach (var game in games)
        {
            if (string.IsNullOrWhiteSpace(game.CoverPath) || !File.Exists(game.CoverPath)) continue;

            var baseName = game.IsDirectory
                ? Path.GetFileName(game.FilePath!.TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar))
                : Path.GetFileNameWithoutExtension(game.FilePath!);
            if (string.IsNullOrWhiteSpace(baseName)) continue;

            var extension = Path.GetExtension(game.CoverPath);
            if (string.IsNullOrWhiteSpace(extension)) extension = ".png";
            var destination = Path.Combine(resolvedImageFolder, baseName + extension);
            if (File.Exists(destination)) continue;

            try
            {
                File.Copy(game.CoverPath, destination);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Debug(ex, "Could not copy imported cover {Cover} to {Destination}",
                    game.CoverPath, destination);
                warnings.Add($"Could not copy cover for '{game.Title}': {ex.Message}");
            }
        }

        return copied;
    }
}
