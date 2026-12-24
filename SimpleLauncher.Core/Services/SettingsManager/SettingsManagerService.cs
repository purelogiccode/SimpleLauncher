using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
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
    private readonly IUserDialogService _messageBox;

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
        ICredentialProtector credentialProtector, IUserDialogService? messageBox = null,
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

}
