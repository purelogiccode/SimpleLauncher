#if WINDOWS
using SimpleLauncher.Avalonia.Services.TakeScreenshot;
using AvaloniaWindowScreenshot = SimpleLauncher.Avalonia.Services.TakeScreenshot.WindowScreenshot;
// WindowManager is compiled out of the Linux/macOS assembly (LB-12), so the alias is too.
using CoreWindowManager = SimpleLauncher.Core.Services.TakeScreenshot.WindowManager;
using SimpleLauncher.Core.Services.Lifecycle;
#endif
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CleanAndDeleteFiles;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.RetroAchievements;
using ILogger = Serilog.ILogger;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.ContextMenus;

/// <summary>
///     Implements context menu actions for game items such as favorites, media viewing,
///     screenshots, and deletion (port of the WPF ContextMenuFunctions).
/// </summary>
internal class AvaloniaContextMenuFunctions(
    ILogger logErrors,
    IMessageBoxLibraryService messageBox,
    PlaySoundEffects playSoundEffects,
    IMameDataService mameData,
    IConfiguration configuration,
    IFindCoverImageService findCoverImage,
    LocalizationService localization,
    IServiceProvider? serviceProvider = null)
{
    private readonly IConfiguration _configuration = configuration;
    private readonly IFindCoverImageService _findCoverImage = findCoverImage;
    private readonly LocalizationService _localization = localization;
    private readonly ILogger _logErrors = logErrors;
    private readonly IMameDataService _mameData = mameData;
    private readonly IMessageBoxLibraryService _messageBox = messageBox;
    private readonly PlaySoundEffects _playSoundEffects = playSoundEffects;
    private readonly IServiceProvider? _serviceProvider = serviceProvider;

    private T Resolve<T>() where T : notnull
    {
        var provider = _serviceProvider ??
                       throw new InvalidOperationException("Service provider is not available.");
        return provider.GetRequiredService<T>();
    }

    private RetroAchievementsManager RaManager =>
        field ??= Resolve<RetroAchievementsManager>();

    private IRetroAchievementsHasherTool RaHasherTool =>
        field ??= Resolve<IRetroAchievementsHasherTool>();

    private IRetroAchievementsSystemMatcher RaSystemMatcher => field ??=
        Resolve<IRetroAchievementsSystemMatcher>();

    private string GetStatus(string key, string fallback)
    {
        return _localization.GetString(key) is { } s && !string.Equals(s, key, StringComparison.OrdinalIgnoreCase)
            ? s
            : fallback;
    }

    /// <summary>
    ///     Resolves the emulator to use: the emulator selected in the toolbar combo box
    ///     when present, otherwise the system's first configured emulator.
    /// </summary>
    public static string? ResolveEmulatorName(AvaloniaRightClickContext context)
    {
        if (!string.IsNullOrWhiteSpace(context.MainViewModel.SelectedEmulatorName))
            return context.MainViewModel.SelectedEmulatorName;

        return context.SelectedSystemManager.GetSystem(context.SelectedSystemName)?.Emulators.FirstOrDefault()
            ?.EmulatorName;
    }

    /// <summary>
    ///     Adds a game to the favorites list, updates the UI, and notifies the user.
    /// </summary>
    public async Task AddToFavoritesAsync(AvaloniaRightClickContext context)
    {
        try
        {
            // Add the new favorite if it doesn't already exist (file name + system, WPF parity)
            var alreadyFavorite = context.FavoritesManager.IsFavorite(
                context.FileNameWithExtension, context.SelectedSystemName);

            if (!alreadyFavorite)
            {
                await context.FavoritesManager.AddFavoriteAsync(
                    context.FileNameWithExtension, context.SelectedSystemName);

                _playSoundEffects.PlayNotificationSound();

                if (context.SourceCard is { } card) card.IsFavorite = true;

                context.MainViewModel.StatusText = GetStatus("FileAddedToFavorites", "File added to favorites.");
                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Literal(context.FileNameWithExtension + " "), UserDialogText.Localized("Addedtofavorites")), UserDialogText.Localized("Added")));

                // Keep dependent UI (favorites table hearts, etc.) in sync.
                context.MainViewModel.RefreshFavoritesAndHistory();

                _logErrors.Information("[ContextMenu] Added '{File}' of system '{System}' to favorites",
                    context.FileNameWithExtension, context.SelectedSystemName);
            }
            else
            {
                _logErrors.Debug("[ContextMenu] '{File}' of system '{System}' is already in favorites",
                    context.FileNameWithExtension, context.SelectedSystemName);

                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Literal(context.FileNameWithExtension + " "), UserDialogText.Localized("isalreadyinfavorites")), UserDialogText.Localized("AlreadyFavorited")));
            }
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "An error occurred while adding a game to the favorites");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Erroraddingtofavorites", "Error"));
        }
    }

    /// <summary>
    ///     Removes a game from the favorites list, updates the UI, and notifies the user.
    /// </summary>
    public async Task RemoveFromFavoritesAsync(AvaloniaRightClickContext context)
    {
        try
        {
            var removed = await context.FavoritesManager.RemoveFavoriteAsync(
                context.FileNameWithExtension, context.SelectedSystemName);

            if (!removed)
            {
                _logErrors.Debug("[ContextMenu] No favorite entry found for '{File}' of system '{System}'",
                    context.FileNameWithExtension, context.SelectedSystemName);
                return;
            }

            _playSoundEffects.PlayTrashSound();

            if (context.SourceCard is { } card) card.IsFavorite = false;

            context.MainViewModel.StatusText = GetStatus("FileRemovedFromFavorites", "File removed from favorites.");
            await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Literal(context.FileNameWithExtension + " "), UserDialogText.Localized("Removedfromfavorites")), UserDialogText.Localized("Removed")));

            context.OnFavoriteRemoved?.Invoke();
            context.MainViewModel.RefreshFavoritesAndHistory();

            _logErrors.Information("[ContextMenu] Removed '{File}' of system '{System}' from favorites",
                context.FileNameWithExtension, context.SelectedSystemName);
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "An error occurred while removing a game from favorites");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Errorremovingfromfavorites", "Error"));
        }
    }

    /// <summary>
    ///     Launches the game using the currently selected (or first configured) emulator.
    /// </summary>
    public async Task LaunchGameAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("LaunchingGame", "Launching game...");

        var system = context.SelectedSystemManager.GetSystem(context.SelectedSystemName);
        if (system is null || string.IsNullOrEmpty(system.Emulators.FirstOrDefault()?.EmulatorName))
        {
            // Expected condition (no system/emulator configured); user is notified via the message box.
            _logErrors.Information(
                "[ContextMenu] Launch requested but no system or emulator is configured for '{System}'",
                context.SelectedSystemName);
            await _messageBox.CouldNotLaunchThisGameAsync(GetLogFilePath(), _logErrors);
            return;
        }

        if (string.IsNullOrEmpty(context.FilePath))
        {
            _logErrors.Information("[ContextMenu] Launch requested but FilePath is null or empty");
            await _messageBox.CouldNotLaunchThisGameAsync(GetLogFilePath(), _logErrors);
            return;
        }

        var selectedEmulatorName = ResolveEmulatorName(context);
        if (string.IsNullOrEmpty(selectedEmulatorName))
        {
            _logErrors.Information("[ContextMenu] Launch requested but no emulator name was resolved");
            await _messageBox.CouldNotLaunchThisGameAsync(GetLogFilePath(), _logErrors);
            return;
        }

        _playSoundEffects.PlayNotificationSound();

        _logErrors.Information("[ContextMenu] Launching '{File}' with emulator '{Emulator}' (system '{System}')",
            context.FilePath, selectedEmulatorName, context.SelectedSystemName);

        await context.MainViewModel.LaunchGameAtPathAsync(context.FilePath, context.SelectedSystemName);
    }

    /// <summary>
    ///     Opens a video link for the specified game in the default browser.
    /// </summary>
    public async Task OpenVideoLinkAsync(AvaloniaRightClickContext context)
    {
        var searchTerm = ResolveSearchTerm(context);
        var searchUrl =
            $"{context.Settings.VideoUrl}{Uri.EscapeDataString($"{searchTerm} {context.SelectedSystemName}")}";

        try
        {
            _logErrors.Debug("[ContextMenu] Opening video link: {Url}", searchUrl);
            OpenUrl(searchUrl);
        }
        catch (Win32Exception ex) when (ex.Message.Contains("No application is associated",
                                            StringComparison.OrdinalIgnoreCase)
                                        || ex.Message.Contains("No hay ninguna aplicación asociada",
                                            StringComparison.OrdinalIgnoreCase))
        {
            _logErrors.Error(ex,
                "Win32Exception: No default application configured for opening web links (Video Link)");
            await _messageBox.ShowAsync(UserDialogRequest.Error("NoDefaultBrowserConfiguredMessage", "Error"));
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "There was a problem opening the Video Link");
            context.MainViewModel.StatusText = GetStatus("ErrorOpeningVideoLink", "Error opening video link.");
            await _messageBox.ShowAsync(UserDialogRequest.Error("TherewasaproblemopeningtheVideo", "Error", additionalMessageKeys: ["Ensureyouhaveadefaultbrowserinstalled"]));
        }
    }

    /// <summary>
    ///     Opens an information link for the specified game in the default browser.
    /// </summary>
    public async Task OpenInfoLinkAsync(AvaloniaRightClickContext context)
    {
        var searchTerm = ResolveSearchTerm(context);
        var searchUrl =
            $"{context.Settings.InfoUrl}{Uri.EscapeDataString($"{searchTerm} {context.SelectedSystemName}")}";

        try
        {
            _logErrors.Debug("[ContextMenu] Opening info link: {Url}", searchUrl);
            OpenUrl(searchUrl);
        }
        catch (Win32Exception ex) when (ex.Message.Contains("No application is associated",
                                            StringComparison.OrdinalIgnoreCase)
                                        || ex.Message.Contains("No hay ninguna aplicación asociada",
                                            StringComparison.OrdinalIgnoreCase))
        {
            _logErrors.Error(ex,
                "Win32Exception: No default application configured for opening web links (Info Link)");
            await _messageBox.ShowAsync(UserDialogRequest.Error("NoDefaultBrowserConfiguredMessage", "Error"));
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "There was a problem opening the Info Link");
            context.MainViewModel.StatusText = GetStatus("ErrorOpeningInfoLink", "Error opening info link.");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Therewasaproblemopeningthe", "Error", additionalMessageKeys: ["Ensureyouhaveadefaultbrowserinstalled"]));
        }
    }

    /// <summary>
    ///     Opens the ROM history window for the specified game.
    /// </summary>
    public async Task OpenRomHistoryWindowAsync(AvaloniaRightClickContext context)
    {
        var romName = context.FileNameWithoutExtension.ToLowerInvariant();
        var searchTerm = ResolveSearchTerm(context);

        try
        {
            var historyWindow = Resolve<RomHistoryWindow>();
            historyWindow.Initialize(romName, context.SelectedSystemName, searchTerm);
            historyWindow.Show(context.OwnerWindow);

            _logErrors.Debug("[ContextMenu] Opened ROM history window for '{File}' (system '{System}')",
                context.FileNameWithoutExtension, context.SelectedSystemName);
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "There was a problem opening the History window");
            context.MainViewModel.StatusText = GetStatus("ErrorOpeningROMHistory", "Error opening ROM history.");
            await _messageBox.ShowAsync(UserDialogRequest.Error("TherewasaproblemopeningtheHistorywindow", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    /// <summary>
    ///     Opens the RetroAchievements window for the specified game, performing hash
    ///     calculation and game lookup (full WPF flow).
    /// </summary>
    public async Task OpenRetroAchievementsWindowAsync(AvaloniaRightClickContext context)
    {
        string? tempExtractionPath = null;
        var loadingStateShown = false;
        try
        {
            var settings = context.Settings;

            // WPF parity: guard against empty fileNameWithoutExtension
            var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(context.FilePath);
            if (string.IsNullOrEmpty(fileNameWithoutExtension))
            {
                _logErrors.Debug("[RA Service] File name without extension is empty");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Therewasanerror", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
                return;
            }

            if (string.IsNullOrWhiteSpace(settings.RaApiKey) || string.IsNullOrWhiteSpace(settings.RaUsername))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info("YouneedtoaddRetroAchievementlogin", "Attention"));
                _playSoundEffects.PlayNotificationSound();

                var raSettingsWindow = Resolve<RetroAchievementsSettingsWindow>();
                await raSettingsWindow.ShowDialog(context.OwnerWindow);

                // If user didn't save credentials, or saved empty ones, return
                if (string.IsNullOrWhiteSpace(settings.RaApiKey) ||
                    string.IsNullOrWhiteSpace(settings.RaUsername))
                {
                    return;
                }
            }

            _logErrors.Debug($"[RA Service] Original system name: {context.SelectedSystemName}");
            var raSystemName = RaSystemMatcher.GetBestMatchSystemName(context.SelectedSystemName);
            _logErrors.Debug($"[RA Service] Resolved system name: {raSystemName}");

            var system = context.SelectedSystemManager.GetSystem(context.SelectedSystemName);

            // Check if system is supported for RetroAchievements
            if (!RaHasherTool.IsSystemSupportedForHashing(context.SelectedSystemName))
            {
                _logErrors.Debug(
                    $"[RA Service] System '{context.SelectedSystemName}' is not supported for RetroAchievements.");

                var messageBoxResult = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("SimpleLaunchercouldnotcalculate", "RetroAchievements", additionalMessageKeys: ["DoyouwanttoopentheglobalRetroAchievements"]));
                if (messageBoxResult == MessageBoxResult.Yes)
                {
                    _playSoundEffects.PlayNotificationSound();
                    context.MainViewModel.StatusText =
                        GetStatus("OpeningRetroAchievements", "Opening RetroAchievements...");
                    var retroAchievementsWindow = Resolve<RetroAchievementsWindow>();
                    retroAchievementsWindow.Show(context.OwnerWindow);
                }

                return;
            }

            // Disable Hash calculation for systems that Group Files by Folder
            if (system is { GroupByFolder: true })
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error("simpleLauncherdoesnotsupportRetroAchievementshashofSystems", "Error", additionalMessageKeys: ["pleaseedittheSystemsettingsanddisablethe"]));
                _logErrors.Debug(
                    "[RA Service] 'Simple Launcher' does not support RetroAchievements hash of systems Grouped by Folder");
                _logErrors.Debug(
                    "[RA Service] Please edit the system settings and disable the 'Group Files by Folder' option");
                return;
            }

            if (!File.Exists(context.FilePath))
            {
                _logErrors.Debug($"[RA Service] File not found at {context.FilePath}");
                // Expected user condition (the file was moved/deleted): Information so it
                // never reaches the bug-report sink.
                _logErrors.Information($"[RA Service] File not found at {context.FilePath}");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            if (string.IsNullOrEmpty(raSystemName))
            {
                _logErrors.Debug("[RA Service] SystemName is null or empty after matching");
                // Expected user condition (unsupported/unmatched game): Information.
                _logErrors.Information("[RA Service] SystemName is null or empty after matching");

                var messageBoxResult = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("SimpleLaunchercouldnotcalculate", "RetroAchievements", additionalMessageKeys: ["DoyouwanttoopentheglobalRetroAchievements"]));
                if (messageBoxResult == MessageBoxResult.Yes)
                {
                    _playSoundEffects.PlayNotificationSound();
                    context.MainViewModel.StatusText =
                        GetStatus("OpeningRetroAchievements", "Opening RetroAchievements...");
                    var retroAchievementsWindow = Resolve<RetroAchievementsWindow>();
                    retroAchievementsWindow.Show(context.OwnerWindow);
                }

                return;
            }

            var preparingRaMsg = GetStatus("CalculatingGameHash", "Calculating Game Hash... Please wait.");

            // Show loading overlay before starting the hash calculation
            context.MainViewModel.SetLoadingState(true, preparingRaMsg);
            loadingStateShown = true;
            context.MainViewModel.StatusText = preparingRaMsg;

            // Allow the UI to render the overlay before starting CPU-intensive hash calculation
            await Task.Delay(100);

            var raHashResult = await RaHasherTool.GetGameHashForRetroAchievementsAsync(
                context.FilePath, raSystemName, system?.FileFormatsToLaunch ?? [], context.MainViewModel, _logErrors);

            if (string.Equals(raHashResult.ExtractionErrorMessage, "System selection cancelled by user.",
                    StringComparison.Ordinal))
            {
                _logErrors.Debug("[RA Service] User cancelled RetroAchievements hashing");
                return;
            }

            var hash = raHashResult.Hash;
            tempExtractionPath = raHashResult.TempExtractionPath;

            // Prioritize checking if a hash was successfully obtained.
            if (string.IsNullOrEmpty(hash))
            {
                _logErrors.Debug(
                    $"[RA Service] Failed to get hash for '{context.FileNameWithoutExtension}' (System: {raSystemName}). Reason: {raHashResult.ExtractionErrorMessage}");

                if (raHashResult.ExtractionErrorMessage?.Contains("not supported for RetroAchievements hashing",
                        StringComparison.OrdinalIgnoreCase) == true
                    || raHashResult.IsExtractionSuccessful)
                {
                    var messageBoxResult = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("SimpleLaunchercouldnotcalculate", "RetroAchievements", additionalMessageKeys: ["DoyouwanttoopentheglobalRetroAchievements"]));
                    if (messageBoxResult == MessageBoxResult.Yes)
                    {
                        _playSoundEffects.PlayNotificationSound();
                        context.MainViewModel.StatusText =
                            GetStatus("OpeningRetroAchievements", "Opening RetroAchievements...");
                        var retroAchievementsWindow = Resolve<RetroAchievementsWindow>();
                        retroAchievementsWindow.Show(context.OwnerWindow);
                    }
                }
                else
                {
                    await _messageBox.ExtractionFailedMessageBoxAsync();
                }

                return;
            }

            _logErrors.Debug($"[RA Service] Successfully obtained hash: {hash}");

            // Use the lookup method from RetroAchievementsManager
            var matchedGame = RaManager.GetGameInfoByHash(hash);

            if (matchedGame != null)
            {
                _logErrors.Debug(
                    $"[RA Service] Found match for hash: {hash} -> {matchedGame.Title} (ID: {matchedGame.Id})");

                var achievementsWindow = Resolve<RetroAchievementsForAGameWindow>();
                achievementsWindow.Initialize(matchedGame.Id, context.FileNameWithoutExtension);
                achievementsWindow.Show(context.OwnerWindow);
            }
            else
            {
                _logErrors.Debug($"[RA Service] No match found for hash: {hash}");

                var messageBoxResult = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("SimpleLaunchercouldnotcalculate", "RetroAchievements", additionalMessageKeys: ["DoyouwanttoopentheglobalRetroAchievements"]));
                if (messageBoxResult == MessageBoxResult.Yes)
                {
                    _playSoundEffects.PlayNotificationSound();
                    context.MainViewModel.StatusText =
                        GetStatus("OpeningRetroAchievements", "Opening RetroAchievements...");
                    var retroAchievementsWindow = Resolve<RetroAchievementsWindow>();
                    retroAchievementsWindow.Show(context.OwnerWindow);
                }
            }
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex,
                $"[RA Service] An unexpected error occurred while processing achievements for {context.FileNameWithoutExtension}.");
            await _messageBox.ShowAsync(UserDialogRequest.Error("CouldNotOpenAchievementsWindow", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
        finally
        {
            // Only decrement when this call incremented: every early return before the
            // hash calculation must not clear another operation's loading overlay.
            if (loadingStateShown) context.MainViewModel.SetLoadingState(false);

            // --- Remove temporary extraction folder ---
            if (!string.IsNullOrEmpty(tempExtractionPath))
            {
                await CleanTempFolder.CleanupTempDirectoryAsync(tempExtractionPath);
                _logErrors.Debug($"[RA Service] Cleaned up temporary extraction folder: {tempExtractionPath}");
            }
        }
    }

    /// <summary>Opens the cover image for the specified game in an image viewer window.</summary>
    public async Task OpenCoverAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningCoverImage", "Opening cover image...");

        var baseDirectory = PathHelper.BaseFolder;
        var resolvedSystemImageFolder = PathHelper.ResolveRelativeToAppDirectory(
            context.SelectedSystemManager.GetSystem(context.SelectedSystemName)?.SystemImageFolder);
        var globalImageDirectory = Path.Combine(baseDirectory, "images", context.SelectedSystemName);
        var imageExtensions = _configuration.GetValue<string[]>("ImageExtensions") ?? [".png", ".jpg", ".jpeg"];

        if (TryFindImage(resolvedSystemImageFolder, context.FileNameWithoutExtension, imageExtensions,
                out var foundImagePath)
            || TryFindImage(globalImageDirectory, context.FileNameWithoutExtension, imageExtensions,
                out foundImagePath))
        {
            _logErrors.Debug("[ContextMenu] Opening cover image '{ImagePath}' for '{File}'", foundImagePath,
                context.FileNameWithoutExtension);

            var imageViewerWindow = Resolve<ImageViewerWindow>();
            imageViewerWindow.LoadImagePath(foundImagePath);
            imageViewerWindow.Show(context.OwnerWindow);
        }
        else
        {
            _logErrors.Debug("[ContextMenu] No cover image found for '{File}' (system '{System}')",
                context.FileNameWithoutExtension, context.SelectedSystemName);

            await _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnocoverfileassociated", "Covernotfound"));
        }
    }

    /// <summary>Opens the title snapshot image for the specified game in an image viewer window.</summary>
    public async Task OpenTitleSnapshotAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningTitleSnapshot", "Opening title snapshot...");
        await OpenImageInSubfolderAsync(context, Path.Combine("title_snapshots", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnotitlesnapshot", "TitleSnapshotnotfound")));
    }

    /// <summary>Opens the gameplay snapshot image for the specified game in an image viewer window.</summary>
    public async Task OpenGameplaySnapshotAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningGameplaySnapshot", "Opening gameplay snapshot...");
        await OpenImageInSubfolderAsync(context, Path.Combine("gameplay_snapshots", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnogameplaysnapshot", "GameplaySnapshotnotfound")));
    }

    /// <summary>Opens the cart image for the specified game in an image viewer window.</summary>
    public async Task OpenCartAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningCartImage", "Opening cart image...");
        await OpenImageInSubfolderAsync(context, Path.Combine("carts", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnocartfile", "Cartnotfound")));
    }

    /// <summary>Plays the video file for the specified game using the default media player.</summary>
    public async Task PlayVideoAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("PlayingVideo", "Playing video...");
        var videoDirectory = Path.Combine(PathHelper.BaseFolder, "videos", context.SelectedSystemName);
        string[] videoExtensions = [".mp4", ".avi", ".mkv"];

        foreach (var extension in videoExtensions)
        {
            var videoPath = Path.Combine(videoDirectory, context.FileNameWithoutExtension + extension);
            if (!File.Exists(videoPath)) continue;

            _logErrors.Debug("[ContextMenu] Playing video '{VideoPath}' for '{File}'", videoPath,
                context.FileNameWithoutExtension);

            OpenUrlOrFile(videoPath);
            return;
        }

        _logErrors.Debug("[ContextMenu] No video file found for '{File}' (system '{System}')",
            context.FileNameWithoutExtension, context.SelectedSystemName);

        await _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnovideofile", "Videonotfound"));
    }

    /// <summary>Opens the PDF manual for the specified game using the default PDF viewer.</summary>
    public async Task OpenManualAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningManual", "Opening manual...");
        await OpenPdfInSubfolderAsync(context, Path.Combine("manuals", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnomanual", "Manualnotfound")),
            () => _messageBox.ShowAsync(UserDialogRequest.Error("Failedtoopenthemanual", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"])));
    }

    /// <summary>Opens the PDF walkthrough for the specified game using the default PDF viewer.</summary>
    public async Task OpenWalkthroughAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningWalkthrough", "Opening walkthrough...");
        await OpenPdfInSubfolderAsync(context, Path.Combine("walkthrough", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnowalkthrough", "Walkthroughnotfound")),
            () => _messageBox.ShowAsync(UserDialogRequest.Error("Failedtoopenthewalkthroughfile", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"])));
    }

    /// <summary>Opens the cabinet image for the specified game in an image viewer window.</summary>
    public async Task OpenCabinetAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningCabinetImage", "Opening cabinet image...");
        await OpenImageInSubfolderAsync(context, Path.Combine("cabinets", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnocabinetfile", "Cabinetnotfound")));
    }

    /// <summary>Opens the flyer image for the specified game in an image viewer window.</summary>
    public async Task OpenFlyerAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningFlyerImage", "Opening flyer image...");
        await OpenImageInSubfolderAsync(context, Path.Combine("flyers", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("Thereisnoflyer", "Flyernotfound")));
    }

    /// <summary>Opens the PCB (printed circuit board) image for the specified game in an image viewer window.</summary>
    public async Task OpenPcbAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("OpeningPCBImage", "Opening PCB image...");
        await OpenImageInSubfolderAsync(context, Path.Combine("pcbs", context.SelectedSystemName),
            () => _messageBox.ShowAsync(UserDialogRequest.Info("ThereisnoPCBfile", "PCBnotfound")));
    }

    /// <summary>
    ///     Launches the specified game, waits for its window to appear, lets the user pick
    ///     the window, captures a screenshot, and saves it as the game's cover image.
    ///     Windows-only: the Win32 capture code is compiled into the net11.0-windows target,
    ///     so other platforms log an Information message and return (LB-04).
    /// </summary>
    public async Task TakeScreenshotOfSelectedWindowAsync(AvaloniaRightClickContext context)
    {
#if !WINDOWS
        // The context-menu entry is hidden outside Windows; this guard keeps any stray caller
        // from creating an empty images folder and showing a misleading "error reported" dialog.
        // Expected platform limitation, so Information (never Warning/Error).
        _logErrors.Information(
            "[TakeScreenshotOfSelectedWindow] Taking a screenshot is only supported on Windows");
        await Task.CompletedTask;
#else
        context.MainViewModel.StatusText = GetStatus("TakingScreenshot", "Taking screenshot...");
        try
        {
            var system = context.SelectedSystemManager.GetSystem(context.SelectedSystemName);
            var systemImageFolder = PathHelper.ResolveRelativeToAppDirectory(system?.SystemImageFolder);
            if (string.IsNullOrEmpty(systemImageFolder))
            {
                // Fallback to default if resolution fails or path is empty
                systemImageFolder = Path.Combine(PathHelper.BaseFolder, "images",
                    context.SelectedSystemName);
            }

            try
            {
                Directory.CreateDirectory(systemImageFolder);
            }
            catch (Exception ex)
            {
                _logErrors.Error(ex,
                    $"[TakeScreenshotOfSelectedWindow] Could not create the system image folder: {systemImageFolder}");
            }

            await TakeScreenshotWindowsAsync(context, systemImageFolder);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Failed to retrieve window dimensions",
                     StringComparison.OrdinalIgnoreCase))
        {
            // Expected race: the selected emulator window closed between selection and
            // capture — user timing, not an app bug.
            _logErrors.Information(ex, "[TakeScreenshotOfSelectedWindow] There was a problem saving the screenshot");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "[TakeScreenshotOfSelectedWindow] There was a problem saving the screenshot");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
#endif
    }

#if WINDOWS
    private async Task TakeScreenshotWindowsAsync(AvaloniaRightClickContext context, string systemImageFolder)
    {
        // Capture initial window count before launch
        var initialCount = CoreWindowManager.GetOpenWindows().Count;
        _logErrors.Debug($"[Screenshot] Initial window count: {initialCount}");

        // Launch game (fire and forget, as in WPF)
        _ = context.MainViewModel.LaunchGameAtPathAsync(context.FilePath, context.SelectedSystemName);

        // Minimum wait time to process startup
        await Task.Delay(2000);

        // Poll for new windows with a bounded wait
        var maxWaitTime = TimeSpan.FromSeconds(30);
        var pollInterval = TimeSpan.FromMilliseconds(500);
        var result = await PollingHelper.WaitUntilAsync(
            () => CoreWindowManager.GetOpenWindows().Count > initialCount,
            maxWaitTime,
            pollInterval);

        if (!result.Succeeded)
        {
            // Timeout - no new windows appeared
            _logErrors.Debug(
                $"[Screenshot] Timeout after {result.Elapsed.TotalSeconds:F1}s. No new windows detected.");
            await _messageBox.ShowAsync(UserDialogRequest.Error("GamelaunchtimedoutPleasetryagainorcheckiftheemulatorstarted", "Gamelaunchtimedout"));
            return;
        }

        _logErrors.Debug(
            $"[Screenshot] New window detected after {result.Elapsed.TotalSeconds:F1}s (initial window count: {initialCount}).");

        // Proceed with window selection
        var openWindows = CoreWindowManager.GetOpenWindows();
        var dialog = Resolve<WindowSelectionDialogWindow>();
        dialog.Initialize(openWindows);
        if (!await dialog.ShowDialog<bool>(context.OwnerWindow) || dialog.SelectedWindowHandle == IntPtr.Zero) return;

        var hWnd = dialog.SelectedWindowHandle;

        if (AvaloniaWindowScreenshot.IsMinimized(hWnd))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("Cannottakeascreenshotofaminimizedwindow", "Error"));
            _logErrors.Debug("Cannot take a screenshot of a minimized window");
            return;
        }

        // Try to get the client area dimensions; fall back to the full window dimensions
        if (!AvaloniaWindowScreenshot.GetClientAreaRect(hWnd, out var rectangle, _logErrors)
            && !AvaloniaWindowScreenshot.GetWindowRect(hWnd, out rectangle))
            throw new InvalidOperationException("Failed to retrieve window dimensions.");

        var width = rectangle.Right - rectangle.Left;
        var height = rectangle.Bottom - rectangle.Top;

        // Add a check for invalid dimensions (i.e., a minimized window)
        if (width <= 0 || height <= 0)
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("Cannottakeascreenshotofaminimizedwindow", "Error"));
            _logErrors.Debug("Cannot take a screenshot of a minimized window");
            return;
        }

        var fileNameWithoutExtension = context.FileNameWithoutExtension;
        var screenshotPath = Path.Combine(systemImageFolder, $"{fileNameWithoutExtension}.png");

        // Capture the window into a bitmap and save it
        if (!AvaloniaWindowCapture.CaptureRectangleToPng(rectangle.Left, rectangle.Top, width, height, screenshotPath,
                _logErrors))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
            return;
        }

        _playSoundEffects.PlayShutterSound();

        // Wait, then show the flash effect
        await Task.Delay(1000);
        var flashWindow = Resolve<FlashOverlayWindow>();
        await flashWindow.ShowFlashAsync();

        // Reload the current Game List
        await RefreshCurrentGameListAsync(context);
    }
#endif

    /// <summary>
    ///     Deletes the specified game file from disk and reloads the game list.
    /// </summary>
    public async Task DeleteGameAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("DeletingGame", "Deleting game...");
        if (File.Exists(context.FilePath))
        {
            try
            {
                await DeleteFiles.TryDeleteFileAsync(context.FilePath, _logErrors);

                // TryDeleteFileAsync intentionally swallows locked/read-only failures.
                // Reporting success while the file is still on disk removes the user's
                // favorite and lets the game reappear on the next refresh.
                if (File.Exists(context.FilePath))
                {
                    _logErrors.Information(
                        "[ContextMenu] Could not delete game file '{FilePath}' (still exists after retries, _logErrors)",
                        context.FilePath);
                    await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"), UserDialogText.Literal(context.FileNameWithExtension)), UserDialogText.Localized("Error")));
                    await RefreshCurrentGameListAsync(context);
                    return;
                }

                _playSoundEffects.PlayTrashSound();

                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Literal(context.FileNameWithExtension + " "), UserDialogText.Localized("wasdeleted")), UserDialogText.Localized("Deleted")));

                // Remove the deleted game from favorites so the entry does not linger.
                await RemoveFromFavoritesSilentlyAsync(context);

                // Reload the current Game List to reflect the deletion
                await RefreshCurrentGameListAsync(context);

                _logErrors.Information("[ContextMenu] Deleted game file '{FilePath}'", context.FilePath);
            }
            catch (Exception ex)
            {
                var errorMessage =
                    $"An error occurred while trying to delete the file '{context.FileNameWithExtension}'.";
                _logErrors.Error(ex, errorMessage);

                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"), UserDialogText.Literal(context.FileNameWithExtension)), UserDialogText.Localized("Error")));
            }
        }
        else
        {
            _logErrors.Debug("[ContextMenu] Cannot delete game file because it no longer exists: '{FilePath}'",
                context.FilePath);

            // Notify user the file no longer exists
            await _messageBox.ShowAsync(UserDialogRequest.Warning(UserDialogText.Concat(UserDialogText.Literal(context.FileNameWithExtension), UserDialogText.Localized("nolongerexists")), UserDialogText.Localized("Notfound")));

            // Refresh the game list to remove the stale entry
            await RefreshCurrentGameListAsync(context);
        }
    }

    /// <summary>
    ///     Deletes the cover image for the specified game and reloads the game list.
    /// </summary>
    public async Task DeleteCoverImageAsync(AvaloniaRightClickContext context)
    {
        context.MainViewModel.StatusText = GetStatus("DeletingCoverImage", "Deleting cover image...");
        var systemImageFolder =
            context.SelectedSystemManager.GetSystem(context.SelectedSystemName)?.SystemImageFolder ?? "";
        var coverPath = _findCoverImage.FindCoverImagePath(context.FileNameWithoutExtension, context.SelectedSystemName,
            systemImageFolder);

        try
        {
            _playSoundEffects.PlayTrashSound();

            var coverName = Path.GetFileNameWithoutExtension(coverPath);
            var isGameCover = string.Equals(coverName, context.FileNameWithoutExtension,
                                   StringComparison.OrdinalIgnoreCase)
                               && !string.Equals(coverName, "default", StringComparison.OrdinalIgnoreCase);
            var existedBefore = File.Exists(coverPath);

            if (isGameCover && existedBefore)
            {
                await DeleteFiles.TryDeleteFileAsync(coverPath, _logErrors);
            }

            await Task.Delay(400);

            if (existedBefore && !File.Exists(coverPath))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Literal(coverPath + " "), UserDialogText.Localized("wasdeleted")), UserDialogText.Localized("Deleted")));

                _logErrors.Information("[ContextMenu] Deleted cover image '{CoverPath}'", coverPath);

                // Drop the cover-folder index before rebuilding the list so the deleted file
                // cannot be served from the index.
                _findCoverImage.InvalidateCache();

                // Invalidate the cards' cached covers and reload the current Game List
                await RefreshCurrentGameListAsync(context);
            }
            else if (existedBefore && isGameCover)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"), UserDialogText.Literal(coverPath)), UserDialogText.Localized("Error")));
            }
        }
        catch (Exception ex)
        {
            var errorMessage = $"An error occurred while trying to delete the game cover '{coverPath}'.";
            _logErrors.Error(ex, errorMessage);

            await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"), UserDialogText.Literal(coverPath)), UserDialogText.Localized("Error")));
        }
    }

    // ──── helpers ────────────────────────────────────────────────────────────

    private string GetLogFilePath()
    {
        return PathHelper.ResolveLogFilePath(_configuration);
    }

    /// <summary>
    ///     Resolves the MAME machine description for the file name (falls back to the raw name).
    /// </summary>
    private string ResolveSearchTerm(AvaloniaRightClickContext context)
    {
        return _mameData.Lookup.TryGetValue(context.FileNameWithoutExtension, out var description)
               && !string.IsNullOrWhiteSpace(description)
            ? description
            : context.FileNameWithoutExtension;
    }

    private static void OpenUrl(string url)
    {
        // WPF parity: opening a URL/file with the OS shell is cross-platform
        // (UseShellExecute resolves the default browser/app on every OS). The
        // Windows-only guard previously made these context actions silent no-ops
        // on Linux/macOS.
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    private static void OpenUrlOrFile(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private static bool TryFindImage(string? directory, string fileNameWithoutExtension, string[] extensions,
        out string? foundPath)
    {
        foundPath = null;
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return false;

        foreach (var extension in extensions)
        {
            var imagePath = Path.Combine(directory, fileNameWithoutExtension + extension);
            if (!File.Exists(imagePath)) continue;

            foundPath = imagePath;
            return true;
        }

        return false;
    }

    private async Task OpenImageInSubfolderAsync(AvaloniaRightClickContext context, string directoryRelative,
        Func<Task> notFoundMessage)
    {
        var directory = Path.Combine(PathHelper.BaseFolder, directoryRelative);
        var extensions = _configuration.GetValue<string[]>("ImageExtensions") ?? [".png", ".jpg", ".jpeg"];

        foreach (var extension in extensions)
        {
            var imagePath = Path.Combine(directory, context.FileNameWithoutExtension + extension);
            if (!File.Exists(imagePath)) continue;

            _logErrors.Debug("[ContextMenu] Opening image '{ImagePath}' for '{File}'", imagePath,
                context.FileNameWithoutExtension);

            var imageViewerWindow = Resolve<ImageViewerWindow>();
            imageViewerWindow.LoadImagePath(imagePath);
            imageViewerWindow.Show(context.OwnerWindow);
            return;
        }

        _logErrors.Debug("[ContextMenu] No image found for '{File}' in '{Directory}'",
            context.FileNameWithoutExtension, directory);

        await notFoundMessage();
    }

    private async Task OpenPdfInSubfolderAsync(AvaloniaRightClickContext context, string directoryRelative,
        Func<Task> notFoundMessage, Func<Task> couldNotOpenMessage)
    {
        var directory = Path.Combine(PathHelper.BaseFolder, directoryRelative);
        var pdfPath = Path.Combine(directory, context.FileNameWithoutExtension + ".pdf");

        if (!File.Exists(pdfPath))
        {
            _logErrors.Debug("[ContextMenu] No PDF found for '{File}' in '{Directory}'",
                context.FileNameWithoutExtension, directory);

            await notFoundMessage();
            return;
        }

        try
        {
            _logErrors.Debug("[ContextMenu] Opening PDF '{PdfPath}' for '{File}'", pdfPath,
                context.FileNameWithoutExtension);

            OpenUrlOrFile(pdfPath);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1155) // ERROR_NO_ASSOCIATION
        {
            // No application is associated with the file format (no PDF viewer installed)
            _logErrors.Error(ex, "There was a problem opening the PDF. No PDF viewer is installed");
            await _messageBox.ShowAsync(UserDialogRequest.Error("NoPDFViewerInstalled", "Error", additionalMessageKeys: ["PleaseInstallAPDFViewer"]));
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "There was a problem opening the PDF");
            await couldNotOpenMessage();
        }
    }

    /// <summary>
    ///     Removes the favorite entry for this game without notifications (used on game deletion).
    /// </summary>
    private async Task RemoveFromFavoritesSilentlyAsync(AvaloniaRightClickContext context)
    {
        try
        {
            var removed = await context.FavoritesManager.RemoveFavoriteAsync(
                context.FileNameWithExtension, context.SelectedSystemName);

            if (!removed)
            {
                _logErrors.Debug("[ContextMenu] No favorite entry found to remove for deleted game '{File}'",
                    context.FileNameWithExtension);
                return;
            }

            context.OnFavoriteRemoved?.Invoke();
            context.MainViewModel.RefreshFavoritesAndHistory();

            _logErrors.Information("[ContextMenu] Removed favorite entry for deleted game '{File}'",
                context.FileNameWithExtension);
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "Error removing the favorite entry of a deleted game");
        }
    }

    /// <summary>
    ///     Reloads the currently displayed game list (WPF LoadGameFilesAsync parity).
    /// </summary>
    private async Task RefreshCurrentGameListAsync(AvaloniaRightClickContext context)
    {
        try
        {
            var mainViewModel = context.MainViewModel;

            // The context menu can add/replace/delete cover files (screenshot, delete
            // cover) - drop both the folder index and the decoded-bitmap cache so a
            // same-named replacement is re-read.
            mainViewModel.InvalidateCoverCache();

            // RefreshCurrentViewAsync handles every view (search, RA, favorites, a selected
            // system, and the all-games view where SelectedSystem is empty).
            await mainViewModel.RefreshCurrentViewAsync();
            _logErrors.Debug("[ContextMenu] Reloaded the current game list");
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "[ContextMenu] There was a problem reloading the Game List");
        }
    }
}
