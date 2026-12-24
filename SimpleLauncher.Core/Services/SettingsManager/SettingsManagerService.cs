using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.FileSystem;
using SimpleLauncher.Core.Services.SettingsManager.EmulatorSettings;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     Manages application and emulator settings, providing thread-safe load/save operations against an XML configuration
///     file.
/// </summary>
public partial class SettingsManagerService : IDisposable
{
    /// <summary>Gets or sets the default horizontal dead zone value.</summary>
    public const float DefaultDeadZoneX = 0.05f;

    /// <summary>Gets or sets the default vertical dead zone value.</summary>
    public const float DefaultDeadZoneY = 0.02f;

    private const string DefaultSettingsFilePath = "settings.xml";
    private const string DefaultNotificationSoundFileName = "click.mp3";
    private const string EncryptedPrefix = "DPAPI:";
    private readonly IAppDataStore _appDataStore;
    private readonly IConfiguration _configuration;
    private readonly ICredentialProtector _credentialProtector;

    private readonly DataFileLocation _fileLocation;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;

    /// <summary>
    ///     Gets whether this instance persists to the unified SQLite database
    ///     (<c>settings.dat</c> in AppData) instead of the legacy <c>settings.xml</c>.
    ///     Opt-in per app: both the WPF and the Avalonia app pass <c>true</c>; the default
    ///     <c>false</c> keeps the legacy XML backend (used by tests and the migrator).
    /// </summary>
    public bool UseUnifiedDatabase { get; }

    private readonly ReaderWriterLockSlim _settingsLock = new(LockRecursionPolicy.SupportsRecursion);

    // AV-24: serializes concurrent SaveAsync calls. Every save snapshots under
    // the read lock but shares one temp path for the atomic write+move — without
    // serialization overlapping saves interleave temp writes and the loser can
    // overwrite a newer snapshot (lost toggles) or fail the move mid-shutdown.
    private readonly SemaphoreSlim _saveSemaphore = new(1, 1);

    // Set when settings.dat exists but could not be read (lock, sharing violation, I/O
    // error). Saves are suppressed for the rest of the session so an in-memory defaults
    // snapshot can never replace the user's still-valid database (CORE-SETTINGS-01).
    private volatile bool _databaseUnavailable;

    private static readonly AsyncLocal<string?> SettingsFilePathOverrideValue = new();

    /// <summary>
    ///     Test seam: when set, the legacy settings file resolves to this path instead of the
    ///     real <c>settings.xml</c>. Lets tests verify the XML fallback without touching user
    ///     data. Production code never sets this (stays null). Flows with the current async
    ///     context so parallel tests cannot redirect each other.
    /// </summary>
    internal static string? SettingsFilePathOverride
    {
        get => SettingsFilePathOverrideValue.Value;
        set => SettingsFilePathOverrideValue.Value = value;
    }

    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the SettingsManagerService with the specified dependencies.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logErrors">The logger for error reporting.</param>
    /// <param name="credentialProtector">The credential protector for sensitive values.</param>
    /// <param name="messageBox">The message-box service (optional).</param>
    /// <param name="useUnifiedDatabase">
    ///     When true, settings persist to the unified SQLite database (<c>settings.dat</c> in AppData)
    ///     instead of the legacy <c>settings.xml</c>. Both the WPF and the Avalonia app opt in.
    /// </param>
    /// <param name="appDataStore">
    ///     Optional unified-database storage boundary; defaults to the SQLite-backed store.
    /// </param>
    public SettingsManagerService(IConfiguration configuration, ILogger logErrors,
        ICredentialProtector credentialProtector, IMessageBoxLibraryService? messageBox = null,
        bool useUnifiedDatabase = false, IAppDataStore? appDataStore = null)
    {
        _appDataStore = appDataStore ?? new UnifiedSettingsDatabaseStore();
        _configuration = configuration;
        _logger = logErrors;
        _credentialProtector = credentialProtector;
        _messageBox = messageBox!;
        UseUnifiedDatabase = useUnifiedDatabase;
        _fileLocation = new DataFileLocation(SettingsFilePathOverride ?? DefaultSettingsFilePath, _logger);

        VideoUrl = configuration.GetValue<string>("Urls:YouTubeSearch") ??
                   "https://www.youtube.com/results?search_query=";
        InfoUrl = configuration.GetValue<string>("Urls:IgdbSearch") ?? "https://www.igdb.com/search?q=";
    }

