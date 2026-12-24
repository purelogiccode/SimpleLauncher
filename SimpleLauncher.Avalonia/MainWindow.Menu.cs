using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using SimpleLauncher.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.InjectConfigWindows;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Avalonia.Services.SystemSelection;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CoverCatalog;

namespace SimpleLauncher.Avalonia;

// Menu-bar click handlers are wired from MainWindow.axaml by the Avalonia XAML compiler;
// analysis of this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Menu Bar

    /// <summary>
    ///     Initializes check marks on all menu items from the saved settings (settings.xml).
    ///     Called once after the window is constructed.
    /// </summary>
    private void UpdateMenuCheckMarks()
    {
        // Language
        UpdateLanguageCheckMarks(_settings.Language);

        // Button size
        UpdateThumbnailSizeCheckMarks(_settings.ThumbnailSize);

        // Aspect ratio
        UpdateButtonAspectRatioCheckMarks(_settings.ButtonAspectRatio);

        // Games per page
        UpdateGamesPerPageCheckMarks(_settings.GamesPerPage);

        // View mode
        UpdateViewModeCheckMarks();

        // Show games
        UpdateShowGamesCheckMarks(_settings.ShowGames);

        // Filename preferences
        UpdateFilenameCheckMarks();

        // Gamepad / fuzzy / annotation
        ToggleGamepad.IsChecked = _settings.EnableGamePadNavigation;
        ToggleFuzzyMatching.IsChecked = _settings.EnableFuzzyMatching;
        ToggleAnnotationStripping.IsChecked = _settings.EnableAnnotationStripping;

        // Overlay buttons
        RetroAchievementButton.IsChecked = _settings.OverlayRetroAchievementButton;
        VideoLinkButton.IsChecked = _settings.OverlayOpenVideoButton;
        InfoLinkButton.IsChecked = _settings.OverlayOpenInfoButton;
    }

    private void UpdateLanguageCheckMarks(string lang)
    {
        // Check exactly the language menu item whose code matches the active language
        var checkedName = AvaloniaLanguageMenuService.GetMenuItemNameForLanguageCode(lang);
        foreach (var item in LanguageMenu.Items.OfType<MenuItem>())
        {
            item.IsChecked = AvaloniaLanguageMenuService.IsLanguageMenuItem(item.Name) &&
                             string.Equals(item.Name, checkedName, StringComparison.Ordinal);
        }
    }

    private void UpdateThumbnailSizeCheckMarks(int size)
    {
        AvaloniaMenuCheckMarkService.UpdateCheckedByTag(SizeMenu.Items.OfType<MenuItem>(), size);
    }

    private void UpdateButtonAspectRatioCheckMarks(string? ratio)
    {
        AvaloniaMenuCheckMarkService.UpdateCheckedByName(AspectRatioMenu.Items.OfType<MenuItem>(), ratio);
    }

    private void UpdateGamesPerPageCheckMarks(int page)
    {
        AvaloniaMenuCheckMarkService.UpdateCheckedByTag(GamesPerPageMenu.Items.OfType<MenuItem>(), page);
    }

    private void UpdateViewModeCheckMarks()
    {
        AvaloniaMenuCheckMarkService.SetViewModeCheckMarks(GridView, ListView, _viewModel.IsGridView);
    }

    private void UpdateShowGamesCheckMarks(string? mode)
    {
        AvaloniaMenuCheckMarkService.UpdateShowGamesCheckMarks(
            [ShowAll, ShowWithCover, ShowWithoutCover], mode);
    }

    private void UpdateFilenameCheckMarks()
    {
        var mode = _settings.FilenameDisplayMode;
        AvaloniaMenuCheckMarkService.UpdateFilenameDisplayModeCheckMarks(
            [FilenameDisplayOriginal, FilenameDisplayCleanUp, FilenameDisplayNoFilename], mode);
        DisplayMachineNameToggle.IsChecked = _settings.DisplayMachineName;

        AvaloniaMenuCheckMarkService.UpdateFilenameFontSizeCheckMarks(
            [FilenameFontSizeSmall, FilenameFontSizeNormal, FilenameFontSizeBig], _settings.FilenameFontSize);
        AvaloniaMenuCheckMarkService.UpdateMachineNameFontSizeCheckMarks(
            [MachineNameFontSizeSmall, MachineNameFontSizeNormal, MachineNameFontSizeBig],
            _settings.MachineNameFontSize);
    }

    // ── Language ──

    private async void ChangeLanguage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var lang = AvaloniaLanguageMenuService.GetLanguageCodeFromMenuItemName(item.Name) ?? "en";

            _settings.Language = lang;
            await _settings.SaveAsync();
            _localization.LoadLanguage(lang);
            UpdateLanguageCheckMarks(lang);
            _logger.Information("Language changed to {Language}", lang);
            _playSound.PlayNotificationSound();

            // WPF parity: LanguageMenuService.ChangeLanguageAsync restarts the app so
            // the new language applies everywhere (not just the partial live apply).
            var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
            await _quitSimpleLauncher.RestartApplicationAsync(messageBox);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ChangeLanguage_Click");
        }
    }

    // ── Button size ──

    private void ButtonSizeClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem { Tag: string tag } ||
                !int.TryParse(tag, CultureInfo.InvariantCulture, out var size))
            {
                return;
            }

            var applied = ApplyButtonSizeUi(size);
            _logger.Information("Thumbnail size changed to {Size}", applied);
            _playSound.PlayNotificationSound();
            ShowToast(_localization.GetString("ButtonSizeIcon", "Button Size"),
                $"{applied} {_localization.GetString("Px", "px")}");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ButtonSizeClick");
        }
    }

    /// <summary>
    ///     Slider twin of the "Set Button Size" menu (WPF ButtonSizeSliderValueChanged
    ///     parity): applies the size snapped to the menu's 50-px options and keeps the
    ///     persisted setting, the menu check mark and the slider handle in sync.
    /// </summary>
    private void CardSizeSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        try
        {
            ApplyButtonSizeUi((int)Math.Round(e.NewValue));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method CardSizeSlider_ValueChanged");
        }
    }

    /// <summary>
    ///     Applies a requested button size through the view model (snapped to the menu's
    ///     50-px options), then syncs the Button Size menu check mark and the slider handle.
    ///     Returns the applied size.
    /// </summary>
    private int ApplyButtonSizeUi(int requestedSize)
    {
        var applied = _viewModel.ApplyButtonSize(requestedSize);
        UpdateThumbnailSizeCheckMarks(applied);
        if (Math.Abs(CardSizeSlider.Value - applied) > 0.5) CardSizeSlider.Value = applied;
        return applied;
    }

    /// <summary>
    ///     Re-syncs the Button Size menu check mark and slider handle after a zoom action
    ///     (nav buttons, Ctrl+wheel) changed the card size.
    /// </summary>
    private void SyncButtonSizeUi()
    {
        var size = (int)_viewModel.CardWidth;
        UpdateThumbnailSizeCheckMarks(size);
        if (Math.Abs(CardSizeSlider.Value - size) > 0.5) CardSizeSlider.Value = size;
    }

    // ── Button aspect ratio ──

    private async void ButtonAspectRatioClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var ratio = item.Name ?? "Square";
            _settings.ButtonAspectRatio = ratio;
            await _settings.SaveAsync();
            // Binding-driven refresh (see NavToggleButtonAspectRatioButton_Click):
            // no library rescan, so no UI freeze on large collections.
            _viewModel.ButtonAspectRatio = ratio;
            UpdateButtonAspectRatioCheckMarks(ratio);
            _logger.Information("Button aspect ratio changed to {AspectRatio}", ratio);
            _playSound.PlayNotificationSound();
            ShowToast(_localization.GetString("ButtonAspectRatio", "Button Aspect Ratio"), ratio);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ButtonAspectRatioClickAsync");
        }
    }

    // ── Games per page ──

    private async void GamesPerPageClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem { Tag: string tag } ||
                !int.TryParse(tag, CultureInfo.InvariantCulture, out var page))
            {
                return;
            }

            if (page is 1000 or 10000 or 1000000)
            {
                var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
                var confirmation = await messageBox.ShowDialogAsync(new UserDialogRequest("WarningSettingupaveryhighnumberofgamesperpage", "Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning, ["AreYouSureYouWantToProceed"]));
                if (confirmation != MessageBoxResult.Yes)
                {
                    UpdateGamesPerPageCheckMarks(_settings.GamesPerPage);
                    return;
                }
            }

            _settings.GamesPerPage = page;
            await _settings.SaveAsync();
            UpdateGamesPerPageCheckMarks(page);
            _viewModel.ConfigurePagination(page);
            _logger.Information("Games per page changed to {GamesPerPage}", page);
            await _viewModel.ReloadGamesAsync();
            _playSound.PlayNotificationSound();
            var preferenceSavedTemplate =
                _localization.GetString("Preferencesavedgamesperpage", "Preference saved: {0} games per page.");
            ShowToast(_localization.GetString("GamesPerPage", "Games Per Page"),
                string.Format(CultureInfo.InvariantCulture, preferenceSavedTemplate, page));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method GamesPerPageClickAsync");
        }
    }

    // ── View mode ──

    private void ChangeViewMode_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            _viewModel.IsGridView = string.Equals(item.Name, "GridView", StringComparison.Ordinal);
            _settings.ViewMode = _viewModel.IsGridView ? "GridView" : "ListView";
            _logger.Information("View mode changed to {ViewMode}", _settings.ViewMode);
            _ = _settings.SaveAsync().ContinueWith(t =>
            {
                if (t.IsFaulted) _logger.Warning(t.Exception, "Failed to save view mode preference");
            }, TaskContinuationOptions.OnlyOnFaulted);
            UpdateViewModeCheckMarks();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ChangeViewMode_Click");
        }
    }

    // ── Show games filter ──

    private async void ShowGamesClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var mode = item.Name switch
            {
                "ShowWithCover" => "ShowWithCover",
                "ShowWithoutCover" => "ShowWithoutCover",
                _ => "ShowAll"
            };

            _settings.ShowGames = mode;
            await _settings.SaveAsync();
            UpdateShowGamesCheckMarks(mode);
            await _viewModel.ReloadGamesAsync();
            _logger.Information("Show games filter changed to {ShowGamesMode}", mode);
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method ShowGamesClickAsync");
        }
    }

    // ── Filename preferences ──

    private async void FilenameDisplayMode_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var mode = item.Name switch
            {
                "FilenameDisplayCleanUp" => "CleanUp",
                "FilenameDisplayNoFilename" => "NoFilename",
                _ => "Original"
            };

            _settings.FilenameDisplayMode = mode;
            await _settings.SaveAsync();
            UpdateFilenameCheckMarks();
            // In-place caption refresh: the mode only changes the title text, so no
            // library rescan is needed (a full reload rescans every system and resets
            // the view to All Games, hanging large libraries on this click).
            _viewModel.RefreshFilenameDisplayTitles();
            _logger.Information("Filename display mode changed to {FilenameDisplayMode}", mode);
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FilenameDisplayMode_ClickAsync");
        }
    }

    private async void DisplayMachineName_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            _settings.DisplayMachineName = item.IsChecked;
            await _settings.SaveAsync();
            UpdateFilenameCheckMarks();
            // In-place refresh: show/hide the MAME description line on the loaded cards.
            // A full reload would rescan every system and reset the current view.
            _viewModel.RefreshMachineNameVisibility();
            _logger.Information("Display machine name changed to {DisplayMachineName}", _settings.DisplayMachineName);
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method DisplayMachineName_ClickAsync");
        }
    }

    private async void FilenameFontSize_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var size = item.Name switch
            {
                "FilenameFontSizeSmall" => "Small",
                "FilenameFontSizeBig" => "Big",
                _ => "Normal"
            };

            _settings.FilenameFontSize = size;
            await _settings.SaveAsync();
            _viewModel.CaptionFontSize = size switch
            {
                "Small" => 11,
                "Big" => 16,
                _ => 13
            };
            UpdateFilenameCheckMarks();
            _logger.Information("Filename font size changed to {FontSize}", size);
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method FilenameFontSize_ClickAsync");
        }
    }

    private async void MachineNameFontSize_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not MenuItem item) return;

            var size = item.Name switch
            {
                "MachineNameFontSizeSmall" => "Small",
                "MachineNameFontSizeBig" => "Big",
                _ => "Normal"
            };

            _settings.MachineNameFontSize = size;
            await _settings.SaveAsync();
            _viewModel.MachineNameFontSize = size switch
            {
                "Small" => 13,
                "Big" => 17,
                _ => 15
            };
            UpdateFilenameCheckMarks();
            _logger.Information("Machine name font size changed to {FontSize}", size);
            _playSound.PlayNotificationSound();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method MachineNameFontSize_ClickAsync");
        }
    }

    // ── Phase 4.1 windows ──

    private async void EditLinks_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening link settings window");

            var window = _serviceProvider.GetRequiredService<SetLinksWindow>();
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method EditLinks_Click");
        }
    }

    private async void SetGamepadDeadZone_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening gamepad dead zone settings window");

            var window = _serviceProvider.GetRequiredService<SetGamepadDeadZoneWindow>();
            await window.ShowDialog(this);

            // Apply the new dead zone values to the running controller
            _gamePadController.DeadZoneX = _settings.DeadZoneX;
            _gamePadController.DeadZoneY = _settings.DeadZoneY;
            if (_settings.EnableGamePadNavigation)
            {
                await _gamePadController.StopAsync();
                await _gamePadController.StartAsync();
            }
            else
            {
                // WPF parity: also stop the controller when gamepad navigation is off,
                // in case anything (e.g. the settings dialog) left it running.
                await _gamePadController.StopAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SetGamepadDeadZone_Click");
        }
    }

    private async void SetFuzzyMatchingThreshold_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening fuzzy matching settings window");

            var window = _serviceProvider.GetRequiredService<SetFuzzyMatchingWindow>();
            await window.ShowDialog(this);

            // WPF parity: a changed threshold only takes effect on the next library scan.
            // Fuzzy matching is scoped to the selected system, so only refresh when one is
            // selected; mixed views keep their exact/stripped covers.
            if (_settings.EnableFuzzyMatching && !string.IsNullOrEmpty(_viewModel.SelectedSystem))
            {
                _viewModel.StatusText = _localization.GetString("ReloadingGames", "Reloading games...");
                await _viewModel.RefreshCurrentViewAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SetFuzzyMatchingThreshold_Click");
        }
    }

    private async void SoundConfiguration_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening sound configuration window");

            var window = _serviceProvider.GetRequiredService<SoundConfigurationWindow>();
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SoundConfiguration_Click");
        }
    }

    private async void DownloadImagePack_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Information("Opening image pack downloader window");

            var window = _serviceProvider.GetRequiredService<DownloadImagePackWindow>();
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method DownloadImagePack_Click");
        }
    }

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

    // ── System Selection Screen (WPF DisplaySystemSelectionScreenAsync parity) ──

    /// <summary>
    ///     Refreshes everything that depends on system.xml after a configuration change and
    ///     returns to the system selection view. Shared by the Easy Mode, Expert Mode and
    ///     system-selection-grid edit flows.
    /// </summary>
    private async Task RefreshAfterSystemConfigurationChangeAsync()
    {
        _logger.Debug("Refreshing the UI after a system configuration change");
        await RunWithLoadingOverlayAsync(
            _localization.GetString("Loadingsystems", "Loading systems..."),
            async () =>
            {
                await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                // Refresh the view-model's system snapshot + counts: without this, opening a
                // newly added system filters the stale snapshot and shows 0 games.
                await _viewModel.ReloadSystemsAfterConfigurationChangeAsync();
                GlobalSearchSection.RefreshSystemNames();
                RefreshSidebarCounts();
                await ShowSystemSelectionScreenAsync();
            });
    }

    /// <summary>
    ///     Shows the system selection grid and hides all other content panels.
    ///     Mirrors WPF's DisplaySystemSelectionScreenAsync which populates the
    ///     GameFileGrid with clickable system icon buttons.
    /// </summary>
    private async Task ShowSystemSelectionScreenAsync()
    {
        // WPF parity: the system selection screen implies no active system. WPF's
        // UiResetService clears the System ComboBox before displaying this screen
        // (SetSystemComboBoxSelectedItem(null)). Keeping the previous selection here
        // made a system card click a no-op after closing Edit System: setting the
        // ComboBox to the identical item raises no SelectionChanged, so the games
        // were never loaded. A restart worked because UiResetService clears it.
        SystemComboBox.SelectedItem = null;
        _viewModel.SelectedSystem = "";

        // WPF parity: both the top system-selection bar and the status bar are hidden
        // while the full-screen system selection grid is shown
        // (SystemSelectionOrchestratorService lines 115-116).
        TopSystemSelection.IsVisible = false;
        StatusBarArea.IsVisible = false;
        FavoritesSectionRoot.IsVisible = false;
        PlayHistorySectionRoot.IsVisible = false;
        GlobalSearchSectionRoot.IsVisible = false;
        GameBrowserPanel.IsVisible = false;
        SystemSelectionRoot.IsVisible = true;

        await PopulateSystemSelectionGridAsync();
    }

    /// <summary>
    ///     Populates the system selection grid with clickable system cards
    ///     (icon + name), mirroring WPF PopulateSystemSelectionGridAsync.
    ///     Card creation and background icon decoding are delegated to
    ///     <see cref="SystemSelectionGridBuilder" />.
    /// </summary>
    private Task PopulateSystemSelectionGridAsync()
    {
        SystemSelectionWrapPanel.Children.Clear();
        NoSystemsConfiguredMessage.IsVisible = false;

        var systems = _systemManagerService.LoadSystems()
            .OrderBy(static s => s.SystemName, StringComparer.Ordinal)
            .ToList();

        _logger.Debug("System selection grid loaded {Count} configured system(s)", systems.Count);

        if (systems.Count == 0)
        {
            NoSystemsConfiguredMessage.IsVisible = true;
            return Task.CompletedTask;
        }

        // Rebuild sidebar data so icon paths are resolved
        var populateStopwatch = Stopwatch.StartNew();
        _viewModel.PopulateSidebar(systems);
        _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
        _logger.Debug("Sidebar icon paths resolved in {ElapsedMilliseconds} ms",
            populateStopwatch.ElapsedMilliseconds);

        _systemSelectionGridBuilder.Populate(
            SystemSelectionWrapPanel,
            _viewModel.Sidebar.Systems,
            _settings.ThumbnailSizeForSystem,
            SelectSystemCard,
            systemName => SystemComboBox.SelectedItem = systemName,
            systemName => EditSystemFromGridAsync(systemName),
            systemName => _ = DeleteSystemFromGridAsync(systemName));
        return Task.CompletedTask;
    }

    /// <summary>
    ///     System card click - sets the System ComboBox to the clicked system,
    ///     which fires the orchestrator pipeline that loads games and returns
    ///     to the game browser.
    /// </summary>
    private void SelectSystemCard(string systemName)
    {
        if (string.IsNullOrEmpty(systemName)) return;

        _playSound.PlayNotificationSound();
        _logger.Debug("System card clicked: selecting {System}", systemName);
        SystemComboBox.SelectedItem = systemName;
    }

    /// <summary>
    ///     Opens Edit System for the specified system, then refreshes the grid.
    /// </summary>
    private async void EditSystemFromGridAsync(string systemName)
    {
        try
        {
            _playSound.PlayNotificationSound();
            _logger.Information("Opening Edit System window for {System}", systemName);
            var factory = _serviceProvider.GetRequiredService<Func<string?, EditSystemWindow>>();
            var editWindow = factory(systemName);
            await editWindow.ShowDialog(this);
            await RefreshAfterSystemConfigurationChangeAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error editing system from grid");
        }
    }

    /// <summary>
    ///     Deletes a system after confirmation, then refreshes the grid.
    /// </summary>
    private async Task DeleteSystemFromGridAsync(string systemName)
    {
        try
        {
            var messageBox = _serviceProvider.GetRequiredService<IUserDialogService>();
            var result = await messageBox.ShowDialogAsync(UserDialogRequest.Question("Areyousureyouwanttodeletethis", "Confirmation"));
            if (result != MessageBoxResult.Yes) return;

            _logger.Information("Deleting system {System}", systemName);
            _playSound.PlayNotificationSound();

            await RunWithLoadingOverlayAsync(
                _localization.GetString("Loadingsystems", "Loading systems..."),
                async () =>
                {
                    var writer = _serviceProvider.GetRequiredService<ISystemConfigurationWriterService>();
                    await writer.DeleteSystemAsync(systemName);

                    await _systemSelectionOrchestrator.ReloadAfterConfigurationChangeAsync();
                    // The view model keeps its own system snapshot (_allSystems): without
                    // refreshing it the deleted system's folders are still scanned by the
                    // cross-system views and its games remain visible/launchable.
                    await _viewModel.ReloadSystemsAfterConfigurationChangeAsync();
                    GlobalSearchSection.RefreshSystemNames();
                    RefreshSidebarCounts();
                    await ShowSystemSelectionScreenAsync();
                });

            await messageBox.ShowAsync(UserDialogRequest.Info(
                UserDialogText.Concat(UserDialogText.Localized("System"),
                    UserDialogText.Literal(" '" + systemName + "' "),
                    UserDialogText.Localized("hasbeendeleted")),
                UserDialogText.Localized("Info")));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error deleting system from grid");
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
                _logger.Error("Unable to open the donation link from the menu: invalid or unreachable URL");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Unable to open the donation link from the menu");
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
                _logger.Error("Unable to open the AppData folder: {Path}", appDataPath);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method OpenAppDataPath_Click");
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
