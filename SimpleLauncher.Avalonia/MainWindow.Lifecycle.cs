using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Avalonia.Services.WindowBounds;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia;

// Window lifecycle and startup handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class MainWindow
{
    #region Window Lifecycle

    /// <summary>
    ///     Reloads the current view after a watched file change. Fire-and-forget on the UI
    ///     thread, but the task is observed: a failure is logged here instead of surfacing
    ///     later as an unobserved task exception.
    /// </summary>
    private async Task RefreshCurrentViewSafelyAsync()
    {
        try
        {
            await _viewModel.RefreshCurrentViewAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh the current view after a file change");
        }
    }

    /// <summary>
    ///     Loads the game library after the window is shown so the UI thread is not
    ///     blocked during window construction. Refreshes sidebar count badges when done.
    /// </summary>
    private async void Window_Opened(object? sender, EventArgs e)
    {
        // Avalonia raises Opened again every time a hidden-to-tray window is re-shown.
        // Startup initialization and the system-selection reset must run only once or
        // restoring from the tray would throw away the user's current view.
        if (_openedInitialized) return;
        _openedInitialized = true;

        try
        {
            _logger.Debug("Main window opened; initializing the game library");

            _themeMenuCoordinator.Initialize();

            // Load the system list only: InitializeAsync's default count pass scans
            // every configured ROM folder, which delayed the system-selection grid on
            // large libraries. The grid only needs the cheap system list; the counts
            // refresh in the background once the grid is visible (WPF shows the grid
            // first and scans a system only when it is opened).
            var startupStopwatch = Stopwatch.StartNew();
            await _viewModel.InitializeAsync(includeGameCounts: false);
            _logger.Debug("System list loaded in {ElapsedMilliseconds} ms", startupStopwatch.ElapsedMilliseconds);
            RefreshSidebarCounts();

            var systems = _systemManagerService.LoadSystems();

            // First-run experience (parity with WPF MainWindow.HandleLoadedAsync):
            // if no systems are configured yet, try to auto-discover Windows Store
            // games and, failing that, offer Easy Mode to bootstrap configuration.
            if (systems.Count == 0)
            {
                await RunFirstRunExperienceAsync();
            }

            // WPF parity: show system selection screen at startup instead of
            // the All Games browser. User picks a system from the grid to begin.
            startupStopwatch.Restart();
            await ShowSystemSelectionScreenAsync();
            _logger.Debug("System selection grid shown in {ElapsedMilliseconds} ms",
                startupStopwatch.ElapsedMilliseconds);
            _logger.Debug("DisplaySystemSelectionScreenAsync called");

            // Neither count badges nor live-refresh watchers are needed to draw the
            // system-selection grid. They are started only after the first system (or
            // All Games) is opened: scanning every ROM folder and creating 80+ file
            // watchers while the 85-card grid is rendering was the main startup jank
            // source on large libraries.
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Main window load failed");
        }
    }

    /// <summary>
    ///     First-run flow: scans for installed storefront games when no systems exist, then
    ///     opens the first-run wizard if the scan still found nothing. The scanner itself is
    ///     platform-specific (registry on Windows, Steam/Heroic/Lutris/desktop entries on
    ///     Linux, bundles/manifests on macOS).
    /// </summary>
    private async Task RunFirstRunExperienceAsync()
    {
        _logger.Debug("Running first-run experience: no systems configured");
        var cancellationToken = ((IUiResetHost)this).CurrentCancellationToken;

        try
        {
            var scanningText = _localization.GetString("ScanningForGames", "Scanning for games...");
            _loadingOverlay.SetLoadingState(true, scanningText);
            _viewModel.StatusText = scanningText;
            var result = await _gameScannerService.ScanForStoreGamesAsync(cancellationToken);
            if (result.SystemWasCreated)
            {
                var foundText = _localization.GetString("FoundNewGames",
                    "Found new games. Refreshing system list.");
                _viewModel.StatusText = foundText;
                ShowToast(GameScannerService.GetPlatformSystemName(), foundText, ToastType.Success);
                _systemSelectionOrchestrator.LoadOrReloadSystemManager();
                RefreshSidebarCounts();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Information("Initial store game scan was cancelled");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error during initial store games scan");
        }
        finally
        {
            _loadingOverlay.SetLoadingState(false);
        }

        var systems = _systemManagerService.LoadSystems();
        if (systems.Count == 0)
        {
            _logger.Information("No systems configured; opening the first-run wizard");

            // The main window may have been minimized to the tray while the store scan was
            // running, which hides it; ShowDialog would then throw "Cannot show window with
            // non-visible owner" (bug 70742), so the helper falls back to a standalone window.
            var wizard = _serviceProvider.GetRequiredService<FirstRunWizardWindow>();
            if (await DialogWindowHelper.ShowDialogAsync(this, wizard, _logger) && wizard.SystemAdded)
                // The wizard embeds Easy Mode for the Add System step; refresh the grid/sidebar
                // when a system was actually saved (Skip/Finish without adding leaves it untouched).
                await RefreshAfterSystemConfigurationChangeAsync();
        }
    }

    /// <summary>
    ///     Populates the sidebar system groups (manufacturer mapping, icons, counts)
    ///     from system.xml — logic lives in SidebarViewModel.
    /// </summary>
    private void PopulateSidebarFromSystemXml()
    {
        try
        {
            var systems = _systemManagerService.LoadSystems();
            _viewModel.PopulateSidebar(systems);
            _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
            _systemSelectionOrchestrator.LoadOrReloadSystemManager();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to populate sidebar from system.xml");
        }
    }

    /// <summary>
    ///     Refreshes count badges on sidebar system entries after scanning.
    /// </summary>
    public void RefreshSidebarCounts()
    {
        _viewModel.Sidebar.RefreshCounts(_viewModel.SystemGameCounts);
    }

    /// <summary>
    ///     Refreshes the sidebar count badges in the background after the system-selection
    ///     grid is visible. The scan enumerates every system's ROM folders, so it must
    ///     never delay the first frame (see Window_Opened).
    /// </summary>
    private async Task RefreshSystemCountsInBackgroundAsync()
    {
        try
        {
            // Let the selected system's game list and the system-icon decode finish
            // before starting the full disk scan (84 systems on a large library). The
            // badges are cosmetic; competing with the first frame only made startup slow.
            await Task.Delay(TimeSpan.FromMilliseconds(750));

            await _viewModel.RefreshSystemCountsAsync();
            RefreshSidebarCounts();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh the sidebar game counts");
        }
    }

    #endregion

    #region Window Bounds Persistence

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        _logger.Debug("Main window closing");

        // WPF CloseWindowEvents parity: cancel in-flight background work first so
        // background threads release locks sooner.
        try
        {
            _uiResetCancellationSource.Cancel();
            _uiResetCancellationSource.Dispose();
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Error cancelling the UI reset token on close");
        }

        SaveBounds();
    }

    private CancellationTokenSource? _shutdownWatchdogCts;

    private void SaveBounds()
    {
        var data = new WindowBoundsData
        {
            // Only Normal/Maximized are persisted: exiting via minimize-to-tray would
            // otherwise save "Minimized" and the next launch could start hidden.
            State = WindowState == WindowState.Maximized
                ? nameof(WindowState.Maximized)
                : nameof(WindowState.Normal)
        };

        if (WindowState == WindowState.Normal)
        {
            data.Left = Position.X;
            data.Top = Position.Y;
            data.Width = Width;
            data.Height = Height;
        }

        _windowBoundsStore.Save(data);
    }

    private void RestoreWindowBounds()
    {
        try
        {
            var data = _windowBoundsStore.Load();
            if (data is null) return;

            switch (data)
            {
                case { Left: not null, Top: not null, Width: not null, Height: not null }:
                {
                    // Only restore when the saved top-left corner is still on some screen
                    // (positions may be negative on multi-monitor setups with left displays).
                    var corner = new PixelPoint((int)data.Left.Value, (int)data.Top.Value);
                    var onScreen = Screens?.All.Any(s => s.Bounds.Contains(corner)) ?? false;

                    if (onScreen)
                    {
                        Position = corner;
                        Width = data.Width.Value;
                        Height = data.Height.Value;
                    }

                    break;
                }
            }

            // Never restore Minimized: the window would be hidden before the
            // hide-on-minimize handler is wired, leaving a tray-only session.
            if (data.State is not null && Enum.TryParse<WindowState>(data.State, out var state) &&
                state is WindowState.Normal or WindowState.Maximized)
            {
                WindowState = state;
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to restore window bounds");
        }
    }


    #endregion
}
