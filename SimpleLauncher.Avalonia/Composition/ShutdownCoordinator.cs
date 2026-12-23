using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.TrayIcon;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.GamePad;
using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Composition;

/// <summary>
///     Runs the ordered application shutdown cleanup and flushes logging.
/// </summary>
internal sealed class ShutdownCoordinator
{
    private readonly IServiceProvider? _services;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ShutdownCoordinator" /> class.
    /// </summary>
    /// <param name="services">The application service provider, or <c>null</c> for partial startup cleanup.</param>
    internal ShutdownCoordinator(IServiceProvider? services)
    {
        _services = services;
    }

    /// <summary>
    ///     Releases application services, closes optional UI singletons, and flushes Serilog.
    ///     Individual failures are logged at Debug and never prevent later cleanup steps.
    /// </summary>
    internal void Shutdown()
    {
        try
        {
            var backgroundTasks = _services?.GetService<BackgroundTaskTracker>();
            if (backgroundTasks is not null &&
                !backgroundTasks.CancelAndWait(TimeSpan.FromSeconds(5)))
            {
                Log.Debug("Background tasks did not finish within the shutdown timeout");
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error canceling background tasks on shutdown");
        }

        try
        {
            _services?.GetService<AvaloniaTrayIconManager>()?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the tray icon manager");
        }

        // Cancel any running RetroAchievements hash scan and wait (bounded) so no
        // scan threads or CLI hashing processes are orphaned by the shutdown.
        try
        {
            _services?.GetService<IRetroAchievementsHashScanner>()
                ?.CancelScanAndWaitAsync(TimeSpan.FromSeconds(10))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error canceling the RetroAchievements hash scan on shutdown");
        }

        try
        {
            var gamePadController = _services?.GetService<GamePadController>();
            if (gamePadController is not null)
            {
                // Observe faults but don't block: Dispose would destroy the controller
                // while an awaited StopAsync is still in flight (AV-11).
                _ = gamePadController.StopAsync().ContinueWith(static t =>
                {
                    if (t.IsFaulted) Log.Debug(t.Exception, "Failed to stop the gamepad controller on shutdown");
                }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                gamePadController.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the gamepad controller");
        }

        try
        {
            _services?.GetService<AvaloniaGameFileWatcherService>()?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error disposing the game file watcher service");
        }

        // WPF parity: close the debug window singleton and flush the log tail before exit.
        try
        {
            DebugWindow.ShutdownWindow();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error shutting down the debug window");
        }

        try
        {
            Log.CloseAndFlush();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Error flushing the log on shutdown");
        }
    }
}
