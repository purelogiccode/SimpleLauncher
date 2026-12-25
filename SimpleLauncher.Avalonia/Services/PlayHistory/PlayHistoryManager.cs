using System.Collections.ObjectModel;
using System.Globalization;
using MessagePack;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.FileSystem;
using SimpleLauncher.Core.Services.UnifiedSettings;
using ILogger = Serilog.ILogger;

namespace SimpleLauncher.Avalonia.Services.PlayHistory;

/// <summary>
///     Manages play history tracking and persistence.
///     The Avalonia app persists history in the unified SQLite database
///     (<c>settings.dat</c> in AppData); the legacy MessagePack <c>playhistory.dat</c>
///     format is only read during the one-time migration (and as a fallback when no
///     database exists yet).
/// </summary>
[MessagePackObject(AllowPrivate = true)]
internal partial class PlayHistoryManager
{
    private const string IsoDateFormat = "yyyy-MM-dd";
    private const string IsoTimeFormat = "HH:mm:ss";
    private static readonly DataFileLocation FileLocation = new("playhistory.dat");
    [IgnoreMember] private readonly Lock _historyLock = new();
    [IgnoreMember] private IAppDataStore _appDataStore = new UnifiedSettingsDatabaseStore();
    [IgnoreMember] private ILogger? _logger;
    [IgnoreMember] private TimeProvider _timeProvider = TimeProvider.System;
    [IgnoreMember] private bool _databaseUnavailable;

    [Key(0)] public ObservableCollection<PlayHistoryItem> PlayHistoryList { get; set; } = [];

    [Key(1)] public int Version { get; set; } = 1;

    private static string FilePath => FileLocation.FilePath;
    public static bool IsPortableMode => FileLocation.IsPortableMode;

    /// <summary>Loads play history from the unified database (callers must have verified it is valid).</summary>
    private static PlayHistoryManager LoadFromDatabase(ILogger? logErrors, IAppDataStore appDataStore,
        TimeProvider? timeProvider = null)
    {
        var manager = new PlayHistoryManager
        {
            _logger = logErrors,
            _appDataStore = appDataStore,
            _timeProvider = timeProvider ?? TimeProvider.System
        };
        foreach (var record in appDataStore.LoadPlayHistory())
        {
            if (string.IsNullOrWhiteSpace(record.FileName))
                continue;
            manager.PlayHistoryList.Add(new PlayHistoryItem
            {
                FileName = record.FileName,
                SystemName = record.SystemName ?? "",
                TimesPlayed = record.TimesPlayed,
                TotalPlayTime = record.TotalPlayTime,
                LastPlayDate = record.LastPlayDate ?? "",
                LastPlayTime = record.LastPlayTime ?? ""
            });
        }

        logErrors?.Information("Loaded {Count} play history item(s) from the unified database",
            manager.PlayHistoryList.Count);

        // Migrate legacy non-ISO date/time strings so sorting and display stay correct
        // (WPF PlayHistoryManager parity). Persist synchronously here instead of firing an
        // unobserved SavePlayHistoryAsync that could race later edits and write stale data.
        if (manager.MigrateOldDateFormats())
            manager.SavePlayHistorySync();

        return manager;
    }

    /// <summary>Saves a snapshot of the list to the unified database.</summary>
    private void SaveToDatabase()
    {
        List<PlayHistoryRecord> snapshot;
        lock (_historyLock)
        {
            snapshot = PlayHistoryList
                .Where(static item => !string.IsNullOrWhiteSpace(item.FileName))
                .Select(static item => new PlayHistoryRecord(
                    item.FileName,
                    item.SystemName ?? "",
                    item.TimesPlayed,
                    item.TotalPlayTime,
                    item.LastPlayDate ?? "",
                    item.LastPlayTime ?? ""))
                .ToList();
        }

        _appDataStore.EnsureCreated(logger: _logger);
        _appDataStore.SavePlayHistory(snapshot);
    }

