using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Displays localized user dialogs described by localization keys and format arguments instead
///     of one interface method per message. Messages can change in the language packs without
///     changing this contract or its UI adapter.
/// </summary>
public interface IUserDialogService
{
    /// <summary>
    ///     Displays the requested dialog and completes when the user dismisses it.
    /// </summary>
    /// <param name="request">The localized dialog request.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowAsync(UserDialogRequest request);

    /// <summary>
    ///     Displays the requested dialog and returns the button the user selected.
    /// </summary>
    /// <param name="request">The localized dialog request.</param>
    /// <returns>
    ///     A task representing the asynchronous operation, resulting in the selected button; returns
    ///     <see cref="MessageBoxResult.Cancel" /> when no dialog owner is available.
    /// </returns>
    Task<MessageBoxResult> ShowDialogAsync(UserDialogRequest request);
}
