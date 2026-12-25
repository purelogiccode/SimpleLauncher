using System.Net.Security;
using System.Security.Authentication;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BugReportApiSink = SimpleLauncher.Core.Services.DebugAndBugReport.BugReportApiSink;
using Polly;
using SimpleLauncher.Avalonia.InjectConfigWindows;
using SimpleLauncher.Avalonia.Interfaces;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Avalonia.Services.ContextMenus;
using SimpleLauncher.Avalonia.Services.DisplaySystemInfo;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.FrontendImport;
using SimpleLauncher.Avalonia.Services.GameCards;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.GameLauncher.Handlers;
using SimpleLauncher.Avalonia.Services.GamePad;
using SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;
using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Avalonia.Services.InjectEmulatorConfig;
using SimpleLauncher.Avalonia.Services.LoadingOverlay;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.QuitOrReinstall;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Avalonia.Services.SystemImageResolver;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.Services.SystemSelection;
using SimpleLauncher.Avalonia.Services.SystemSelectionOrchestrator;
using SimpleLauncher.Core.Services.CoverCatalog;
using SimpleLauncher.Avalonia.Services.TrayIcon;
using SimpleLauncher.Avalonia.Services.UIReset;
using SimpleLauncher.Avalonia.Services.UpdateStatusBar;
using SimpleLauncher.Avalonia.Services.WindowBounds;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.CheckForFileLock;
using SimpleLauncher.Core.Services.CleanAndDeleteFiles;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.Converters;
using SimpleLauncher.Core.Services.DownloadService;
using SimpleLauncher.Core.Services.EasyMode;
using SimpleLauncher.Core.Services.ExtractFiles;
using SimpleLauncher.Core.Services.FindCoverImage;
using SimpleLauncher.Core.Services.FirstRun;
using SimpleLauncher.Core.Services.FrontendImport;
using SimpleLauncher.Core.Services.GameFileWatcher;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.GetListOfFiles;
using SimpleLauncher.Core.Services.MameData;
using SimpleLauncher.Core.Services.ParameterResolver;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.RetroAchievements;
using SimpleLauncher.Core.Services.SanitizeInputString;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.SystemConfiguration;
using SimpleLauncher.Core.Services.UnifiedSettings;
using SimpleLauncher.Core.Services.UsageStats;
using SimpleLauncher.Core.Services.PlatformServices;
using IApplicationLifetime = SimpleLauncher.Core.Interfaces.IApplicationLifetime;
using IResourceProvider = SimpleLauncher.Core.Interfaces.IResourceProvider;
// ReSharper disable once RedundantUsingDirective
using SimpleLauncher.Avalonia.Views;
using SimpleLauncher.Avalonia.Services.TakeScreenshot;

namespace SimpleLauncher.Avalonia.Composition;

