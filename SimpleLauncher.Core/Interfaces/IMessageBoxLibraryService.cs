namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Provides localized message box dialogs for user notifications, errors, warnings, and confirmations throughout the
///     application. New call sites should prefer the keyed <see cref="IUserDialogService" /> contract inherited here;
///     the remaining per-message helpers stay while call sites migrate incrementally.
/// </summary>
public interface IMessageBoxLibraryService : IUserDialogService
{
    /// <summary>
    ///     Displays an error when system.xml is corrupted, with an option to open the error log, then shuts down.
    /// </summary>
    /// <param name="logPath">The full path to the log file, if available.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SystemXmlIsCorruptedMessageBoxAsync(string? logPath);

    /// <summary>
    ///     Displays an error when a downloaded file is locked, with an option to open the temp folder.
    /// </summary>
    /// <param name="tempFolderPath">The path of the temporary folder involved in the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FileIsLockedMessageBoxAsync(string? tempFolderPath);

    /// <summary>
    ///     Displays an error when mounting a file fails, with an option to download Dokan if needed.
    /// </summary>
    /// <param name="exitCode">The exit code returned by the process, if available.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ThereWasAnErrorMountingTheFileMessageBoxAsync(int? exitCode = null);

    /// <summary>
    ///     Displays an error when the Dokan driver is not installed, with an option to open the Dokan download page.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task DokanDriverNotInstalledMessageBoxAsync();

}
