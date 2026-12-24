namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Optional capability for <see cref="IUserDialogService" /> implementations that can report
///     whether a window owner is available before a workflow performs follow-up host actions such
///     as shutdown. Implementations that do not provide this capability are assumed ready.
/// </summary>
internal interface IUserDialogAvailability
{
    /// <summary>
    ///     Gets a value indicating whether a dialog owner window is currently available.
    /// </summary>
    bool HasDialogOwner { get; }
}
