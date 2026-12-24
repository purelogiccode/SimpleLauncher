using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.PlatformServices;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UsageStats;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

/// <summary>
///     ILauncherService implementation with file-type detection and strategy dispatch.
///     Handles: direct launch (.exe/.bat/.lnk/.url), archive pass-through/extraction,
///     ZIP mounting (RPCS3/ScummVM/XBLA), XISO mount (Cxbx), CHD mount (CHDMounter via Core).
///     Mirrors the original SimpleLauncher launch pipeline: argument fallback (ROM path append),
///     emulator pre-flight flags, real play-time measurement and emulator config injection.
/// </summary>
internal partial class LauncherService : ILauncherService
{
    private readonly AskAiToFixParameters _askAiToFixParameters;
    private readonly IEnumerable<IEmulatorConfigHandler> _configHandlers;
    private readonly IConfiguration _configuration;
    private readonly EmulatorExitAnalyzer _exitAnalyzer;
    private readonly IExtractionService _extractionService;
    private readonly GamePadController _gamePadController;
    private readonly IEnumerable<ILaunchStrategy> _launchStrategies;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly IMountChdFiles _mountChdFiles;
    private readonly IMountXisoFiles _mountXisoFiles;
    private readonly IMountZipFiles _mountZipFiles;
    private readonly PlayHistoryManager _playHistoryManager;
    private readonly EmulatorPreflightValidator _preflightValidator;
    private readonly SettingsManagerService _settings;
    private readonly Stats _stats;
    private readonly TimeProvider _timeProvider;

    public LauncherService(
        IUserDialogService messageBox,
        IEnumerable<IEmulatorConfigHandler> configHandlers,
        IConfiguration configuration,
        IExtractionService extractionService,
        IMountXisoFiles mountXisoFiles,
        IMountChdFiles mountChdFiles,
        IMountZipFiles mountZipFiles,
        AskAiToFixParameters askAiToFixParameters,
        SettingsManagerService settings,
        IEnumerable<ILaunchStrategy> launchStrategies,
        PlayHistoryManager playHistoryManager,
        Stats stats,
        GamePadController gamePadController,
        LocalizationService localization,
        ILogger logger,
        IExternalLinkService? externalLinks = null,
        TimeProvider? timeProvider = null)
    {
        _messageBox = messageBox;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? TimeProvider.System;
        externalLinks ??= new SystemExternalLinkService();
        _configHandlers = configHandlers;
        _configuration = configuration;
        _extractionService = extractionService;
        _mountXisoFiles = mountXisoFiles;
        _mountChdFiles = mountChdFiles;
        _mountZipFiles = mountZipFiles;
        _askAiToFixParameters = askAiToFixParameters;
        _settings = settings;
        _launchStrategies = launchStrategies.OrderBy(static s => s.Priority).ToList();
        _localization = localization;
        _exitAnalyzer = new EmulatorExitAnalyzer(configuration, _logger, messageBox, askAiToFixParameters,
            externalLinks);
        _preflightValidator = new EmulatorPreflightValidator(messageBox, askAiToFixParameters, _logger,
            externalLinks);

        _playHistoryManager = playHistoryManager;
        _stats = stats;
        _gamePadController = gamePadController;
    }

    /// <summary>
    ///     Real emulator run time of the last launch (from process start to exit).
    ///     Zero for shortcut launches (which do not wait for exit).
    /// </summary>
    public TimeSpan LastPlayTime { get; private set; }

    // Per-launch state flows through the async context so concurrent launches cannot
    // overwrite each other's "started" flag/timestamp. Every launch path that actually
    // starts a process calls MarkGameLaunchStarted(); the launch pipeline records play
    // history/stats when the process ran for more than 5 seconds.
    private readonly AsyncLocal<LaunchSession?> _currentLaunch = new();

    private LaunchSession GetOrCreateCurrentSession()
    {
        var session = _currentLaunch.Value;
        if (session is null)
        {
            session = new LaunchSession(_logger, _timeProvider);
            _currentLaunch.Value = session;
        }

        return session;
    }

    private void MarkGameLaunchStarted()
    {
        GetOrCreateCurrentSession().MarkStarted();
    }


    /// <summary>
    ///     Raised after a game has finished playing with a play time above the 5-second threshold.
    /// </summary>
    public event EventHandler<GamePlayedEventArgs>? GamePlayed;