    // Application Settings
    /// <summary>Gets or sets the thumbnail size in pixels for game grid items.</summary>
    public int ThumbnailSize { get; set; } = 250;

    /// <summary>Gets or sets the thumbnail size in pixels for system list items.</summary>
    public int ThumbnailSizeForSystem { get; set; } = 50;

    /// <summary>Gets or sets the number of games displayed per page.</summary>
    public int GamesPerPage { get; set; } = 200;

    /// <summary>Gets or sets the game visibility filter (e.g., "ShowAll", "ShowWithCover").</summary>
    public string ShowGames { get; set; } = "ShowAll";

    /// <summary>Gets or sets the view mode (e.g., "GridView", "ListView").</summary>
    public string ViewMode { get; set; } = "GridView";

    /// <summary>Gets or sets whether gamepad navigation is enabled.</summary>
    public bool EnableGamePadNavigation { get; set; }

    /// <summary>Gets or sets the URL template for video search links.</summary>
    public string VideoUrl { get; set; }

    /// <summary>Gets or sets the URL template for information search links.</summary>
    public string InfoUrl { get; set; }

    /// <summary>Gets or sets the base UI theme (e.g., "Light", "Dark").</summary>
    public string BaseTheme { get; set; } = "Dark";

    /// <summary>Gets or sets the accent color name (e.g., "Blue", "Amber").</summary>
    public string AccentColor { get; set; } = "Blue";

    /// <summary>Gets or sets the style variant name.</summary>
    public string StyleVariant { get; set; } = "Default";

    /// <summary>Gets or sets the UI language code (e.g., "en").</summary>
    public string Language { get; set; } = "en";

    /// <summary>Gets or sets the horizontal gamepad dead zone threshold.</summary>
    public float DeadZoneX { get; set; } = DefaultDeadZoneX;

    /// <summary>Gets or sets the vertical gamepad dead zone threshold.</summary>
    public float DeadZoneY { get; set; } = DefaultDeadZoneY;

    /// <summary>Gets or sets the button aspect ratio for the game grid (e.g., "Square", "Wider").</summary>
    public string ButtonAspectRatio { get; set; } = "Square";

    /// <summary>Gets or sets how filenames are displayed (e.g., "Original", "CleanUp", "NoFilename").</summary>
    public string FilenameDisplayMode { get; set; } = "Original";

    /// <summary>Gets or sets whether the machine/system name is displayed on game items.</summary>
    public bool DisplayMachineName { get; set; }

    /// <summary>Gets or sets the font size for filenames (e.g., "Small", "Normal", "Big").</summary>
    public string FilenameFontSize { get; set; } = "Normal";

    /// <summary>Gets or sets the font size for machine names (e.g., "Small", "Normal", "Big").</summary>
    public string MachineNameFontSize { get; set; } = "Normal";

    /// <summary>Gets or sets whether fuzzy matching is used for image and name lookups.</summary>
    public bool EnableFuzzyMatching { get; set; } = true;

    /// <summary>Gets or sets the Jaro-Winkler similarity threshold for fuzzy matching (0.0–1.0).</summary>
    public double FuzzyMatchingThreshold { get; set; } = 0.80;

    /// <summary>
    ///     Gets or sets whether parenthetical annotations (e.g. region, language) are stripped from filenames before
    ///     matching images.
    /// </summary>
    public bool EnableAnnotationStripping { get; set; } = true;

    /// <summary>Gets or sets whether notification sounds are enabled.</summary>
    public bool EnableNotificationSound { get; set; } = true;

    /// <summary>Gets or sets the custom notification sound file path.</summary>
    public string CustomNotificationSoundFile { get; set; } = DefaultNotificationSoundFileName;

