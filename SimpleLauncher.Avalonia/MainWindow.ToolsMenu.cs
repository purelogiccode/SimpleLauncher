using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using SimpleLauncher.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.InjectConfigWindows;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.CoverCatalog;

namespace SimpleLauncher.Avalonia;

// Menu-bar click handlers are wired from MainWindow.axaml by the Avalonia XAML compiler;
// analysis of this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Tools Menu

    /// <summary>
    ///     Downloads the covers that are still missing for the selected system from the
    ///     project's R2 catalog. Existing local covers are never replaced; only missing
    ///     games are fetched and saved under their own ROM name.
    /// </summary>
    private async void DownloadMissingCovers_ClickAsync(object? sender, RoutedEventArgs e)
    {
        var showProgress = new StrongBox<bool>(true);
        try
        {
            _playSound.PlayNotificationSound();

            var systemName = _viewModel.SelectedSystem;
            if (string.IsNullOrWhiteSpace(systemName))
            {
                _viewModel.SetStatusText(_localization.GetString("CoverDownloadNoSystem",
                    "Select a system before downloading covers."));
                return;
            }

            var system = _systemManagerService.GetSystem(systemName);
            if (system is null)
            {
                _viewModel.SetStatusText(_localization.GetString("CoverCatalogUnavailable",
                    "The cover catalog is not available for this system."));
                return;
            }

            var loadingOrchestrator =
                _serviceProvider.GetRequiredService<AvaloniaGameFileLoadingOrchestrator>();
            var gameFiles = await Task.Run(() => loadingOrchestrator.GetGameFiles(system));
            if (gameFiles.Count == 0)
            {
                _viewModel.SetStatusText(_localization.GetString("CoverDownloadNoMissingCovers",
                    "No missing covers to download."));
                return;
            }

            var service = _serviceProvider.GetRequiredService<CoverCatalogDownloadService>();
            var progress = new Progress<CoverDownloadProgress>(progressUpdate =>
            {
                if (!showProgress.Value) return;
                var text = _localization.GetString("DownloadingMissingCovers",
                    "Downloading missing covers...");
                var current = string.IsNullOrWhiteSpace(progressUpdate.CurrentGame)
                    ? ""
                    : $" - {progressUpdate.CurrentGame}";
                _viewModel.SetStatusText(
                    string.Create(CultureInfo.InvariantCulture,
                        $"{text} {progressUpdate.Completed}/{progressUpdate.TotalGames}{current}"));
            });

            CoverDownloadResult? result = null;
            var token = ((IUiResetHost)this).CurrentCancellationToken;
            await RunWithLoadingOverlayAsync(
                _localization.GetString("DownloadingMissingCovers", "Downloading missing covers..."),
                async () =>
                {
                    result = await service.DownloadMissingCoversAsync(new CoverDownloadRequest
                    {
                        SystemName = system.SystemName,
                        SystemImageFolder = system.SystemImageFolder ?? "",
                        GameFilePaths = gameFiles
                    }, progress, token);
                });
            showProgress.Value = false;

            if (result is null) return;

            switch (result.Status)
            {
                case CoverDownloadStatus.CatalogUnavailable:
                case CoverDownloadStatus.SystemNotAvailable:
                    _viewModel.SetStatusText(_localization.GetString("CoverCatalogUnavailable",
                        "The cover catalog is not available for this system."));
                    return;
                case CoverDownloadStatus.NoGames:
                case CoverDownloadStatus.NoMissingCovers:
                    _viewModel.SetStatusText(_localization.GetString("CoverDownloadNoMissingCovers",
                        "No missing covers to download."));
                    return;
            }

            var summary = string.Format(CultureInfo.InvariantCulture,
                _localization.GetString("CoverDownloadStatus",
                    "Covers: {0} downloaded, {1} already present, {2} not found, {3} failed"),
                result.Downloaded, result.AlreadyPresent, result.NotFound, result.Failed);

            _viewModel.SetStatusText(summary);
            ShowToast(_localization.GetString("CoverDownloadComplete", "Cover download complete."), summary);

            if (result.Downloaded > 0)
            {
                _viewModel.InvalidateCoverCache();
                await _viewModel.ReloadCurrentSystemAsync();
            }
        }
        catch (OperationCanceledException)
        {
            showProgress.Value = false;
            _viewModel.SetStatusText(_localization.GetString("CoverDownloadCancelled",
                "Cover download cancelled."));
        }
        catch (Exception ex)
        {
            showProgress.Value = false;
            _logger.Error(ex, "Error downloading missing covers");
            _viewModel.SetStatusText(_localization.GetString("CoverDownloadFailed",
                "Cover download failed."));
        }
    }

    private void GlobalStats_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening global statistics window");

            var window = _serviceProvider.GetRequiredService<GlobalStatsWindow>();
            window.Initialize(_systemManagerService.LoadSystems());
            // WPF parity: the stats window is modeless and can stay open while the
            // library is used (ShowDialog blocked the whole main window during the scan).
            window.Show(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method GlobalStats_Click");
        }
    }

    private async void About_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening About window");

            var window = _serviceProvider.GetRequiredService<AboutWindow>();
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method About_Click");
        }
    }

    private async void Support_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening support window");

            var window = _serviceProvider.GetRequiredService<SupportWindow>();
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method Support_Click");
        }
    }

    // ── Gamepad / fuzzy / overlay toggles ──

    private async void ToggleGamepad_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            _settings.EnableGamePadNavigation = item.IsChecked;
            await _settings.SaveAsync();

            if (item.IsChecked)
                await _gamePadController.StartAsync();
            else
                await _gamePadController.StopAsync();

            _logger.Information("Gamepad navigation {State}", item.IsChecked ? "enabled" : "disabled");
            _playSound.PlayNotificationSound();
            ShowToast(_localization.GetString("GamepadSupport", "Gamepad Support"),
                item.IsChecked
                    ? _localization.GetString("Enabled", "Enabled")
                    : _localization.GetString("Disabled", "Disabled"));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ToggleGamepad_Click");
        }
    }

    private async void ToggleFuzzyMatchingClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            _settings.EnableFuzzyMatching = item.IsChecked;
            await _settings.SaveAsync();

            // Fuzzy matching only affects cover lookup inside the selected system. In a
            // mixed view (All Games, global Favorites/history/search) the visible covers
            // are unchanged, so refreshing would rescan every configured system for
            // nothing. Inside a system, refresh just that system's view.
            if (!string.IsNullOrEmpty(_viewModel.SelectedSystem))
                await _viewModel.RefreshCurrentViewAsync();
            _logger.Information("Fuzzy matching {State}", item.IsChecked ? "enabled" : "disabled");
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ToggleFuzzyMatchingClickAsync");
        }
    }

    private async void ToggleAnnotationStrippingClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            _settings.EnableAnnotationStripping = item.IsChecked;
            await _settings.SaveAsync();

            // Cover lookup reads this setting, so rebuild the current view only instead of
            // jumping to a full all-system scan.
            await _viewModel.RefreshCurrentViewAsync();
            _logger.Information("Annotation stripping {State}", item.IsChecked ? "enabled" : "disabled");
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ToggleAnnotationStrippingClickAsync");
        }
    }

    private async void ToggleOverlayButton_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var isChecked = item.IsChecked;
            if (ReferenceEquals(item, RetroAchievementButton))
                _settings.OverlayRetroAchievementButton = isChecked;
            else if (ReferenceEquals(item, VideoLinkButton))
                _settings.OverlayOpenVideoButton = isChecked;
            else
                _settings.OverlayOpenInfoButton = isChecked;

            await _settings.SaveAsync();
            // Update the loaded cards in place (no full library reload: the toggle only
            // affects per-card overlay visibility and must not reset the open system).
            _viewModel.RefreshOverlayButtons();
            _playSound.PlayNotificationSound();
            var header = item.Header?.ToString() ?? _localization.GetString("Overlaybutton", "Overlay button");
            _logger.Information("Overlay button '{OverlayButton}' {State}", header,
                isChecked ? "enabled" : "disabled");
            ShowToast(_localization.GetString("OverlayButtonIcon", "Overlay Button"),
                $"{header} {(isChecked
                    ? _localization.GetString("OverlayEnabled", "enabled")
                    : _localization.GetString("OverlayDisabled", "disabled"))}");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ToggleOverlayButton_ClickAsync");
        }
    }

    // ── Edit System ──

    private void EasyMode_Click(object? sender, RoutedEventArgs e)
    {
        AddSystem_Click();
    }

    private async void ExpertMode_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening Expert Mode (Edit System) window");

            var selectedSystem = _viewModel.SelectedSystem;
            var systemToPreselect = string.IsNullOrWhiteSpace(selectedSystem) ? null : selectedSystem;
            var factory = _serviceProvider.GetRequiredService<Func<string?, EditSystemWindow>>();
            var editWindow = factory(systemToPreselect);
            await editWindow.ShowDialog(this);

            // The Expert window can add, rename, or delete systems - keep the sidebar in
            // sync and return to the system selection view.
            await RefreshAfterSystemConfigurationChangeAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ExpertMode_Click");
        }
    }

    private async void ImportLibrary_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening the frontend library import window");
            var importWindow = _serviceProvider.GetRequiredService<ImportLibraryWindow>();
            var imported = await importWindow.ShowDialog<bool>(this);
            if (!imported) return;

            // Covers and game-file caches were built before the import; drop them before
            // rebuilding the system list so the new systems and art appear immediately.
            _viewModel.InvalidateAllGameFileCaches();
            await RefreshAfterSystemConfigurationChangeAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ImportLibrary_Click");
        }
    }

    private async void ScanForMicrosoftWindowsGames_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            var cancellationToken = ((IUiResetHost)this).CurrentCancellationToken;
            try
            {
                _logger.Information("Scanning for store games");
                _playSound.PlayNotificationSound();
                var scanningText = _localization.GetString("ScanningForGames", "Scanning for games...");
                _loadingOverlay.SetLoadingState(true, scanningText);
                _viewModel.StatusText = scanningText;
                await Task.Yield();

                StorefrontScanResult result;
                try
                {
                    result = await _gameScannerService.ScanForStoreGamesAsync(cancellationToken);
                    // WPF parity: small delay before reloading so the loading overlay is visible
                    await Task.Delay(2000, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _logger.Information("Store game scan was cancelled");
                    return;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Error in the method ScanForMicrosoftWindowsGames_ClickAsync");
                    throw;
                }

                // Always reload the system manager so a newly created store-game system
                // (Windows, Linux or macOS) appears even when 0 games were found.
                if (result.SystemWasCreated || result.ShortcutsCreated > 0 || result.GamesFound > 0)
                {
                    await _viewModel.InitializeAsync();
                    await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                    RefreshSidebarCounts();
                    await ShowSystemSelectionScreenAsync();
                }
                else
                {
                    // No new shortcuts but still ensure the manager is fresh (parity with
                    // WPF HandleScanForWindowsGamesAsync which always reloads).
                    await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                }

                if (result.SystemWasCreated || result.GamesFound > 0)
                {
                    _logger.Information(
                        "Store games scan complete: {GamesFound} game(s), {ShortcutsCreated} shortcut(s), system created: {SystemWasCreated}",
                        result.GamesFound, result.ShortcutsCreated, result.SystemWasCreated);

                    var foundText = _localization.GetString("FoundNewGames",
                        "Found new games. Refreshing system list.");
                    _viewModel.StatusText = foundText;
                    ShowToast(GameScannerService.GetPlatformSystemName(), foundText, ToastType.Success);
                }

                var action = result.SystemWasCreated
                    ? _localization.GetString("Created", "Created")
                    : _localization.GetString("SystemUpdated", "Updated");
                var scanCompleteTitle = _localization.GetString("ScanComplete", "Scan Complete");
                if (result is { GamesFound: 0, SystemWasCreated: false })
                {
                    var noGames = _localization.GetString("NoPcGamesFound", "No PC games were found on this system.");
                    _viewModel.StatusText = noGames;
                    ShowToast(scanCompleteTitle, noGames);
                }
                else
                {
                    var template = _localization.GetString("FoundPcGamesDetailPlatform",
                        "Found {0} PC games. {1} the {2} system with {3} new game shortcut(s).");
                    var detail = string.Format(CultureInfo.InvariantCulture, template, result.GamesFound, action,
                        GameScannerService.GetPlatformSystemName(), result.ShortcutsCreated);
                    _viewModel.StatusText = detail;
                    ShowToast(scanCompleteTitle, detail);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error in the method ScanForMicrosoftWindowsGames_ClickAsync");
                _viewModel.StatusText =
                    _localization.GetString("ErrorScanningForGames", "Error scanning for games");
            }
            finally
            {
                _loadingOverlay.SetLoadingState(false);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method ScanForMicrosoftWindowsGames_ClickAsync");
        }
    }


    // ── RetroAchievements ──

    private async void RetroAchievementsSettings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening RetroAchievements settings window");

            var settingsWindow = _serviceProvider.GetRequiredService<RetroAchievementsSettingsWindow>();
            await settingsWindow.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method RetroAchievementsSettings_Click");
        }
    }

    private async void RescanRetroAchievements_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Rescanning RetroAchievements hashes for the selected system");
            await _viewModel.RescanRetroAchievementsForSelectedSystemAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method RescanRetroAchievements_Click");
        }
    }

    // ── Inject Emulator Config (21 emulators) ──

    private void ShowEmulatorConfig_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string emulatorName }) return;

        // Emulator config injection is a Windows-only feature (the menu is hidden elsewhere).
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            _logger.Information("Opening {Emulator} configuration window", emulatorName);

            switch (emulatorName)
            {
                case "Ares":
                    OpenInjectWindow<InjectAresConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Azahar":
                    OpenInjectWindow<InjectAzaharConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Blastem":
                    OpenInjectWindow<InjectBlastemConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Cemu":
                    OpenInjectWindow<InjectCemuConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Daphne":
                    OpenInjectWindow<InjectDaphneConfigWindow>(w => w.Initialize(false));
                    break;
                case "Dolphin":
                    OpenInjectWindow<InjectDolphinConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "DuckStation":
                    OpenInjectWindow<InjectDuckStationConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Flycast":
                    OpenInjectWindow<InjectFlycastConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Mame":
                    OpenInjectWindow<InjectMameConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Mednafen":
                    OpenInjectWindow<InjectMednafenConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Mesen":
                    OpenInjectWindow<InjectMesenConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "PCSX2":
                    OpenInjectWindow<InjectPcsx2ConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Raine":
                    OpenInjectWindow<InjectRaineConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Redream":
                    OpenInjectWindow<InjectRedreamConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "RetroArch":
                    OpenInjectWindow<InjectRetroArchConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "RPCS3":
                    OpenInjectWindow<InjectRpcs3ConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "SegaModel2":
                    OpenInjectWindow<InjectSegaModel2ConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Stella":
                    OpenInjectWindow<InjectStellaConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Supermodel":
                    OpenInjectWindow<InjectSupermodelConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Xenia":
                    OpenInjectWindow<InjectXeniaConfigWindow>(w => w.Initialize(null, false));
                    break;
                case "Yumir":
                    OpenInjectWindow<InjectYumirConfigWindow>(w => w.Initialize(null, false));
                    break;
                default:
                    _logger.Warning("Unknown emulator for config injection: {Emulator}", emulatorName);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to open {Emulator} config window", emulatorName);
        }
    }

    // ── Donate / AppData / Exit ──

    private async void Donate_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening the donation page");

            var configuration = _serviceProvider.GetRequiredService<IConfiguration>();
            var url = configuration.GetValue<string>("Urls:DonationPage") ?? "https://www.purelogiccode.com/Donate/";
            // AV-15: config-controlled URL — validate the scheme and open via the
            // cross-platform launcher instead of assuming Windows shell-execute.
            if (!await ExternalLinkHelper.TryOpenUrlAsync(url, GetTopLevel(this)))
                _logger.Information("Unable to open the donation link from the menu: invalid or unreachable URL");
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "Unable to open the donation link from the menu");
        }
    }

    private async void OpenAppDataPath_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var appDataPath = AppDataPaths.SimpleLauncherDataFolder;
            if (string.IsNullOrEmpty(appDataPath) || !Directory.Exists(appDataPath))
            {
                _logger.Debug("AppData path does not exist: {Path}", appDataPath);
                return;
            }

            // AV-15: open via the cross-platform launcher (shell-execute throws on
            // Linux); the helper falls back to shell-execute where appropriate.
            _logger.Debug("Opening the AppData folder: {Path}", appDataPath);
            if (!await ExternalLinkHelper.TryOpenFolderAsync(appDataPath, GetTopLevel(this)))
                _logger.Information("Unable to open the AppData folder: {Path}", appDataPath);
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "Error in the method OpenAppDataPath_Click");
        }
    }

    private void Exit_Click(object? sender, RoutedEventArgs e)
    {
        _logger.Information("Exit requested from the menu; shutting down");
        _playSound.PlayNotificationSound();

        // WPF parity: Exit_Click routes through QuitSimpleLauncher.SimpleQuitApplication()
        // for a clean shutdown (tray/process cleanup), not just Close().
        _quitSimpleLauncher.SimpleQuitApplication();
    }

    #endregion
}