    /// <summary>
    ///     Game launch pipeline entry point (port of the WPF GameLauncherService.HandleButtonClickAsync):
    ///     resolves the path, builds a <see cref="LaunchContext" />, runs light validation, and dispatches
    ///     to the first matching <see cref="ILaunchStrategy" /> (ascending priority, Default last).
    ///     Play-time tracking stays with <see cref="LastPlayTime" />.
    /// </summary>
    public async Task HandleButtonClickAsync(
        string filePath,
        string selectedEmulatorName,
        string selectedSystemName,
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string rawEmulatorParameters,
        IWindowContext windowContext,
        ILoadingState? loadingStateProvider,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 1. Create Context
        await using var launchSession = new LaunchSession(_logger, _timeProvider);
        _currentLaunch.Value = launchSession;

        var context = new LaunchContext
        {
            FilePath = filePath,
            ResolvedFilePath = PathHelper.ResolveRelativeToAppDirectory(filePath) ?? filePath,
            EmulatorName = selectedEmulatorName,
            SystemName = selectedSystemName,
            SystemManagerService = selectedSystemManager,
            EmulatorManager = selectedEmulatorManager,
            Parameters = rawEmulatorParameters,
            Settings = _settings,
            WindowContext = windowContext,
            LoadingState = loadingStateProvider,
            CancellationToken = cancellationToken
        };

        // Pause gamepad input while the emulator is running to prevent
        // mouse/scroll leaking to the desktop (mirrors the WPF app behavior).
        var wasGamePadRunning = _gamePadController.IsRunning;
        if (wasGamePadRunning) await _gamePadController.StopAsync();

        try
        {
            // 2. Validate SystemManagerService and Emulators before resolving
            if (context.SystemManagerService?.Emulators == null ||
                context.SystemManagerService.Emulators.Count == 0 ||
                context.EmulatorManager == null)
            {
                _logger.Warning("SystemManagerService or Emulators is null/empty when attempting to launch");
                await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(LogFilePath(), _logger);
                return;
            }

            // 3. Perform Validation (file exists — expected user condition, Information level)
            if (!await ValidateContextAsync(context)) return;

            // 4. Run configuration handlers BEFORE strategy dispatch (WPF parity).
            // WPF HandleButtonClickAsync runs the first matching handler for EVERY
            // launch — including direct .bat/.lnk/.url/.exe — and aborts the launch
            // when a handler returns false (e.g. the user cancelled the settings window).
            var configHandler = _configHandlers.FirstOrDefault(h =>
                h.IsMatch(context.EmulatorName, context.EmulatorManager?.EmulatorLocation ?? ""));
            if (configHandler != null)
            {
                loadingStateProvider?.SetLoadingState(true,
                    _localization.GetString("Configuringemulator", "Configuring emulator..."));
                try
                {
                    if (!await configHandler.HandleConfigurationAsync(context))
                    {
                        _logger.Information("Emulator config handler {Handler} aborted launch for {Emulator}",
                            configHandler.GetType().Name, context.EmulatorName);
                        return;
                    }
                }
                finally
                {
                    loadingStateProvider?.SetLoadingState(false);
                }
            }

            // 5. Select and execute the first matching strategy (ascending priority).
            // The inline dispatch inside LaunchRegularEmulatorAsync mirrors the WPF
            // Default/ZIP/XISO/CHD-mount strategies, so only strategies that previously
            // had no Avalonia handling (PBP conversion, DOSBox, Commander Genius,
            // CHD-to-CUE) can match before the Default fallback runs.
            // WPF parity: the overlay is owned here for the whole strategy execution so a
            // strategy that shows nothing still gets a loading state; strategies that take
            // their own show use a balanced nested pair.
            loadingStateProvider?.SetLoadingState(true);
            try
            {
                var strategy = _launchStrategies.FirstOrDefault(s => s.IsMatch(context));
                if (strategy == null)
                {
                    _logger.Warning(
                        "No launch strategy found for the context: SystemName='{System}', EmulatorName='{Emulator}', FilePath='{Path}'",
                        context.SystemName, context.EmulatorName, context.FilePath);
                    await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(LogFilePath(), _logger);
                    return;
                }

                await strategy.ExecuteAsync(context, this);
            }
            finally
            {
                loadingStateProvider?.SetLoadingState(false);
            }

            // WPF parity: record play history and stats for every launch path (regular
            // emulator, batch, executable, Commander Genius) once the process has run for
            // more than 5 seconds. The original game path is recorded, not a mounted or
            // extracted temporary path.
            var playTime = launchSession.Elapsed;
            if (launchSession.Started && playTime.TotalSeconds > 5)
            {
                await UpdateStatsAndPlayCountAsync(playTime, context.FilePath, context.SystemName,
                    context.EmulatorName, loadingStateProvider);
                GamePlayed?.Invoke(this, new GamePlayedEventArgs(context.FilePath, context.SystemName));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Information("Game launch preparation cancelled for {File}", context.FilePath);
            throw;
        }
        catch (Exception ex)
        {
            var detailedMessage = "Launch Pipeline Failed.\n" +
                                  $"Exception Type: {ex.GetType().FullName}\n" +
                                  $"SystemName: '{context.SystemName ?? "null"}'\n" +
                                  $"EmulatorName: '{context.EmulatorName ?? "null"}'\n" +
                                  $"FilePath: '{context.FilePath ?? "null"}'\n" +
                                  $"ResolvedFilePath: '{context.ResolvedFilePath ?? "null"}'";
            _logger.Error(ex, detailedMessage);
            await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
        }
        finally
        {
            if (wasGamePadRunning) await _gamePadController.StartAsync();
        }
    }

    private async Task<bool> ValidateContextAsync(LaunchContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ResolvedFilePath))
        {
            _logger.Warning("Resolved file path is empty");
            await _messageBox.FilePathIsInvalidAsync(LogFilePath(), _logger);
            return false;
        }