    /// <summary>Gets or sets the RetroAchievements username.</summary>
    public string RaUsername { get; set; } = "";

    /// <summary>Gets or sets the RetroAchievements API key.</summary>
    public string RaApiKey { get; set; } = "";

    /// <summary>Gets or sets the RetroAchievements password.</summary>
    public string RaPassword { get; set; } = "";

    /// <summary>Gets or sets the RetroAchievements token.</summary>
    public string RaToken { get; set; } = "";

    /// <summary>Gets or sets whether the RetroAchievements overlay button is visible.</summary>
    public bool OverlayRetroAchievementButton { get; set; }

    /// <summary>Gets or sets whether the open video overlay button is visible.</summary>
    public bool OverlayOpenVideoButton { get; set; } = true;

    /// <summary>Gets or sets whether the open info overlay button is visible.</summary>
    public bool OverlayOpenInfoButton { get; set; }

    /// <summary>Gets or sets whether the additional system folders section is expanded.</summary>
    public bool AdditionalSystemFoldersExpanded { get; set; } = true;

    /// <summary>Gets or sets whether emulator slot 1 settings are expanded.</summary>
    public bool Emulator1Expanded { get; set; } = true;

    /// <summary>Gets or sets whether emulator slot 2 settings are expanded.</summary>
    public bool Emulator2Expanded { get; set; } = true;

    /// <summary>Gets or sets whether emulator slot 3 settings are expanded.</summary>
    public bool Emulator3Expanded { get; set; } = true;

    /// <summary>Gets or sets whether emulator slot 4 settings are expanded.</summary>
    public bool Emulator4Expanded { get; set; } = true;

    /// <summary>Gets or sets whether emulator slot 5 settings are expanded.</summary>
    public bool Emulator5Expanded { get; set; } = true;

    /// <summary>Gets or sets the list of per-system play time records.</summary>
    public IList<SystemPlayTime> SystemPlayTimes { get; set; } = [];

    // Emulator Settings (composition)
    /// <summary>Gets or sets the Ares emulator configuration.</summary>
    public AresSettings Ares { get; set; } = new();

    /// <summary>Gets or sets the Azahar emulator configuration.</summary>
    public AzaharSettings Azahar { get; set; } = new();

    /// <summary>Gets or sets the BlastEm emulator configuration.</summary>
    public BlastemSettings Blastem { get; set; } = new();

    /// <summary>Gets or sets the Cemu emulator configuration.</summary>
    public CemuSettings Cemu { get; set; } = new();

    /// <summary>Gets or sets the Daphne emulator configuration.</summary>
    public DaphneSettings Daphne { get; set; } = new();

    /// <summary>Gets or sets the Dolphin emulator configuration.</summary>
    public DolphinSettings Dolphin { get; set; } = new();

    /// <summary>Gets or sets the DuckStation emulator configuration.</summary>
    public DuckStationSettings DuckStation { get; set; } = new();

    /// <summary>Gets or sets the Flycast emulator configuration.</summary>
    public FlycastSettings Flycast { get; set; } = new();

    /// <summary>Gets or sets the MAME emulator configuration.</summary>
    public MameSettings Mame { get; set; } = new();

    /// <summary>Gets or sets the Mednafen emulator configuration.</summary>
    public MednafenSettings Mednafen { get; set; } = new();

    /// <summary>Gets or sets the Mesen emulator configuration.</summary>
    public MesenSettings Mesen { get; set; } = new();

    /// <summary>Gets or sets the PCSX2 emulator configuration.</summary>
    public Pcsx2Settings Pcsx2 { get; set; } = new();

    /// <summary>Gets or sets the Raine emulator configuration.</summary>
    public RaineSettings Raine { get; set; } = new();

    /// <summary>Gets or sets the Redream emulator configuration.</summary>
    public RedreamSettings Redream { get; set; } = new();

    /// <summary>Gets or sets the RetroArch emulator configuration.</summary>
    public RetroArchSettings RetroArch { get; set; } = new();

