using Avalonia.Controls;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Centralized helper for showing dialog windows whose owner may not be visible.
/// </summary>
internal static class DialogWindowHelper
{
    /// <summary>
    ///     Shows <paramref name="dialog" /> over <paramref name="owner" /> and completes when the
    ///     dialog is closed.
    /// </summary>
    /// <remarks>
    ///     Avalonia throws <see cref="InvalidOperationException" /> ("Cannot show window with
    ///     non-visible owner") when <c>ShowDialog</c> is called while the owner is hidden - for
    ///     example, the main window was minimized to the tray while the first-run store scan was
    ///     still running (bug 70742). In that case the dialog is shown as an independent
    ///     top-level window and the caller still resumes when it closes, instead of failing the
    ///     whole startup flow. A closed owner is ignored because the application is shutting down.
    /// </remarks>
    /// <param name="owner">The window that should own the dialog.</param>
    /// <param name="dialog">The dialog to show.</param>
    /// <param name="logger">Optional logger for standalone-dialog diagnostics.</param>
    /// <returns>
    ///     <see langword="true" /> when the dialog was shown (modally or standalone);
    ///     <see langword="false" /> when the owner was already closed.
    /// </returns>
    public static async Task<bool> ShowDialogAsync(Window owner, Window dialog, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(dialog);

        // A closed window has no platform implementation and the application is shutting
        // down; opening onboarding dialogs at that point only delays the exit.
        if (owner.PlatformImpl is null) return false;

        if (owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
            return true;
        }

        logger?.Debug("Owner window is not visible; showing dialog '{Title}' as a standalone window",
            dialog.Title);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Show();
        await closed.Task;
        return true;
    }
}
