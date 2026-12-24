using Avalonia.Threading;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Services.UpdateStatusBar;

/// <summary>
///     Manages status bar text updates with auto-clear timeout.
///     Extracted from the inline status-bar logic in MainViewModel and MainWindow.
///     Mirrors the WPF UpdateStatusBarService.
/// </summary>
internal class AvaloniaUpdateStatusBarService
{
    private readonly IDispatcherService _dispatcher;
    private readonly int _timeoutSeconds;
    private DispatcherTimer? _clearTimer;
    private IAvaloniaStatusBarHost? _host;

    public AvaloniaUpdateStatusBarService(int timeoutSeconds = 3, IDispatcherService? dispatcherService = null)
    {
        _timeoutSeconds = timeoutSeconds;
        _dispatcher = dispatcherService ?? new AvaloniaDispatcherService();
    }

    /// <summary>Initializes the service with the specified UI host.</summary>
    public void Initialize(IAvaloniaStatusBarHost host)
    {
        _host = host;
    }

    /// <summary>
    ///     Updates the status bar content and restarts the auto-clear timer.
    /// </summary>
    public void UpdateContent(string content)
    {
        var host = _host;
        if (host == null) return;

        _dispatcher.Post(() =>
        {
            host.SetStatusText(content);

            _clearTimer?.Stop();
            _clearTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(_timeoutSeconds)
            };
            _clearTimer.Tick += (_, _) =>
            {
                host.SetStatusText("");
                _clearTimer.Stop();
            };
            _clearTimer.Start();
        });
    }

    /// <summary>
    ///     Clears the status bar text immediately and stops the timer.
    /// </summary>
    public void Clear()
    {
        _clearTimer?.Stop();
        var host = _host;
        if (host != null) _dispatcher.Post(() => host.SetStatusText(""));
    }
}