    /// <summary>Gets or sets the RPCS3 emulator configuration.</summary>
    public Rpcs3Settings Rpcs3 { get; set; } = new();

    /// <summary>Gets or sets the Sega Model 2 emulator configuration.</summary>
    public SegaModel2Settings SegaModel2 { get; set; } = new();

    /// <summary>Gets or sets the Stella emulator configuration.</summary>
    public StellaSettings Stella { get; set; } = new();

    /// <summary>Gets or sets the Supermodel emulator configuration.</summary>
    public SupermodelSettings Supermodel { get; set; } = new();

    /// <summary>Gets or sets the Xenia emulator configuration.</summary>
    public XeniaSettings Xenia { get; set; } = new();

    /// <summary>Gets or sets the Yumir emulator configuration.</summary>
    public YumirSettings Yumir { get; set; } = new();

    /// <summary>Gets whether the settings file is stored in portable mode (next to the executable).</summary>
    public bool IsPortableMode => _fileLocation.IsPortableMode;

    /// <summary>
    ///     Releases resources used by the SettingsManagerService.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;

        _settingsLock?.Dispose();
        _saveSemaphore?.Dispose();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     Loads settings from an explicit legacy XML file path without side effects.
    ///     Used by the one-time legacy migration (test seam: arbitrary folders).
    ///     When the file is missing or corrupt the current values are kept and no
    ///     file is created (unlike <see cref="Load" />).
    /// </summary>
    /// <returns>
    ///     True when the file existed and was parsed; false when it is missing or unreadable
    ///     (callers must not treat the untouched defaults as user data in that case).
    /// </returns>
    internal bool LoadFromLegacyFile(string path)
    {
        XElement? settings = null;

        if (File.Exists(path))
        {
            try
            {
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using var reader = XmlReader.Create(path, readerSettings);
                settings = XElement.Load(reader);
            }
            catch (Exception ex)
            {
                // Expected user-data condition (a corrupt legacy file simply imports as
                // empty): Information level so it is never reported as a bug.
                _logger.Information(ex, "Error loading legacy settings file '{Path}'", path);
            }
        }

        if (settings is null)
            return false;

        _settingsLock.EnterWriteLock();
        try
        {
            LoadFromXml(settings);
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }

        return true;
    }

    private string EncryptString(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return plainText;

        try
        {
            return _credentialProtector.Protect(plainText);
        }
        catch (Exception ex)
        {
            // Security-relevant: the credential would previously be persisted in plain text
            // without any indication. Log at Warning (a genuine DPAPI/environment failure, not
            // an expected user condition) and refuse to persist it unencrypted.
            _logger.Warning(ex,
                "Credential protection failed; the credential will not be persisted in plain text");
            return string.Empty;
        }
    }

