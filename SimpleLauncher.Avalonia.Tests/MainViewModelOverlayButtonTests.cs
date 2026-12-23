using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.GameFilter;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.LoadingOverlay;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.RetroAchievements;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UsageStats;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the card overlay buttons (WPF GameButtonFactory parity): the Options menu
///     settings OverlayRetroAchievementButton / OverlayOpenVideoButton / OverlayOpenInfoButton
///     drive the per-card visibility flags, and the menu toggle refreshes the loaded cards
///     in place without a full library reload. I/O is isolated to temp ROM folders and a
///     temp system.xml; the database is redirected to an isolated temp file.
/// </summary>
[Collection(nameof(UsesDatabasePathOverride))]
public class MainViewModelOverlayButtonTests : IDisposable
{
    private readonly IConfiguration _config;
    private readonly Mock<ILogger> _logger = new();
    private readonly Mock<IMameDataService> _mameData = new();
    private readonly Mock<IMessageBoxLibraryService> _messageBox = new();
    private readonly FakeLoadingOverlayHost _loadingHost = new();
    private readonly string _nesRomsFolder;
    private readonly string _otherRomsFolder;
    private readonly SettingsManagerService _settings;
    private readonly string _systemXmlPath;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"SL_OverlayTest_{Guid.NewGuid():N}");
    private readonly AvaloniaGameCacheService _gameCache = new();
    private readonly MainViewModel _viewModel;

    public MainViewModelOverlayButtonTests()
    {
        // "Nintendo NES" is in the card view model's RA-supported list; "Test System" is not.
        _nesRomsFolder = Path.Combine(_tempRoot, "nes");
        _otherRomsFolder = Path.Combine(_tempRoot, "other");
        Directory.CreateDirectory(_nesRomsFolder);
        Directory.CreateDirectory(_otherRomsFolder);
        WriteGameFile(_nesRomsFolder, "adventure.zip");
        WriteGameFile(_nesRomsFolder, "battle.zip");
        WriteGameFile(_otherRomsFolder, "puzzle.zip");

        _systemXmlPath = Path.Combine(_tempRoot, "system.xml");
        File.WriteAllText(_systemXmlPath, $"""
                                           <SystemConfigs>
                                             <SystemConfig>
                                               <SystemName>Nintendo NES</SystemName>
                                               <SystemFolders>
                                                 <SystemFolder>{_nesRomsFolder}</SystemFolder>
                                               </SystemFolders>
                                               <SystemImageFolder>{_nesRomsFolder}\images</SystemImageFolder>
                                               <FileFormatsToSearch>
                                                 <FormatToSearch>.zip</FormatToSearch>
                                               </FileFormatsToSearch>
                                               <FileFormatsToLaunch>
                                                 <FormatToLaunch>.zip</FormatToLaunch>
                                               </FileFormatsToLaunch>
                                             </SystemConfig>
                                             <SystemConfig>
                                               <SystemName>Test System</SystemName>
                                               <SystemFolders>
                                                 <SystemFolder>{_otherRomsFolder}</SystemFolder>
                                               </SystemFolders>
                                               <SystemImageFolder>{_otherRomsFolder}\images</SystemImageFolder>
                                               <FileFormatsToSearch>
                                                 <FormatToSearch>.zip</FormatToSearch>
                                               </FileFormatsToSearch>
                                               <FileFormatsToLaunch>
                                                 <FormatToLaunch>.zip</FormatToLaunch>
                                               </FileFormatsToLaunch>
                                             </SystemConfig>
                                           </SystemConfigs>
                                           """);

        _config = TestEnvironment.ConfigurationFromJson(
            $$"""{"SystemXmlPath": "{{_systemXmlPath.Replace("\\", @"\\")}}"}""");

        UnifiedTestDatabase.RedirectToTempDb(_tempRoot);

        var settings = TestDependencies.Settings(_config, _messageBox);
        _settings = settings;
        var systemManager = new SystemManagerService(_config);
        UnifiedTestDatabase.SeedSystemsFromXml(systemManager, _systemXmlPath);
        var loadingOrchestrator = new AvaloniaGameFileLoadingOrchestrator(
            _gameCache, _logger.Object);

        var loadingOverlay = new AvaloniaLoadingOverlayService(new PlaySoundEffects(settings, _logger.Object));
        loadingOverlay.Initialize(_loadingHost);

        _mameData.Setup(m => m.Lookup).Returns(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        _viewModel = new MainViewModel(
            new FavoritesManager(),
            new PlayHistoryManager(),
            systemManager,
            CreateLauncher(systemManager, settings),
            new Mock<IFindCoverImageService>().Object,
            settings,
            new AvaloniaPaginationService(TestDependencies.ResourceProvider().Object),
            loadingOrchestrator,
            new Mock<IRetroAchievementsHashScanner>().Object,
            new Mock<IRetroAchievementsHashStore>().Object,
            new RetroAchievementsManager(),
            _messageBox.Object,
            _mameData.Object,
            new AvaloniaGameFilterService(settings, _mameData.Object),
            loadingOverlay,
            new LocalizationService(), _logger.Object, Mock.Of<IWindowContext>());

        // Paginate only above 1 million games so the test views are never sliced.
        _viewModel.ConfigurePagination(1_000_000);
    }

    /// <summary>
    ///     Startup shows the system-selection grid before the library is scanned. The
    ///     initial InitializeAsync call must therefore not enumerate the ROM folders; the
    ///     counts are computed on demand by RefreshSystemCountsAsync (background refresh
    ///     after the grid is visible).
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WithoutGameCounts_DoesNotScanRomFolders()
    {
        await _viewModel.InitializeAsync(includeGameCounts: false);

        Assert.Equal(0, _gameCache.CachedSystemCount);
        Assert.Empty(_viewModel.SystemGameCounts);

        await _viewModel.RefreshSystemCountsAsync();

        Assert.Equal(2, _gameCache.CachedSystemCount);
        Assert.Equal(2, _viewModel.SystemGameCounts["Nintendo NES"]);
        Assert.Equal(1, _viewModel.SystemGameCounts["Test System"]);
    }

    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort cleanup
        }

        GC.SuppressFinalize(this);
    }

    private static void WriteGameFile(string folder, string name)
    {
        File.WriteAllText(Path.Combine(folder, name), "fake rom");
    }

    /// <summary>
    ///     Waits until the dispatcher-posted overlay states stop changing. Does not initialize the
    ///     headless platform: when no dispatcher pump is running (standalone test runs) the count
    ///     is already stable, and when the shared headless pump is running (full suite) this drains
    ///     the navigation's posts before the snapshot.
    /// </summary>
    private async Task WaitForOverlayToSettleAsync()
    {
        var previousCount = _loadingHost.States.Count;
        var stablePolls = 0;
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await Task.Delay(10);
            var currentCount = _loadingHost.States.Count;
            if (currentCount == previousCount && !_loadingHost.IsLoading)
            {
                stablePolls++;
                if (stablePolls >= 10) return;
            }
            else
            {
                stablePolls = 0;
                previousCount = currentCount;
            }
        }
    }

    private static LauncherService CreateLauncher(SystemManagerService systemManager, SettingsManagerService settings)
    {
        var config = new ConfigurationBuilder().Build();
        var logger = new Mock<ILogger>().Object;
        var messageBox = new Mock<IMessageBoxLibraryService>();

        var askAi = new AskAiToFixParameters(
            messageBox.Object,
            new Mock<IParameterResolverService>().Object,
            new Mock<ISystemConfigurationWriterService>().Object,
            systemManager,
            logger,
            new LocalizationService());

        return new LauncherService(
            messageBox.Object,
            [],
            config,
            new Mock<IExtractionService>().Object,
            new Mock<IMountXisoFiles>().Object,
            new Mock<IMountChdFiles>().Object,
            new Mock<IMountZipFiles>().Object,
            askAi,
            settings,
            [new DefaultLaunchStrategy()],
            new PlayHistoryManager(),
            new Mock<Stats>(new Mock<IHttpClientFactory>().Object, config, logger).Object,
            new Mock<GamePadController>(messageBox.Object, config, logger).Object,
            new LocalizationService(), logger);
    }

    [Fact]
    public async Task DefaultSettings_ShowVideoOverlayOnly()
    {
        await _viewModel.NavigateToSystemCommand.ExecuteAsync("Nintendo NES");

        Assert.NotEmpty(_viewModel.Games);
        Assert.All(_viewModel.Games, static g => Assert.False(g.ShowRetroAchievementOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowVideoOverlay));
        Assert.All(_viewModel.Games, static g => Assert.False(g.ShowInfoOverlay));
    }

    [Fact]
    public async Task AllSettingsEnabled_ShowAllOverlaysOnRaSupportedSystem()
    {
        _settings.OverlayRetroAchievementButton = true;
        _settings.OverlayOpenVideoButton = true;
        _settings.OverlayOpenInfoButton = true;

        await _viewModel.NavigateToSystemCommand.ExecuteAsync("Nintendo NES");

        Assert.NotEmpty(_viewModel.Games);
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowRetroAchievementOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowVideoOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowInfoOverlay));
    }

    [Fact]
    public async Task RaSettingEnabled_NonRaSupportedSystem_KeepsTrophyHidden()
    {
        _settings.OverlayRetroAchievementButton = true;
        _settings.OverlayOpenInfoButton = true;

        await _viewModel.NavigateToSystemCommand.ExecuteAsync("Test System");

        Assert.NotEmpty(_viewModel.Games);
        Assert.All(_viewModel.Games, static g => Assert.False(g.ShowRetroAchievementOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowVideoOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowInfoOverlay));
    }

    [Fact]
    public async Task RefreshOverlayButtons_UpdatesLoadedCardsInPlace_AndKeepsView()
    {
        await _viewModel.NavigateToSystemCommand.ExecuteAsync("Nintendo NES");
        _viewModel.SetLetterFilter("A");
        var visibleCount = _viewModel.Games.Count;
        Assert.True(visibleCount > 0);

        // The overlay host is updated through Dispatcher.UIThread.Post; let any pending
        // posts from the navigation drain before snapshotting so this test observes only
        // the effect of RefreshOverlayButtons (which must not touch the overlay at all).
        await WaitForOverlayToSettleAsync();
        var overlayStatesBefore = _loadingHost.States.Count;

        _settings.OverlayRetroAchievementButton = true;
        _settings.OverlayOpenVideoButton = false;
        _settings.OverlayOpenInfoButton = true;
        _viewModel.RefreshOverlayButtons();

        // Same view, same page, no loading overlay churn.
        Assert.Equal(visibleCount, _viewModel.Games.Count);
        Assert.Equal("Nintendo NES", _viewModel.SelectedSystem);
        Assert.Equal("A", _viewModel.LetterFilter);
        Assert.Equal(overlayStatesBefore, _loadingHost.States.Count);

        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowRetroAchievementOverlay));
        Assert.All(_viewModel.Games, static g => Assert.False(g.ShowVideoOverlay));
        Assert.All(_viewModel.Games, static g => Assert.True(g.ShowInfoOverlay));

        // Cards filtered out by the active letter must be updated too (the refresh covers
        // the whole backing list, not only the displayed page/filter slice).
        _viewModel.ClearLetterFilter();
        Assert.All(_viewModel.Games, static g => Assert.False(g.ShowVideoOverlay));
    }

    [Fact]
    public void RefreshOverlayButtons_WithoutLoadedGames_IsNoOp()
    {
        _viewModel.RefreshOverlayButtons();
    }
}