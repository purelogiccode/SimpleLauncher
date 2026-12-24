namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Host actions used by recovery prompts: trigger the updater-based reinstall/shutdown flow
///     or shut the application down after manual-recovery guidance.
/// </summary>
public interface IApplicationRecoveryService
{
    /// <summary>
    ///     Downloads/launches the updater to reinstall the application and shuts the current
    ///     instance down when the update starts.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ReinstallAndShutdownAsync();

    /// <summary>
    ///     Shuts the current application instance down immediately.
    /// </summary>
    void Shutdown();
}