    private string DecryptString(string storedValue)
    {
        if (string.IsNullOrEmpty(storedValue)) return storedValue;

        if (storedValue.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
        {
            var legacyValue = storedValue[EncryptedPrefix.Length..];
            try
            {
                // Unprotect returns null when the blob cannot be decrypted (different
                // user/machine, corruption). Fall back to the raw value instead of
                // returning null: callers would otherwise load "" and the next save would
                // permanently erase a credential that was merely unreadable here.
                return _credentialProtector.Unprotect(legacyValue) ?? legacyValue;
            }
            catch
            {
                return legacyValue;
            }
        }

        try
        {
            return _credentialProtector.Unprotect(storedValue) ?? storedValue;
        }
        catch
        {
            return storedValue;
        }
    }

    /// <summary>
    ///     Loads settings, applying defaults if no persisted state exists.
    ///     In unified-database mode this reads <c>settings.dat</c> (falling back to the legacy
    ///     <c>settings.xml</c> when the database does not exist yet so the migrator can import it);
    ///     otherwise it reads the legacy <c>settings.xml</c> exactly as before.
    /// </summary>
    public void Load()
    {
        // A blocked/missing native SQLite library disables the unified database for this
        // session (bugs 71022-71040): read the legacy settings.xml / defaults instead of
        // failing every read and save, and never report an expected environment condition.
        if (UseUnifiedDatabase && _appDataStore.IsNativeLibraryAvailable(_logger))
        {
            var dbPath = _appDataStore.GetDatabasePath();
            var state = _appDataStore.GetFileState(dbPath, out _, out var readError, _logger);

            if (state == DatabaseFileState.Valid)
            {
                try
                {
                    LoadFromDatabase();
                    _databaseUnavailable = false;
                    return;
                }
                catch (NewerSchemaVersionException ex)
                {
                    // Another process upgraded the schema between the probe and the load:
                    // keep the newer file untouched and fall through to the legacy/default
                    // path (all saves will be refused by EnsureCreated).
                    _logger.Information(ex,
                        "The unified settings database now uses a newer schema; leaving it untouched");
                }
                catch (Exception ex)
                {
                    // A database that validated but failed to load is an environment failure
                    // (or a race with another process). Preserve a copy and keep the file
                    // untouched for this session instead of resetting defaults over it.
                    TryPreserveUnreadableSettingsFile(dbPath);
                    _databaseUnavailable = true;
                    _logger.Information(ex,
                        "Error loading settings from the unified database; keeping the database untouched");
                    return;
                }
            }
            else if (state == DatabaseFileState.Unreadable)
            {
                // Never call SetDefaultsAndSave here: the defaults save would DELETE the
                // user's AppSettings/EmulatorSettings/SystemPlayTimes rows. Run with the
                // in-memory defaults, suppress persistence and leave the file intact.
                TryPreserveUnreadableSettingsFile(dbPath);
                _databaseUnavailable = true;
                _logger.Information(readError,
                    "The unified settings database is currently unreadable; using in-memory defaults for this session and leaving the database untouched");
                return;
            }

            // A missing, corrupt or newer-schema database falls through to the legacy
            // file / defaults path. EnsureCreated quarantines a genuinely corrupt file or
            // refuses a newer schema when saving, so valid data is never overwritten.
        }

        XElement? settings = null;

        // Read from disk without holding any lock — disk I/O is slow and
        // does not mutate shared state, so concurrent readers are unaffected.
        if (File.Exists(_fileLocation.FilePath))
        {
            try
            {
                // Harden against XXE: prohibit DTDs and external resolution, matching
                // SystemConfigurationWriterService and EasyModeManager (CORE-27).
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using var reader = XmlReader.Create(_fileLocation.FilePath, readerSettings);
                settings = XElement.Load(reader);
            }
            catch (Exception ex)
            {
                // Corrupt/unsupported settings.xml is user data failing, not app code:
                // Information level (never a bug report), and keep a recoverable copy before
                // SetDefaultsAndSave below replaces the file.
                TryPreserveUnreadableSettingsFile(_fileLocation.FilePath);
                _logger.Information(ex, "Error loading settings.xml");
            }
        }

        // Take a write lock only for the in-memory property updates.
        _settingsLock.EnterWriteLock();
        try
        {
            if (settings != null)
                LoadFromXml(settings);
            else
                SetDefaultsAndSave();
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

    /// <summary>
    ///     Copies an unreadable settings file aside before a defaults save can overwrite it.
    ///     Best effort: failing to preserve the copy must never block startup.
    /// </summary>
    private void TryPreserveUnreadableSettingsFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;

            var backupPath = $"{path}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
            File.Copy(path, backupPath, false);
            _logger.Information("Preserved the unreadable settings file as {BackupPath}", backupPath);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not preserve the unreadable settings file {Path}", path);
        }
    }

    private void CopyFrom(SettingsManagerService other)
    {
        ArgumentNullException.ThrowIfNull(other);

        // Application Settings
        ThumbnailSize = other.ThumbnailSize;
        ThumbnailSizeForSystem = other.ThumbnailSizeForSystem;
        GamesPerPage = other.GamesPerPage;
        ShowGames = other.ShowGames;
        ViewMode = other.ViewMode;
        EnableGamePadNavigation = other.EnableGamePadNavigation;
        VideoUrl = other.VideoUrl;
        InfoUrl = other.InfoUrl;
        BaseTheme = other.BaseTheme;
        AccentColor = other.AccentColor;
        StyleVariant = other.StyleVariant;
        Language = other.Language;
        DeadZoneX = other.DeadZoneX;
        DeadZoneY = other.DeadZoneY;
        ButtonAspectRatio = other.ButtonAspectRatio;
        FilenameDisplayMode = other.FilenameDisplayMode;
        DisplayMachineName = other.DisplayMachineName;
        FilenameFontSize = other.FilenameFontSize;
        MachineNameFontSize = other.MachineNameFontSize;
        EnableFuzzyMatching = other.EnableFuzzyMatching;
        FuzzyMatchingThreshold = other.FuzzyMatchingThreshold;
        EnableAnnotationStripping = other.EnableAnnotationStripping;
        EnableNotificationSound = other.EnableNotificationSound;
        CustomNotificationSoundFile = other.CustomNotificationSoundFile;
        RaUsername = other.RaUsername;
        RaApiKey = other.RaApiKey;
        RaPassword = other.RaPassword;
        RaToken = other.RaToken;
        OverlayRetroAchievementButton = other.OverlayRetroAchievementButton;
        OverlayOpenVideoButton = other.OverlayOpenVideoButton;
        OverlayOpenInfoButton = other.OverlayOpenInfoButton;
        AdditionalSystemFoldersExpanded = other.AdditionalSystemFoldersExpanded;
        Emulator1Expanded = other.Emulator1Expanded;
        Emulator2Expanded = other.Emulator2Expanded;
        Emulator3Expanded = other.Emulator3Expanded;
        Emulator4Expanded = other.Emulator4Expanded;
        Emulator5Expanded = other.Emulator5Expanded;

        SystemPlayTimes = other.SystemPlayTimes?
            .Select(static pt => new SystemPlayTime
                { SystemName = pt.SystemName, PlayTimeSeconds = pt.PlayTimeSeconds })
            .ToList() ?? [];

        // Emulator Settings (delegate to each emulator's CopyFrom)
        Ares.CopyFrom(other.Ares);
        Azahar.CopyFrom(other.Azahar);
        Blastem.CopyFrom(other.Blastem);
        Cemu.CopyFrom(other.Cemu);
        Daphne.CopyFrom(other.Daphne);
        Dolphin.CopyFrom(other.Dolphin);
        DuckStation.CopyFrom(other.DuckStation);
        Flycast.CopyFrom(other.Flycast);
        Mame.CopyFrom(other.Mame);
        Mednafen.CopyFrom(other.Mednafen);
        Mesen.CopyFrom(other.Mesen);
        Pcsx2.CopyFrom(other.Pcsx2);
        Raine.CopyFrom(other.Raine);
        Redream.CopyFrom(other.Redream);
        RetroArch.CopyFrom(other.RetroArch);
        Rpcs3.CopyFrom(other.Rpcs3);
        SegaModel2.CopyFrom(other.SegaModel2);
        Stella.CopyFrom(other.Stella);
        Supermodel.CopyFrom(other.Supermodel);
        Xenia.CopyFrom(other.Xenia);
        Yumir.CopyFrom(other.Yumir);
    }

    /// <summary>
    ///     Asynchronously saves the current settings to the XML configuration file with retry logic.
    ///     Concurrent calls are serialized (AV-24) so overlapping saves can neither
    ///     interleave on the shared temp path nor overwrite a newer snapshot.
    /// </summary>
    public Task SaveAsync()
    {
        return Task.Run(async () =>
        {
            SettingsManagerService? snapshot = null;
            try
            {
                try
                {
                    await _saveSemaphore.WaitAsync();
                }
                catch (ObjectDisposedException)
                {
                    return; // Service is shutting down; the save cannot proceed.
                }

                try
                {
                    // Capture the snapshot AFTER acquiring the save gate. Capturing it in
                    // the caller let two overlapping saves reach the gate out of order and
                    // persist the older snapshot last; capturing here always writes the
                    // state as it is once the previous save has finished.
                    try
                    {
                        _settingsLock.EnterReadLock();
                        try
                        {
                            snapshot = new SettingsManagerService(_configuration, _logger, _credentialProtector,
                                _messageBox, UseUnifiedDatabase, _appDataStore);
                            snapshot.CopyFrom(this);
                        }
                        finally
                        {
                            _settingsLock.ExitReadLock();
                        }
                    }
                    catch (Exception ex) when (ex is ObjectDisposedException or SynchronizationLockException)
                    {
                        return; // Service disposed while the save was waiting for the gate.
                    }

                    await WriteSnapshotAsync(snapshot);
                }
                catch (Exception ex) when (_appDataStore.IsExpectedEnvironmentFailure(ex))
                {
                    // Settings persistence is best-effort and usually fire-and-forget:
                    // never let a failed background save fault the returned task (it would
                    // surface later as an unobserved task exception / bug report). A
                    // read-only, locked, or newer-schema settings.dat is an environment
                    // issue, not a bug — and so is a blocked/missing native SQLite library
                    // (bugs 71022-71040).
                    _logger.Information(ex, "Failed to save settings");
                }
                catch (Exception ex)
                {
                    // Unexpected errors (serialization, programming bugs) stay visible.
                    _logger.Error(ex, "Failed to save settings");
                }
                finally
                {
                    try
                    {
                        _saveSemaphore.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Disposed mid-save during shutdown — nothing left to release to.
                    }
                }
            }
            finally
            {
                // The snapshot owns its own ReaderWriterLockSlim/SemaphoreSlim instances;
                // disposing it here (on every path, including the shutdown early-return)
                // avoids leaking a disposable service per save.
                snapshot?.Dispose();
            }
        });
    }

    private async Task WriteSnapshotAsync(SettingsManagerService snapshot)
    {
        // The unified database is skipped when the native SQLite library cannot be loaded
        // (bugs 71022-71040): fall through to the legacy settings.xml path so this session's
        // settings still persist instead of being lost on every save.
        if (snapshot.UseUnifiedDatabase && _appDataStore.IsNativeLibraryAvailable(_logger))
        {
            if (_databaseUnavailable)
            {
                // The database existed but could not be read at startup. Writing this
                // session's defaults snapshot would replace the user's real settings, so
                // leave the file untouched until the next launch can read it again.
                _logger.Information(
                    "Skipping settings save: the unified settings database was unreadable at startup and is left untouched");
                return;
            }

            try
            {
                await Task.Run(() => snapshot.SaveToDatabase());
                return;
            }
            catch (Exception ex) when (_appDataStore.IsNativeLibraryUnavailable(ex))
            {
                // The native provider failed after the probe: log once at Information and
                // fall through to settings.xml so the settings are not lost.
                _logger.Information(ex,
                    "The native SQLite library is unavailable; saving the settings to settings.xml instead");
            }
        }

        var root = BuildXElement(snapshot);

        byte[] xmlBytes;
        using (var ms = new MemoryStream())
        {
            root.Save(ms);
            xmlBytes = ms.ToArray();
        }

        if (xmlBytes.Length == 0) throw new InvalidOperationException("Generated settings XML is empty.");

        Exception? lastException;
        var attemptedFallback = false;
        while (true)
        {
            try
            {
                await AtomicFileWriter.WriteAllBytesAsync(_fileLocation.FilePath, xmlBytes);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                lastException = ex;

                if (!attemptedFallback && IsPortableMode)
                {
                    attemptedFallback = true;
                    try
                    {
                        if (_fileLocation.TryFallbackToLocalAppData()) continue;
                    }
                    catch
                    {
                        // Fallback failed
                    }
                }

                break;
            }
            catch (Exception ex)
            {
                lastException = ex;
                break;
            }
        }

        _logger.Error(lastException, "Error saving settings.xml");
        if (_messageBox != null) await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
    }

    /// <summary>
    ///     Resets all settings to their default values.
    /// </summary>
    public void ResetToDefaults()
    {
        _settingsLock.EnterWriteLock();
        try
        {
            ResetToDefaultsLocked();
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

}