/// <summary>
///     Composition root for the Avalonia application's dependency injection container.
/// </summary>
internal static class AvaloniaServiceRegistration
{
    /// <summary>
    ///     Registers all services, ViewModels, and windows in the DI container.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, IConfiguration configuration,
        BugReportApiSink? bugReportSink = null)
    {
        // Register configuration
        services.AddSingleton(configuration);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IApiKeyProvider>(sp =>
            new ApiKeyProvider(sp.GetRequiredService<IConfiguration>()));

        // Register the Serilog logger so ILogger ctor parameters resolve to Log.Logger
        services.AddSingleton(Log.Logger);

        // ── Named HttpClient factories ──
        // Each client gets its own SocketsHttpHandler with explicit TLS 1.2/1.3 support
        // (mirror of the WPF App.xaml.cs registrations).
        services.AddHttpClient("LogErrorsClient").ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("StatsClient").ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("UpdateCheckerClient", static client =>
        {
            // Keep the check responsive: a hung GitHub/fallback request must not stall
            // the update check for the default 100 s.
            client.Timeout = TimeSpan.FromSeconds(30);
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("RetroAchievementsClient", static client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("User-Agent", "SimpleLauncher.Avalonia/1.0");
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("GameImageClient", client =>
        {
            var apiUrl = configuration.GetValue<string>("ApiSettings:GameImageUrl")
                         ?? "https://simple-launcher-api.doutorpeterson.workers.dev/";
            client.BaseAddress = new Uri(apiUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.Add("User-Agent", "SimpleLauncher.Avalonia/1.0");
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("CoverCatalogClient", static client =>
        {
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.Add("User-Agent", "SimpleLauncher.Avalonia/1.0");
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("SupportWindowClient").ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("EasyModeClient", client =>
        {
            // Set the base address for the EasyMode configuration API
            var easyModeUrl = configuration.GetValue<string>("Urls:EasyModeApi")
                              ?? "https://www.purelogiccode.com/simplelauncheradmin/";
            if (!easyModeUrl.EndsWith('/')) easyModeUrl += '/';

            client.BaseAddress = new Uri(easyModeUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("GameClassificationClient", client =>
        {
            // Set the base address for the Microsoft Store game classification API
            var classificationUrl = configuration.GetValue<string>("Urls:GameClassificationApi")
                                    ?? "https://www.purelogiccode.com/simplelauncheradmin/";
            client.BaseAddress = new Uri(classificationUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("User-Agent", "SimpleLauncher.Avalonia/1.0");
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);
        services.AddHttpClient("ParameterResolverClient", client =>
        {
            // Set the base address for the parameter resolver API (same as the WPF app)
            var resolverUrl = configuration.GetValue<string>("Urls:ParameterResolverApi")
                              ?? "https://www.purelogiccode.com/simplelauncheradmin/";
            if (!resolverUrl.EndsWith('/')) resolverUrl += '/';

            client.BaseAddress = new Uri(resolverUrl);
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.Add("User-Agent", "SimpleLauncher.Avalonia/1.0");
        }).ConfigurePrimaryHttpMessageHandler(CreateHttpHandler);

        // Downloads get the standard resilience pipeline (retry with exponential backoff +
        // jitter) — image packs are large, multi-hundred-MB files over flaky home connections.
        // Same options as the WPF app. Retries are limited to this client because download
        // GETs are idempotent; API POSTs (bug reports, stats) must not be replayed.
        services.AddHttpClient("DownloadClient")
            .ConfigurePrimaryHttpMessageHandler(CreateHttpHandler)
            .SetHandlerLifetime(TimeSpan.FromMinutes(5))
            .AddStandardResilienceHandler(static options =>
            {
                options.Retry.MaxRetryAttempts = 5;
                options.Retry.Delay = TimeSpan.FromSeconds(2);
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.UseJitter = true;

                // The default total request timeout is 30 seconds — too short for large
                // emulator/image downloads on slow or balky connections (see bug 65965).
                // Downloads stream the body outside the pipeline, so this only bounds the
                // redirect chain + TLS handshake + response headers.
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
            });

        // ── Host services (implement Core interfaces) ──
        services.AddSingleton<IDispatcherService, AvaloniaDispatcherService>();
        services.AddSingleton<IFilePickerService, AvaloniaFilePickerService>();
        services.AddSingleton<WindowBoundsStore>();
        services.AddSingleton<IResourceProvider, AvaloniaResourceProvider>();
        services.AddSingleton<IWindowContext, AvaloniaWindowContext>();
        services.AddSingleton<IApplicationLifetime, AvaloniaApplicationLifetime>();
        services.AddSingleton<IUserDialogService, MessageBoxLibraryService>();
        services.AddSingleton<IExternalLinkService, AvaloniaExternalLinkService>();

        // ── Core services (from SimpleLauncher.Core) ──
        services.AddSingleton<InputSanitizerService>();
        services.AddSingleton<BackgroundTaskTracker>();
        // Register the SAME instance wired to Serilog (see OnFrameworkInitializationCompleted)
        // so DI consumers share one sink instead of an uninitialized dead instance.
        if (bugReportSink is not null) services.AddSingleton(bugReportSink);

        services.AddSingleton<IAppDataStore, UnifiedSettingsDatabaseStore>();
        services.AddSingleton<SettingsManagerService>(sp =>
        {
            var sm = new SettingsManagerService(
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger>(),
                sp.GetRequiredService<ICredentialProtector>(),
                sp.GetRequiredService<IUserDialogService>(),
                // Avalonia persists settings in the unified SQLite database
                // (settings.dat in AppData), like the WPF app.
                useUnifiedDatabase: true,
                appDataStore: sp.GetRequiredService<IAppDataStore>());
            // Load settings once at startup — same as the WPF app. Without this the
            // in-memory defaults would overwrite the persisted settings on the first save.
            sm.Load();
            return sm;
        });
        services.AddSingleton<MameDataService>();
        services.AddSingleton<IMameDataService>(sp => sp.GetRequiredService<MameDataService>());
        services.AddSingleton<IRetroAchievementsFileHasher, RetroAchievementsFileHasher>();
        services
            .AddSingleton<IRetroAchievementsEmulatorConfiguratorService,
                RetroAchievementsEmulatorConfiguratorService>();
        services.AddSingleton<IRetroAchievementsSystemMatcher, RetroAchievementsSystemMatcher>();
        services.AddSingleton<IRetroAchievementsHashStore, RetroAchievementsHashStore>();
        services.AddSingleton<IRetroAchievementsHashScanner, RetroAchievementsHashScanner>();
        services.AddSingleton<ParameterResolverService>();
        services.AddSingleton<IParameterResolverService>(sp => sp.GetRequiredService<ParameterResolverService>());
        services.AddSingleton<GetListOfFilesService>();
        services.AddSingleton<IGetListOfFilesService>(sp => sp.GetRequiredService<GetListOfFilesService>());
        services.AddSingleton<FindCoverImageService>();
        services.AddSingleton<IFindCoverImageService>(sp => sp.GetRequiredService<FindCoverImageService>());
        services.AddSingleton<CoverCatalogDownloadService>();
        services.AddSingleton<ExtractionService>();
        services.AddSingleton<IExtractionService>(sp => sp.GetRequiredService<ExtractionService>());
        services.AddTransient<DownloadManager>();
        services.AddSingleton<DiscConverter>();
        services.AddSingleton<IDiscConverter>(sp => sp.GetRequiredService<DiscConverter>());
        services.AddSingleton<EasyModeManager>();

        services.AddSingleton<PlaySoundEffects>();
        services.AddSingleton<IPlaySoundEffects>(sp => sp.GetRequiredService<PlaySoundEffects>());
        services.AddSingleton<GamePadController>();
        services.AddSingleton<GamepadNavigationService>();
        services.AddSingleton<SystemConfigurationWriterService>(sp =>
            new SystemConfigurationWriterService(
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger>(),
                // Avalonia persists systems in the unified SQLite database
                // (settings.dat in AppData), like the WPF app.
                useUnifiedDatabase: true,
                appDataStore: sp.GetRequiredService<IAppDataStore>()));
        services.AddSingleton<ISystemConfigurationWriterService>(sp =>
            sp.GetRequiredService<SystemConfigurationWriterService>());
        services.AddSingleton<Stats>();

        // Mount services
        services.AddSingleton<IPlatformCapabilities, SystemPlatformCapabilities>();
        services.AddSingleton<IMountZipFiles, MountZipFiles>();
        services.AddSingleton<IMountIsoFiles, MountIsoFiles>();
        services.AddSingleton<IMountChdFiles, MountChdFiles>();
        services.AddSingleton<IMountXisoFiles, MountXisoFiles>();
        services.AddSingleton<FileFinderService>();
        services.AddSingleton<IFileLockService, FileLockService>();

        // File/disk services (non-static wrappers)
        services.AddSingleton<CleanTempFolderService>();
        services.AddSingleton<ICleanTempFolderService>(sp => sp.GetRequiredService<CleanTempFolderService>());
        services.AddSingleton<CleanSimpleLauncherFolderService>();
        services.AddSingleton<ICleanSimpleLauncherFolderService>(sp =>
            sp.GetRequiredService<CleanSimpleLauncherFolderService>());
        services.AddSingleton<DeleteFilesService>();
        services.AddSingleton<IDeleteFilesService>(sp => sp.GetRequiredService<DeleteFilesService>());
        services.AddSingleton<FormatFileSizeService>();
        services.AddSingleton<IFormatFileSizeService>(sp => sp.GetRequiredService<FormatFileSizeService>());

        // ── Credential protector ──
        services.AddSingleton<ICredentialProtector, WindowsCredentialProtector>();

        // ── App-specific services ──
        services.AddSingleton<SystemArtRatioService>();
        services.AddSingleton<IPaginationService, AvaloniaPaginationService>();
        // Game file watcher: Core service monitors the folders, the Avalonia wrapper
        // re-raises events for the main window's live library refresh.
        services.AddSingleton<GameFileWatcherService>();
        services.AddSingleton<AvaloniaGameFileWatcherService>();
        // Game file loading: per-system file list cache + scan orchestration.
        services.AddSingleton<AvaloniaGameCacheService>();
        services.AddSingleton<AvaloniaGameFileLoadingOrchestrator>();
        // System image resolver: fuzzy-matching system icon lookup (WPF SystemImageResolverService parity).
        services.AddSingleton<ISystemImageResolverService, SystemImageResolverService>();
        // UI reset: clears filters, selections, and returns to All Games (WPF UiResetService parity).
        services.AddSingleton<UiResetService>();
        // System selection orchestrator: coordinates System/Emulator combos, sidebar, and watcher (WPF SystemSelectionOrchestratorService parity).
        services.AddSingleton<AvaloniaSystemSelectionOrchestratorService>();
        services.AddSingleton<SystemSelectionGridBuilder>();

        // ── Extracted services (WPF parity — Section 10 of AvaloniaMissingFeatures.md) ──
        // Game filter: letter filter, MAME sort, search query, show-games visibility.
        services.AddSingleton<AvaloniaGameFilterService>();
        // Game cards: builds card view models, display titles, and favorite/history state.
        services.AddSingleton<GameCardLibraryService>();
        // Status bar: status text updates with auto-clear timeout.
        services.AddSingleton<AvaloniaUpdateStatusBarService>();
        // Context menu: builds game right-click context menus.
        services.AddSingleton<AvaloniaContextMenuFunctions>();
        services.AddSingleton<AvaloniaContextMenuService>();
        // Display system info: validates system configuration and produces display models.
        services.AddSingleton<AvaloniaDisplaySystemInformation>();
        // Loading overlay: thread-safe reference-counted loading state.
        services.AddSingleton<AvaloniaLoadingOverlayService>();

        // ── ViewModels ──
        services.AddSingleton<MainViewModel>();
        services.AddTransient<EasyModeViewModel>();
        services.AddTransient<FirstRunWizardState>();
        services.AddTransient<FirstRunWizardViewModel>();

        // ── MainWindow page sections (WPF FavoritesPage / PlayHistoryPage / GlobalSearchPage equivalents) ──
        services.AddSingleton<FavoritesSectionViewModel>();
        services.AddSingleton<PlayHistorySectionViewModel>();
        services.AddSingleton<GlobalSearchSectionViewModel>();

        // ── App services (Phase 4–6) ──
        services.AddSingleton(sp => FavoritesManager.LoadFavorites(
            sp.GetRequiredService<ILogger>(), sp.GetRequiredService<IAppDataStore>()));
        services.AddSingleton(sp => PlayHistoryManager.LoadPlayHistory(
            sp.GetRequiredService<ILogger>(), sp.GetRequiredService<IAppDataStore>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<SystemManagerService>();
        services.AddSingleton(typeof(IFrontendImportReader), typeof(LaunchBoxImportReader));
        services.AddSingleton(typeof(IFrontendImportReader), typeof(EsDeImportReader));
        services.AddSingleton(typeof(IFrontendImportReader), typeof(PlayniteImportReader));
        services.AddSingleton<FrontendImportService>();
        // Single shared launcher instance: MainViewModel reads LastPlayTime from the
        // concrete type, so ILauncherService and MinimalLauncherService must resolve
        // to the SAME instance.
        services.AddSingleton<LauncherService>();
        services.AddSingleton<ILauncherService>(sp => sp.GetRequiredService<LauncherService>());

        // ── Launch strategies (full WPF pipeline: ascending priority, Default last) ──
        services.AddSingleton<ILaunchStrategy, ChdMountStrategy>();
        services.AddSingleton<ILaunchStrategy, PbpToCueStrategy>();
        services.AddSingleton<ILaunchStrategy, CommanderGeniusLaunchStrategy>();
        services.AddSingleton<ILaunchStrategy, ChdToCueStrategy>();
        services.AddSingleton<ILaunchStrategy, DosBoxLaunchStrategy>();
        services.AddSingleton<ILaunchStrategy, XisoMountStrategy>();
        services.AddSingleton<ILaunchStrategy, XemuMountStrategy>();
        services.AddSingleton<ILaunchStrategy, ZipMountStrategy>();
        services.AddSingleton<ILaunchStrategy, DefaultLaunchStrategy>();
        services.AddSingleton<AskAiToFixParameters>();
        services.AddSingleton<EmulatorPathResolver>();

        // NOTE: LocalizationService must stay parameterless in DI. Its factory used to
        // resolve SettingsManagerService here, which created a factory-level cycle
        // (LocalizationService -> SettingsManagerService -> IUserDialogService ->
        // LocalizationService). MS.DI cannot see cycles through factory lambdas, so
        // startup deadlocked inside StackGuard (no exception, hidden main window).
        // The saved language is applied below, right after the container is built.
        services.AddSingleton<LocalizationService>();
        // ── Game platform scanners (WPF parity: Steam, Epic, Amazon, Battle.net, GOG,
        // Humble, itch.io, Rockstar, Ubisoft, EA, Microsoft Store) ──
        services.AddSingleton<ISteamVdfParser, SteamVdfParser>();
        services.AddSingleton<IIconExtractor, IconExtractor>();
        services.AddSingleton<IGamePlatformScanner, ScanSteamGames>();
        services.AddSingleton<IGamePlatformScanner, ScanSteamShortcuts>();
        services.AddSingleton<IGamePlatformScanner, ScanEpicGames>();
        services.AddSingleton<IGamePlatformScanner, ScanAmazonGames>();
        services.AddSingleton<IGamePlatformScanner, ScanBattleNetGames>();
        services.AddSingleton<IGamePlatformScanner, ScanGogGames>();
        services.AddSingleton<IGamePlatformScanner, ScanHumbleGames>();
        services.AddSingleton<IGamePlatformScanner, ScanItchioGames>();
        services.AddSingleton<IGamePlatformScanner, ScanRockstarGames>();
        services.AddSingleton<IGamePlatformScanner, ScanUplayGames>();
        services.AddSingleton<IGamePlatformScanner, ScanEaGames>();
        services.AddSingleton<IGamePlatformScanner, ScanMicrosoftStoreGames>();
        // ── Linux / macOS scanners (each guards its own platform) ──
        services.AddSingleton<IGamePlatformScanner, ScanSteamUnixGames>();
        services.AddSingleton<IGamePlatformScanner, ScanHeroicGames>();
        services.AddSingleton<IGamePlatformScanner, ScanLutrisGames>();
        services.AddSingleton<IGamePlatformScanner, ScanLinuxDesktopGames>();
        services.AddSingleton<IGamePlatformScanner, ScanMacApplications>();
        services.AddSingleton<IGamePlatformScanner, ScanMacEpicGames>();
        services.AddSingleton<IGamePlatformScanner, ScanMacGogGames>();
        services.AddSingleton<IGamePlatformScanner, ScanCrossOverGames>();
        services.AddSingleton<GameScannerService>();
        services.AddSingleton<RetroAchievementsService>();
        services.AddSingleton<RetroAchievementsGameFilterService>();
        services.AddSingleton<AvaloniaCheckForUpdatesService>();

        // ── Quit / reinstall (WPF QuitSimpleLauncher / ReinstallSimpleLauncher parity) ──
        services.AddSingleton<AvaloniaQuitSimpleLauncher>();
        services.AddSingleton<IApplicationRecoveryService, AvaloniaApplicationRecoveryService>();

        // ── Phase 3 lifecycle services ──
        services.AddSingleton<CheckForRequiredFilesService>();
        services.AddSingleton<AvaloniaStartupInitializationService>();
        services.AddSingleton<AvaloniaApplicationLifecycleService>();
        // Parameters help (parameters.md) for the Edit System window
        services.AddSingleton<AvaloniaHelpUserService>();
        // ── Emulator config injection (21 emulators) ──
        // ViewModels (transient — one per window instance)
        services.AddTransient<InjectAresConfigViewModel>();
        services.AddTransient<InjectAzaharConfigViewModel>();
        services.AddTransient<InjectBlastemConfigViewModel>();
        services.AddTransient<InjectCemuConfigViewModel>();
        services.AddTransient<InjectDaphneConfigViewModel>();
        services.AddTransient<InjectDolphinConfigViewModel>();
        services.AddTransient<InjectDuckStationConfigViewModel>();
        services.AddTransient<InjectFlycastConfigViewModel>();
        services.AddTransient<InjectMameConfigViewModel>();
        services.AddTransient<InjectMednafenConfigViewModel>();
        services.AddTransient<InjectMesenConfigViewModel>();
        services.AddTransient<InjectPcsx2ConfigViewModel>();
        services.AddTransient<InjectRaineConfigViewModel>();
        services.AddTransient<InjectRedreamConfigViewModel>();
        services.AddTransient<InjectRetroArchConfigViewModel>();
        services.AddTransient<InjectRpcs3ConfigViewModel>();
        services.AddTransient<InjectSegaModel2ConfigViewModel>();
        services.AddTransient<InjectStellaConfigViewModel>();
        services.AddTransient<InjectSupermodelConfigViewModel>();
        services.AddTransient<InjectXeniaConfigViewModel>();
        services.AddTransient<InjectYumirConfigViewModel>();

        // Windows (transient — new instance each resolve, same as the WPF app)
        services.AddTransient<InjectAresConfigWindow>();
        services.AddTransient<InjectAzaharConfigWindow>();
        services.AddTransient<InjectBlastemConfigWindow>();
        services.AddTransient<InjectCemuConfigWindow>();
        services.AddTransient<InjectDaphneConfigWindow>();
        services.AddTransient<InjectDolphinConfigWindow>();
        services.AddTransient<InjectDuckStationConfigWindow>();
        services.AddTransient<InjectFlycastConfigWindow>();
        services.AddTransient<InjectMameConfigWindow>();
        services.AddTransient<InjectMednafenConfigWindow>();
        services.AddTransient<InjectMesenConfigWindow>();
        services.AddTransient<InjectPcsx2ConfigWindow>();
        services.AddTransient<InjectRaineConfigWindow>();
        services.AddTransient<InjectRedreamConfigWindow>();
        services.AddTransient<InjectRetroArchConfigWindow>();
        services.AddTransient<InjectRpcs3ConfigWindow>();
        services.AddTransient<InjectSegaModel2ConfigWindow>();
        services.AddTransient<InjectStellaConfigWindow>();
        services.AddTransient<InjectSupermodelConfigWindow>();
        services.AddTransient<InjectXeniaConfigWindow>();
        services.AddTransient<InjectYumirConfigWindow>();

        // Handlers (singletons, same as the WPF app) — MinimalLauncherService runs
        // every matching handler before a game launches (silent injection, or the
        // config window when "Show settings before launch" is enabled). Windows only:
        // they write the Windows config locations of each emulator (LB-08).
        services.AddEmulatorConfigHandlers();

        // ── RetroAchievements UI ──
        services.AddTransient<SystemSelectionViewModel>();
        services.AddTransient<SystemSelectionWindow>();
        services.AddTransient<RetroAchievementsSettingsViewModel>();
        services.AddTransient<RetroAchievementsSettingsWindow>();
        services.AddTransient<ImageViewerViewModel>();
        services.AddTransient<ImageViewerWindow>();
        services.AddTransient<RetroAchievementsWindow>();
        services.AddTransient<RetroAchievementsForAGameWindow>();
        // Load the RA game database once (hash -> game lookups need the .dat file)
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger>();
            return RetroAchievementsManager.LoadRetroAchievement(logger, logger);
        });
        services.AddSingleton<IRetroAchievementsHasherTool>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger>();
            return new RetroAchievementsHasherTool(
                logger,
                sp.GetRequiredService<IExtractionService>(),
                SelectSystemAsync,
                sp.GetRequiredService<IRetroAchievementsSystemMatcher>(),
                sp.GetRequiredService<IRetroAchievementsFileHasher>());

            async Task<string?> SelectSystemAsync(string guess)
            {
                var win = sp.GetRequiredService<SystemSelectionWindow>();
                win.Initialize(guess);
                await win.ShowDialog(
                    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow
                    ?? throw new InvalidOperationException("Main window not available"));
                return win.SelectedSystem;
            }
        });

        // ── Windows (transient — new instance each resolve) ──
        // NOTE: GameDetailWindow is intentionally NOT registered — it takes per-game
        // constructor arguments (GameCardViewModel + MainViewModel) and is created manually.
        services.AddTransient<MainWindow>();
        services.AddTransient<EasyModeWindow>();
        services.AddTransient<FirstRunWizardWindow>();
        services.AddTransient<EditSystemWindow>();
        services.AddTransient<ImportLibraryWindow>();
        // Factory so callers can pass a pre-selected system name to EditSystemWindow
        // (the plain AddTransient above always resolves with the optional null default).
        services.AddTransient<Func<string?, EditSystemWindow>>(sp =>
            preSelectedSystemName => new EditSystemWindow(
                sp.GetRequiredService<PlaySoundEffects>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<IUserDialogService>(),
                sp.GetRequiredService<ILogger>(),
                sp.GetRequiredService<ISystemConfigurationWriterService>(),
                sp.GetRequiredService<SystemManagerService>(),
                sp.GetRequiredService<IFilePickerService>(),
                sp.GetRequiredService<FavoritesManager>(),
                sp.GetRequiredService<PlayHistoryManager>(),
                sp.GetRequiredService<IParameterResolverService>(),
                sp.GetRequiredService<AvaloniaHelpUserService>(),
                sp.GetRequiredService<LocalizationService>(),
                sp.GetRequiredService<SettingsManagerService>(),
                preSelectedSystemName,
                sp.GetRequiredService<IAppDataStore>()));

        // ── Phase 4.1 windows (ViewModels transient — one per window instance) ──
        services.AddTransient<AboutViewModel>();
        services.AddTransient<AboutWindow>();
        services.AddTransient<UpdateHistoryViewModel>();
        services.AddTransient<UpdateHistoryWindow>();
        services.AddTransient<UpdateLogViewModel>();
        services.AddTransient<UpdateLogWindow>();
        services.AddTransient<DebugViewModel>();
        services.AddTransient<DebugWindow>();
        services.AddTransient<SupportViewModel>();
        services.AddTransient<SupportWindow>();
        services.AddTransient<SoundConfigurationViewModel>();
        services.AddTransient<SoundConfigurationWindow>();
        services.AddTransient<SetLinksViewModel>();
        services.AddTransient<SetLinksWindow>();
        services.AddTransient<SetFuzzyMatchingViewModel>();
        services.AddTransient<SetFuzzyMatchingWindow>();
        services.AddTransient<SetGamepadDeadZoneViewModel>();
        services.AddTransient<SetGamepadDeadZoneWindow>();
        services.AddTransient<RomHistoryViewModel>();
        services.AddTransient<RomHistoryWindow>();
        services.AddTransient<GlobalStatsViewModel>();
        services.AddTransient<GlobalStatsWindow>();
        services.AddTransient<DownloadImagePackViewModel>();
        services.AddTransient<DownloadImagePackWindow>();
        services.AddTransient<DosBoxFileSelectionViewModel>();
        services.AddTransient<DosBoxFileSelectionWindow>();
        services.AddTransient<FlashOverlayViewModel>();
        services.AddTransient<FlashOverlayWindow>();
        services.AddTransient<WindowSelectionDialogViewModel>();
        services.AddTransient<WindowSelectionDialogWindow>();

        // ── Phase 7: cross-platform + Windows-only services ──
        // Tray icon: cross-platform (Avalonia TrayIcon supports Windows and Linux)
        services.AddSingleton<AvaloniaTrayIconManager>();
        // F8 global hotkey + active-window screenshot: Windows implementation, no-op elsewhere
#if WINDOWS
        services.AddSingleton<IGlobalHotkeyService, AvaloniaGlobalHotkeyService>();
        services.AddSingleton<IActiveWindowScreenshotService, AvaloniaActiveWindowScreenshotService>();
        services.AddSingleton<ISelectedWindowScreenshotService, AvaloniaSelectedWindowScreenshotService>();
#else
        services.AddSingleton<IGlobalHotkeyService, UnsupportedGlobalHotkeyService>();
        services.AddSingleton<IActiveWindowScreenshotService, UnsupportedActiveWindowScreenshotService>();
        services.AddSingleton<ISelectedWindowScreenshotService, UnsupportedSelectedWindowScreenshotService>();
#endif
    }

    /// <summary>
    ///     Creates the primary handler for named HttpClients: explicit TLS 1.2/1.3,
    ///     5-minute pooled connection lifetime, and a 20-second connect timeout.
    ///     Mirror of the WPF App.xaml.cs CreateHttpHandler.
    /// </summary>
    private static HttpMessageHandler CreateHttpHandler()
    {
        return new SocketsHttpHandler
        {
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            },
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20)
        };
    }

}
