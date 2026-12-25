#if WINDOWS
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Lifecycle;
using AvaloniaWindowScreenshot = SimpleLauncher.Avalonia.Services.TakeScreenshot.WindowScreenshot;
using CoreWindowManager = SimpleLauncher.Core.Services.TakeScreenshot.WindowManager;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia.Services.TakeScreenshot;

/// <summary>
///     Windows implementation of the context-menu selected-window screenshot workflow.
///     Windows-only because it uses the Win32 capture helpers compiled into the
///     net11.0-windows target; other targets register the no-op adapter instead.
/// </summary>
internal sealed class AvaloniaSelectedWindowScreenshotService(
    ILogger logErrors,
    IUserDialogService messageBox,
    IPlaySoundEffects playSoundEffects,
    LocalizationService localization,
    IServiceProvider serviceProvider) : ISelectedWindowScreenshotService
{
    private readonly ILogger _logErrors = logErrors;
    private readonly IUserDialogService _messageBox = messageBox;
    private readonly IPlaySoundEffects _playSoundEffects = playSoundEffects;
    private readonly LocalizationService _localization = localization;
    private readonly IServiceProvider _serviceProvider = serviceProvider;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public async Task CaptureAsync(AvaloniaRightClickContext context)
    {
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

            await CaptureWindowsAsync(context, systemImageFolder);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Failed to retrieve window dimensions",
                     StringComparison.OrdinalIgnoreCase))
        {
            // Expected race: the selected emulator window closed between selection and
            // capture - user timing, not an app bug.
            _logErrors.Information(ex, "[TakeScreenshotOfSelectedWindow] There was a problem saving the screenshot");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error",
                additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
        catch (Exception ex)
        {
            _logErrors.Error(ex, "[TakeScreenshotOfSelectedWindow] There was a problem saving the screenshot");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error",
                additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    private string GetStatus(string key, string fallback)
    {
        return _localization.GetString(key) is { } s && !string.Equals(s, key, StringComparison.OrdinalIgnoreCase)
            ? s
            : fallback;
    }

    private async Task CaptureWindowsAsync(AvaloniaRightClickContext context, string systemImageFolder)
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
            await _messageBox.ShowAsync(UserDialogRequest.Error(
                "GamelaunchtimedoutPleasetryagainorcheckiftheemulatorstarted", "Gamelaunchtimedout"));
            return;
        }

        _logErrors.Debug(
            $"[Screenshot] New window detected after {result.Elapsed.TotalSeconds:F1}s (initial window count: {initialCount}).");

        // Proceed with window selection
        var openWindows = CoreWindowManager.GetOpenWindows();
        var dialog = _serviceProvider.GetRequiredService<WindowSelectionDialogWindow>();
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
            await _messageBox.ShowAsync(UserDialogRequest.Error("Failedtosavescreenshot", "Error",
                additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
            return;
        }

        _playSoundEffects.PlayShutterSound();

        // Wait, then show the flash effect
        await Task.Delay(1000);
        var flashWindow = _serviceProvider.GetRequiredService<FlashOverlayWindow>();
        await flashWindow.ShowFlashAsync();

        // Reload the current Game List
        await RefreshCurrentGameListAsync(context);
    }

    private async Task RefreshCurrentGameListAsync(AvaloniaRightClickContext context)
    {
        try
        {
            var mainViewModel = context.MainViewModel;

            // The screenshot replaces the cover file - drop both the folder index and the
            // decoded-bitmap cache so a same-named replacement is re-read.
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
#endif