        var standardPath = context.ResolvedFilePath;
        var longPath = PathHelper.GetLongPath(standardPath);

        // Check both standard and long path formats for maximum compatibility (>260 char paths)
        var standardFileExists = File.Exists(standardPath);
        var longFileExists = File.Exists(longPath);
        var standardDirExists = Directory.Exists(standardPath);
        var longDirExists = Directory.Exists(longPath);

        var fileExists = standardFileExists || longFileExists;
        var directoryExists = standardDirExists || longDirExists;

        // If file doesn't exist, try Unicode normalization variations.
        // This handles cases where filenames have different normalization forms (NFC vs NFD),
        // commonly occurring when files are created on different operating systems (macOS vs Windows).
        string? normalizedPath = null;
        if (!fileExists && !directoryExists)
        {
            normalizedPath = PathHelper.TryFindFileWithNormalizedPath(standardPath);
            if (!string.IsNullOrEmpty(normalizedPath))
            {
                fileExists = true;
                context.ResolvedFilePath = normalizedPath;
                _logger.Debug("[ValidateContextAsync] Found file using Unicode normalization: {Path}", normalizedPath);
            }
        }

        if (!fileExists && !directoryExists)
        {
            var msg = $"File not found: {context.ResolvedFilePath}";

            // OneDrive-specific guidance: cloud-only placeholders and unsynced folders are
            // the most common cause of "file not found" for otherwise valid library entries.
            if (context.ResolvedFilePath.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            {
                var parentDir = Path.GetDirectoryName(context.ResolvedFilePath);
                var oneDriveFolderExists = !string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir);
                msg += oneDriveFolderExists
                    ? "\nThe file is in a OneDrive folder but could not be found. " +
                      "Ensure the file is synced and downloaded to your device. " +
                      "Right-click the file in File Explorer and select 'Always keep on this device'."
                    : "\nThe parent OneDrive folder does not exist or is not accessible. " +
                      "Ensure OneDrive is signed in and synced, and that the folder is available on this device.";
            }

            // Expected condition: the game entry is stale (file deleted/moved since the list
            // was loaded) and the user is already notified via the message box — not a bug report.
            _logger.Information(new FileNotFoundException(msg), msg);
            await _messageBox.FilePathIsInvalidAsync(LogFilePath(), _logger);
            return false;
        }

        // Detect path format mismatch (exists in one format but not the other).
        // Helps identify Unicode normalization or path handling issues; logged for developer
        // investigation but does not block the launch.
        if (standardFileExists != longFileExists || standardDirExists != longDirExists)
        {
            _logger.Debug(
                "Path validation mismatch detected:\n" +
                "  Original Path: {Original}\n" +
                "  Resolved Path: {Resolved}\n" +
                "  Long Path: {Long}\n" +
                "  Normalized Path Found: {Normalized}\n" +
                "  Standard File.Exists: {StdFile}, Long Path File.Exists: {LongFile}\n" +
                "  Standard Directory.Exists: {StdDir}, Long Path Directory.Exists: {LongDir}\n" +
                "  This may indicate a Unicode normalization or path handling issue",
                context.FilePath, standardPath, longPath, normalizedPath ?? "N/A",
                standardFileExists, longFileExists, standardDirExists, longDirExists);

            _logger.Error(
                "Path validation mismatch detected:\n" +
                "  Original Path: {Original}\n" +
                "  Resolved Path: {Resolved}\n" +
                "  Long Path: {Long}\n" +
                "  Normalized Path Found: {Normalized}\n" +
                "  Standard File.Exists: {StdFile}, Long Path File.Exists: {LongFile}\n" +
                "  Standard Directory.Exists: {StdDir}, Long Path Directory.Exists: {LongDir}\n" +
                "  This may indicate a Unicode normalization or path handling issue",
                context.FilePath, standardPath, longPath, normalizedPath ?? "N/A",
                standardFileExists, longFileExists, standardDirExists, longDirExists);
        }

        if (string.IsNullOrWhiteSpace(context.EmulatorName))
        {
            _logger.Warning("Emulator name is empty");
            await _messageBox.CouldNotLaunchGameAsync(LogFilePath(), _logger);
            return false;
        }

        // Add the GroupByFolder check
        if (context.SystemManagerService is { GroupByFolder: true })
        {
            var emulatorName = context.EmulatorName;
            var emulatorLocation = context.EmulatorManager?.EmulatorLocation ?? "";

            var isMame = PathHelper.IsMameFamilyEmulator(emulatorName, emulatorLocation);

            var isDosBox = emulatorName.Contains("DOSBox", StringComparison.OrdinalIgnoreCase) ||
                           emulatorLocation.Contains("dosbox", StringComparison.OrdinalIgnoreCase);

            if (!isMame && !isDosBox)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("TheGroupFilesbyFolderoptionisonlycompatiblewith", "CompatibilityWarning"));
                return false;
            }
        }

        return true;
    }

    private string LogFilePath()
    {
        return PathHelper.ResolveLogFilePath(_configuration);
    }


}
