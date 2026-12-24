using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.PlaySound;

namespace SimpleLauncher.Avalonia.Services.LoadingOverlay;

/// <summary>
///     Thread-safe loading overlay service with a reference-counted loading state.
///     Multiple concurrent operations can request loading state; the overlay stays
///     visible until all operations complete.
///     Extracted from the inline ILoadingState implementation on MainViewModel.
///     Mirrors the WPF LoadingOverlayService.
/// </summary>
internal class AvaloniaLoadingOverlayService
{
    private readonly IDispatcherService _dispatcher;
    private readonly Lock _loadingStateLock = new();
    private readonly ILogger? _logger;
    private readonly PlaySoundEffects _playSoundEffects;
    private IAvaloniaLoadingOverlayHost? _host;
    private int _loadingOperationsCount;

    public AvaloniaLoadingOverlayService(PlaySoundEffects playSoundEffects, ILogger? logger = null,
        IDispatcherService? dispatcherService = null)
    {
        _playSoundEffects = playSoundEffects;
        _logger = logger;
        _dispatcher = dispatcherService ?? new AvaloniaDispatcherService();
    }

    /// <summary>Initializes the service with the specified UI host.</summary>
    public void Initialize(IAvaloniaLoadingOverlayHost host)
    {
        _host = host;
    }

    /// <summary>
    ///     Sets the loading state. When <paramref name="isLoading" /> is true, increments
    ///     the loading counter and shows the overlay. When false, decrements the counter
    ///     and hides the overlay only when all operations have completed.
    /// </summary>
    public void SetLoadingState(bool isLoading, string? message = null)
    {
        var host = _host;
        if (host == null) return;

        bool shouldShowOverlay;

        lock (_loadingStateLock)
        {
            if (isLoading)
            {
                _loadingOperationsCount++;
            }
            else
            {
                if (_loadingOperationsCount > 0)
                {
                    _loadingOperationsCount--;
                }
                else
                {
                    _logger?.Debug("[SetLoadingState] Warning: Attempted to decrement loading count when already at 0");
                }
            }

            shouldShowOverlay = _loadingOperationsCount > 0;
        }

        _dispatcher.Post(() =>
        {
            host.SetIsLoading(shouldShowOverlay);

            if (isLoading && shouldShowOverlay && message != null)
                host.SetLoadingMessage(message);
            else if (!shouldShowOverlay) host.SetLoadingMessage("Loading\u2026");
        });
    }

    /// <summary>
    ///     Force-resets the loading counter to 0 and hides the overlay.
    ///     Use as an emergency escape when the loading state is stuck.
    /// </summary>
    public void EmergencyRelease()
    {
        var host = _host;
        if (host == null) return;

        _playSoundEffects.PlayNotificationSound();

        lock (_loadingStateLock)
        {
            _loadingOperationsCount = 0;
        }

        // WPF parity: cancel in-flight background work and recreate the token
        host.CancelAndRecreateToken();

        _dispatcher.Post(() =>
        {
            host.SetIsLoading(false);
            host.SetLoadingMessage("Loading\u2026");
            host.SetMainContentGridEnabled(true);
        });

        _ = host.ResetUiAsync();
        _logger?.Debug("[Emergency] User forced overlay dismissal via Return button");
    }
}