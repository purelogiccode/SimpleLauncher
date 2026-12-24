using SimpleLauncher.Avalonia.Services.QuitOrReinstall;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Services.AvaloniaServices;

/// <summary>
///     Avalonia implementation of <see cref="IApplicationRecoveryService" />: routes reinstall
///     requests through the update service and shutdown requests through the quit service.
/// </summary>
internal sealed class AvaloniaApplicationRecoveryService : IApplicationRecoveryService
{
    private readonly AvaloniaCheckForUpdatesService _updateService;
    private readonly AvaloniaQuitSimpleLauncher _quitService;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaApplicationRecoveryService" /> class.
    /// </summary>
    /// <param name="updateService">The update service that performs reinstall-and-shutdown.</param>
    /// <param name="quitService">The quit service that performs an immediate shutdown.</param>
    public AvaloniaApplicationRecoveryService(AvaloniaCheckForUpdatesService updateService,
        AvaloniaQuitSimpleLauncher quitService)
    {
        _updateService = updateService;
        _quitService = quitService;
    }

    /// <inheritdoc />
    public Task ReinstallAndShutdownAsync()
    {
        return _updateService.ReinstallAndShutdownAsync();
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        _quitService.SimpleQuitApplication();
    }
}