    /// <summary>
    ///     Loads play history from the unified database when it exists, from the legacy
    ///     MessagePack file when it does not (pre-migration), or creates a new database-backed instance.
    /// </summary>
    public static PlayHistoryManager LoadPlayHistory(ILogger? logErrors = null, IAppDataStore? appDataStore = null,
        TimeProvider? timeProvider = null)
    {
        var store = appDataStore ?? new UnifiedSettingsDatabaseStore();
        var clock = timeProvider ?? TimeProvider.System;
        var databaseLoadFailed = false;
        var databaseUnavailable = false;

        if (store.IsValidDatabase())
        {
            try
            {
                return LoadFromDatabase(logErrors, store, clock);
            }
            catch (Exception ex) when (store.IsExpectedEnvironmentFailure(ex))
            {
                // Expected environment condition (lock, I/O, corruption). Information level,
                // preserve a copy, and do NOT seed defaults below: that save would DELETE the
                // user's play history because the read (not the data) failed.
                databaseLoadFailed = true;
                databaseUnavailable = true;
                logErrors?.Information(ex,
                    "Error loading play history from the unified database; keeping the database untouched");
                store.TryPreserveUnreadableDatabase(logErrors);
            }
            catch (Exception ex)
            {
                // A bug while reading a valid database must surface and must not fall back to
                // stale legacy files that could later overwrite the real database.
                databaseLoadFailed = true;
                databaseUnavailable = true;
                logErrors?.Error(ex, "Unexpected error loading play history from the unified database");
                store.TryPreserveUnreadableDatabase(logErrors);
            }
        }
        else if (!File.Exists(FilePath))
        {
            // Fresh start with neither a database nor a legacy file: create the
            // database instead of a legacy playhistory.dat.
            try
            {
                store.EnsureCreated(logger: logErrors);
                var fresh = new PlayHistoryManager
                {
                    _logger = logErrors,
                    _appDataStore = store,
                    _timeProvider = clock
                };
                fresh.SaveToDatabase();
                return fresh;
            }
            catch (Exception ex) when (store.IsExpectedEnvironmentFailure(ex))
            {
                // Expected environment condition (locked/read-only/newer database): the
                // database is left untouched and the in-memory state is used — Information
                // only, never a bug report (same policy as SavePlayHistoryAsync).
                logErrors?.Information(ex,
                    "Could not create play history in the unified database; keeping the database untouched");
            }
            catch (Exception ex)
            {
                logErrors?.Error(ex, "Error creating play history in the unified database; using a legacy file");
            }
        }

        if (databaseLoadFailed || !File.Exists(FilePath))
        {
            var defaultManager = new PlayHistoryManager
            {
                _logger = logErrors,
                _appDataStore = store,
                _timeProvider = clock,
                _databaseUnavailable = databaseUnavailable
            };
            // Never seed defaults over a database that exists but could not be read.
            if (!databaseLoadFailed)
            {
                // Write the initial file synchronously. This runs on the UI thread at startup —
                // awaiting the async save via GetAwaiter().GetResult() would deadlock.
                defaultManager.SavePlayHistorySync();
            }

            return defaultManager;
        }

        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            var manager = MessagePackSerializer.Deserialize<PlayHistoryManager>(bytes);
            manager._logger = logErrors;
            manager._appDataStore = store;
            manager._timeProvider = clock;
            logErrors?.Information("Loaded {Count} play history item(s) from playhistory.dat",
                manager.PlayHistoryList.Count);
            return manager;
        }
        catch (Exception ex)
        {
            // Expected user-data condition (corrupt/foreign MessagePack file): Information
            // level, and never seed defaults over the unreadable file.
            databaseLoadFailed = true;
            logErrors?.Information(ex, "Error loading playhistory.dat");
        }

