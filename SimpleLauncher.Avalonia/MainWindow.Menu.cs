using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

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
            // Re-slice the current view in place: ReloadGamesAsync would rescan every system,
            // clear the selected system/search/favorites and jump back to All Games.
            _viewModel.ReapplyPaginationAfterPageSizeChange();
            _logger.Information("Games per page changed to {GamesPerPage}", page);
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

    #endregion
}