        var newManager = new PlayHistoryManager
        {
            _logger = logErrors,
            _appDataStore = store,
            _timeProvider = clock,
            _databaseUnavailable = databaseUnavailable
        };
        // Synchronous recovery save (same UI-thread deadlock protection as above) - skipped
        // when the file exists but could not be read, so it is never overwritten with empty data.
        if (!databaseLoadFailed) newManager.SavePlayHistorySync();
        return newManager;
    }

    /// <summary>
    ///     Synchronous initial save (startup/recovery paths only). Writes to the unified
    ///     database when it exists; otherwise mirrors
    ///     <see cref="SavePlayHistoryAsync" /> with retry logic and AppData fallback,
    ///     but never awaits — safe to call on the UI thread.
    /// </summary>
    private void SavePlayHistorySync()
    {
        if (_databaseUnavailable)
        {
            _logger?.Debug("Skipping play-history save: the unified database was unreadable at startup");
            return;
        }

        if (_appDataStore.DatabaseFileExists())
        {
            try
            {
                SaveToDatabase();
                return;
            }
            catch (Exception ex) when (_appDataStore.IsExpectedEnvironmentFailure(ex))
            {
                // Environment issue (locked/read-only/newer database): never resurrect a
                // legacy playhistory.dat once the unified database exists. Keep the
                // in-memory state instead.
                _logger?.Information(ex,
                    "Error saving play history to the unified database; keeping in-memory state");
                return;
            }
            catch (Exception ex)
            {
                // Unexpected errors stay visible but must not resurrect the legacy file.
                _logger?.Error(ex, "Error saving play history to the unified database");
                return;
            }
        }

        var bytes = SerializeSnapshot();
        const int maxRetries = 3;
        var retryDelayMs = 100;
        var attempt = 0;
        var attemptedFallback = false;

        while (attempt < maxRetries)
        {
            try
            {
                AtomicFileWriter.WriteAllBytes(FilePath, bytes);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                _logger?.Information(ex, "Could not save playhistory.dat (attempt {Attempt})", attempt + 1);
                attempt++;

                // Only fall back to LocalAppData after in-place retries are exhausted so a
                // transient lock does not permanently relocate portable play history.
                if (IsPortableMode && attempt >= maxRetries && !attemptedFallback)
                {
                    attemptedFallback = true;
                    if (TryFallbackToLocalAppData(_logger))
                    {
                        attempt = 0;
                        continue;
                    }
                }

                if (attempt < maxRetries)
                {
                    Thread.Sleep(retryDelayMs);
                    retryDelayMs *= 2;
                }
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Error saving playhistory.dat (attempt {Attempt})", attempt + 1);
                break;
            }
        }
    }

    /// <summary>
    ///     Serializes the legacy MessagePack snapshot while holding the history lock so a
    ///     concurrent play-record update cannot mutate the collection mid-serialization
    ///     (which threw "Collection was modified" or persisted a partial list).
    /// </summary>
    private byte[] SerializeSnapshot()
    {
        lock (_historyLock)
        {
            return MessagePackSerializer.Serialize(this);
        }
    }

    private static bool TryFallbackToLocalAppData(ILogger? logger)
    {
        try
        {
            return FileLocation.TryFallbackToLocalAppData();
        }
        catch (Exception fallbackEx)
        {
            logger?.Debug(fallbackEx, "FallbackToLocalAppData failed:");
            return false;
        }
    }

    /// <summary>
    ///     Saves play history atomically with retry logic and AppData fallback.
    ///     Writes to the unified database when it exists; otherwise falls back to the legacy file.
    ///     Once a valid database exists the legacy file is never rewritten; failures keep in-memory state.
    /// </summary>
    public async Task SavePlayHistoryAsync()
    {
        if (_databaseUnavailable)
        {
            _logger?.Debug("Skipping play-history save: the unified database was unreadable at startup");
            return;
        }

        if (_appDataStore.DatabaseFileExists())
        {
            try
            {
                SaveToDatabase();
                return;
            }
            catch (Exception ex) when (_appDataStore.IsExpectedEnvironmentFailure(ex))
            {
                // Environment issue (locked/read-only/newer database): never resurrect a
                // legacy playhistory.dat once the unified database exists. Keep the
                // in-memory state instead.
                _logger?.Information(ex,
                    "Error saving play history to the unified database; keeping in-memory state");
                return;
            }
            catch (Exception ex)
            {
                // Unexpected errors stay visible but must not resurrect the legacy file.
                _logger?.Error(ex, "Error saving play history to the unified database");
                return;
            }
        }

        var bytes = SerializeSnapshot();
        const int maxRetries = 3;
        var retryDelayMs = 100;
        var attempt = 0;
        var attemptedFallback = false;

        while (attempt < maxRetries)
        {
            try
            {
                await AtomicFileWriter.WriteAllBytesAsync(FilePath, bytes);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                _logger?.Information(ex, "Could not save playhistory.dat (attempt {Attempt})", attempt + 1);
                attempt++;

                // Only fall back to LocalAppData after in-place retries are exhausted so a
                // transient lock does not permanently relocate portable play history.
                if (IsPortableMode && attempt >= maxRetries && !attemptedFallback)
                {
                    attemptedFallback = true;
                    if (TryFallbackToLocalAppData(_logger))
                    {
                        attempt = 0;
                        continue;
                    }
                }

                if (attempt < maxRetries)
                {
                    await Task.Delay(retryDelayMs);
                    retryDelayMs *= 2;
                }
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Error saving playhistory.dat (attempt {Attempt})", attempt + 1);
                break;
            }
        }
    }

    /// <summary>
    ///     Renames the system in all play history entries (used when a system is renamed in Edit System).
    /// </summary>
    /// <param name="oldSystemName">The previous system name.</param>
    /// <param name="newSystemName">The new system name.</param>
    /// <returns>A task representing the save operation (no-op when nothing changed).</returns>
    public async Task RenameSystemAsync(string oldSystemName, string newSystemName)
    {
        var changed = false;
        lock (_historyLock)
        {
            foreach (var item in PlayHistoryList)
            {
                // Legacy play-history entries may have a null SystemName; compare
                // null-safely instead of dereferencing it (WPF bug #68900).
                if (item is not null &&
                    string.Equals(item.SystemName, oldSystemName, StringComparison.OrdinalIgnoreCase))
                {
                    item.SystemName = newSystemName;
                    changed = true;
                }
            }
        }

        if (changed) await SavePlayHistoryAsync();
    }

    /// <summary>
    ///     Imports historical play entries from another frontend with a single save.
    ///     Counts and play time are merged with <see cref="Math.Max(long, long)" /> so a
    ///     repeated import cannot inflate totals and a locally greater value is kept.
    /// </summary>
    /// <param name="entries">The imported history entries.</param>
    /// <returns>The number of entries added or changed.</returns>
    public async Task<int> ImportEntriesAsync(IEnumerable<PlayHistoryItem> entries)
    {
        var changed = 0;
        lock (_historyLock)
        {
            foreach (var imported in entries)
            {
                if (string.IsNullOrWhiteSpace(imported.FileName)) continue;

                var entry = PlayHistoryList.FirstOrDefault(h =>
                    string.Equals(h.FileName, imported.FileName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(h.SystemName, imported.SystemName, StringComparison.OrdinalIgnoreCase));
                var isNew = entry is null;
                if (entry is null)
                {
                    entry = new PlayHistoryItem
                    {
                        FileName = imported.FileName,
                        SystemName = imported.SystemName
                    };
                    PlayHistoryList.Add(entry);
                }

                var newCount = Math.Max(entry.TimesPlayed, imported.TimesPlayed);
                var newTime = Math.Max(entry.TotalPlayTime, imported.TotalPlayTime);
                var newDate = string.CompareOrdinal(imported.LastPlayDate, entry.LastPlayDate) > 0
                    ? imported.LastPlayDate
                    : entry.LastPlayDate;
                var newTimeOfDay = string.CompareOrdinal(imported.LastPlayTime, entry.LastPlayTime) > 0
                    ? imported.LastPlayTime
                    : entry.LastPlayTime;

                if (newCount == entry.TimesPlayed && newTime == entry.TotalPlayTime &&
                    string.Equals(newDate, entry.LastPlayDate, StringComparison.Ordinal) &&
                    string.Equals(newTimeOfDay, entry.LastPlayTime, StringComparison.Ordinal))
                {
                    if (isNew) changed++;
                    continue;
                }

                entry.TimesPlayed = newCount;
                entry.TotalPlayTime = newTime;
                entry.LastPlayDate = newDate;
                entry.LastPlayTime = newTimeOfDay;
                changed++;
            }
        }

        if (changed > 0) await SavePlayHistoryAsync();
        return changed;
    }

    /// <summary>
    ///     Records a play event for the given game. Increments play count and updates timestamps.
    ///     The database keys history by <c>(FileName, SystemName)</c>, so the same ROM path played
    ///     under two systems keeps two independent entries (WPF parity).
    /// </summary>
    public Task RecordPlayAsync(string filePath, string systemName, long playTimeSeconds = 0)
    {
        lock (_historyLock)
        {
            var entry = PlayHistoryList.FirstOrDefault(h =>
                string.Equals(h.FileName, filePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(h.SystemName, systemName, StringComparison.OrdinalIgnoreCase));

            if (entry is null)
            {
                entry = new PlayHistoryItem
                {
                    FileName = filePath,
                    SystemName = systemName
                };
                PlayHistoryList.Add(entry);
            }

            entry.TimesPlayed++;
            entry.TotalPlayTime += playTimeSeconds;
            var now = _timeProvider.GetLocalNow().DateTime;
            entry.LastPlayDate = now.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
            entry.LastPlayTime = now.ToString(IsoTimeFormat, CultureInfo.InvariantCulture);
        }

        return SavePlayHistoryAsync();
    }

    /// <summary>
    ///     Migrates old records that only contain filenames to full absolute paths
    ///     (legacy WPF history entries written before full-path recording). Runs once
    ///     at startup with the current system configuration.
    /// </summary>
    /// <param name="systemManagers">The configured systems used to resolve missing files.</param>
    /// <returns>A task representing the save operation (no-op when nothing changed).</returns>
    public async Task MigrateFilenamesToFullPathsAsync(List<SystemManagerConfig> systemManagers)
    {
        var needsSave = false;
        lock (_historyLock)
        {
            foreach (var item in PlayHistoryList)
            {
                // If the path is not rooted, it's an old "filename only" record
                if (Path.IsPathRooted(item.FileName)) continue;

                var system = systemManagers.FirstOrDefault(s =>
                    s.SystemName.Equals(item.SystemName, StringComparison.OrdinalIgnoreCase));
                if (system is null) continue;

                var resolvedPath = PathHelper.FindFileInSystemFolders(system.SystemFolders, item.FileName);
                if (!string.IsNullOrEmpty(resolvedPath))
                {
                    item.FileName = resolvedPath;
                    needsSave = true;
                }
            }
        }

        if (needsSave) await SavePlayHistoryAsync();
    }

    /// <summary>
    ///     Gets a dictionary keyed by <c>(FileName, SystemName)</c> for quick lookup. The
    ///     composite key matches the database primary key: the same ROM path played under
    ///     two systems keeps two entries, so a path-only lookup would show the wrong
    ///     system's counters (WPF parity). First entry wins on duplicates.
    /// </summary>
    public Dictionary<(string FileName, string SystemName), PlayHistoryItem> GetHistoryLookup()
    {
        lock (_historyLock)
        {
            try
            {
                var lookup = new Dictionary<(string FileName, string SystemName), PlayHistoryItem>(
                    HistoryKeyComparer.Instance);
                foreach (var history in PlayHistoryList)
                {
                    var key = (history.FileName ?? "", history.SystemName ?? "");
                    lookup.TryAdd(key, history);
                }

                return lookup;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Error building play history lookup; returning empty dictionary");
                return new Dictionary<(string FileName, string SystemName), PlayHistoryItem>(
                    HistoryKeyComparer.Instance);
            }
        }
    }

    /// <summary>
    ///     Migrates legacy date/time strings to the ISO formats used by new records.
    ///     WPF parity: old favorites/history files used the OS's short date/time format,
    ///     which made sorting and display inconsistent between regions.
    /// </summary>
    private bool MigrateOldDateFormats()
    {
        var needsSaving = false;
        foreach (var item in PlayHistoryList)
        {
            var isIsoDate = IsIsoDateFormat(item.LastPlayDate);
            var isIsoTime = IsIsoTimeFormat(item.LastPlayTime);
            if (isIsoDate && isIsoTime) continue;

            if (!TryParseAndConvertDate(item.LastPlayDate, item.LastPlayTime,
                    out var newDate, out var newTime))
            {
                continue;
            }

            item.LastPlayDate = newDate;
            item.LastPlayTime = newTime;
            needsSaving = true;
        }

        return needsSaving;
    }

    private static bool IsIsoDateFormat(string? dateStr)
    {
        return DateTime.TryParseExact(dateStr, IsoDateFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static bool IsIsoTimeFormat(string? timeStr)
    {
        return DateTime.TryParseExact(timeStr, IsoTimeFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private bool TryParseAndConvertDate(string? dateStr, string? timeStr,
        out string newDateStr, out string newTimeStr)
    {
        newDateStr = "";
        newTimeStr = "";
        dateStr ??= "";
        timeStr ??= "";

        try
        {
            if (DateTime.TryParseExact($"{dateStr} {timeStr}", $"{IsoDateFormat} {IsoTimeFormat}",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime))
            {
                newDateStr = dateTime.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
                newTimeStr = dateTime.ToString(IsoTimeFormat, CultureInfo.InvariantCulture);
                return true;
            }

            string[] dateFormats =
            [
                "yyyy/MM/dd", "yyyy.MM.dd", "dd.MM.yyyy",
                "MM/dd/yyyy", "dd/MM/yyyy", "d", "D"
            ];
            foreach (var df in dateFormats)
            {
                if (DateTime.TryParseExact($"{dateStr} {timeStr}",
                        $"{df} {IsoTimeFormat}", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out dateTime))
                {
                    newDateStr = dateTime.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
                    newTimeStr = dateTime.ToString(IsoTimeFormat, CultureInfo.InvariantCulture);
                    return true;
                }
            }

            if (DateTime.TryParse($"{dateStr} {timeStr}",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out dateTime))
            {
                newDateStr = dateTime.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
                newTimeStr = dateTime.ToString(IsoTimeFormat, CultureInfo.InvariantCulture);
                return true;
            }

            foreach (var df in dateFormats)
            {
                if (!DateTime.TryParseExact(dateStr, df, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out dateTime))
                {
                    continue;
                }

                newDateStr = dateTime.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
                newTimeStr = TimeSpan.TryParse(timeStr, CultureInfo.InvariantCulture, out var timeSpan)
                    ? timeSpan.ToString(IsoTimeFormat, CultureInfo.InvariantCulture)
                    : "00:00:00";
                return true;
            }

            dateTime = _timeProvider.GetLocalNow().DateTime;
            newDateStr = dateTime.ToString(IsoDateFormat, CultureInfo.InvariantCulture);
            newTimeStr = dateTime.ToString(IsoTimeFormat, CultureInfo.InvariantCulture);
            _logger?.Information("Failed to parse date/time, using current time as fallback");
            return true;
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Error in date format migration");
            return false;
        }
    }

    /// <summary>
    ///     Case-insensitive comparer for the composite <c>(FileName, SystemName)</c> history key.
    /// </summary>
    private sealed class HistoryKeyComparer : IEqualityComparer<(string FileName, string SystemName)>
    {
        public static readonly HistoryKeyComparer Instance = new();

        public bool Equals((string FileName, string SystemName) x, (string FileName, string SystemName) y)
        {
            return string.Equals(x.FileName, y.FileName, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(x.SystemName, y.SystemName, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode((string FileName, string SystemName) obj)
        {
            var fileNameHash = StringComparer.OrdinalIgnoreCase.GetHashCode(obj.FileName ?? "");
            var systemNameHash = StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SystemName ?? "");
            return HashCode.Combine(fileNameHash, systemNameHash);
        }
    }
}