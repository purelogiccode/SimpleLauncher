using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Interfaces;

/// <summary>
///     Provides localized message box dialogs for user notifications, errors, warnings, and confirmations throughout the
///     application. New call sites should prefer the keyed <see cref="IUserDialogService" /> contract inherited here;
///     the remaining per-message helpers stay while call sites migrate incrementally.
/// </summary>
public interface IMessageBoxLibraryService : IUserDialogService
{
    /// <summary>
    ///     Displays an error when loading parameters.md fails, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ErrorWhileLoadingParametersMdMessageBoxAsync();

    /// <summary>
    ///     Displays an error when no valid systems are found in parameters.md, with an option to reinstall.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task NoSystemInParametersMdMessageBoxAsync();

    /// <summary>
    ///     Displays an error when parameters.md fails to load, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FailedToLoadParametersMdMessageBoxAsync();

    /// <summary>
    ///     Displays an error when parameters.md is missing, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FileParametersMdIsMissingMessageBoxAsync();

    /// <summary>
    ///     Displays an error when parameters.md is empty, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FileParametersMdIsEmptyMessageBoxAsync();

    /// <summary>
    ///     Displays an error when mame.dat is corrupted, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ReinstallSimpleLauncherFileCorruptedMessageBoxAsync();

    /// <summary>
    ///     Displays an error when mame.dat is missing, with an option to reinstall the application.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ReinstallSimpleLauncherFileMissingMessageBoxAsync();

    /// <summary>
    ///     Displays an error when no history.dat or history.xml file is found, with an option to reinstall.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task NoHistoryXmlOrDatFoundMessageBoxAsync();

    /// <summary>
    ///     Displays an error when system.xml is corrupted, with an option to open the error log, then shuts down.
    /// </summary>
    /// <param name="logPath">The full path to the log file, if available.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SystemXmlIsCorruptedMessageBoxAsync(string? logPath);

    /// <summary>
    ///     Displays an error during update installation, with an option to open the GitHub releases page.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task InstallUpdateManuallyMessageBoxAsync();

    /// <summary>
    ///     Displays an error when the updater fails to launch, with an option to open the GitHub releases page.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task UpdaterLaunchFailedMessageBoxAsync();

    /// <summary>
    ///     Displays an error message when file extraction fails, with troubleshooting suggestions.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ExtractionFailedMessageBoxAsync();

    /// <summary>
    ///     Displays an error when a downloaded file is locked, with an option to open the temp folder.
    /// </summary>
    /// <param name="tempFolderPath">The path of the temporary folder involved in the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FileIsLockedMessageBoxAsync(string? tempFolderPath);

    /// <summary>
    ///     Displays an emulator download error with an option to open the emulator download page.
    /// </summary>
    /// <param name="selectedSystem">The system configuration for which the download failed.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowEmulatorDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem);

    /// <summary>
    ///     Displays a core download error with an option to open the core download page.
    /// </summary>
    /// <param name="selectedSystem">The system configuration for which the download failed.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowCoreDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem);

    /// <summary>
    ///     Displays an image pack download error with an option to open the image pack download page.
    /// </summary>
    /// <param name="selectedSystem">The system configuration for which the download failed.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowImagePackDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem);

    /// <summary>
    ///     Displays an error when required files are missing, with an option to reinstall the application.
    /// </summary>
    /// <param name="fileList">The list of missing required files.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task HandleMissingRequiredFilesMessageBoxAsync(string fileList);

    /// <summary>
    ///     Displays an error message when saving settings fails.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task FailedToSaveSettingsMessageBoxAsync();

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

    /// <summary>
    ///     Displays an error when file extraction fails after download, with an option to open the temp folder.
    /// </summary>
    /// <param name="tempFolderPath">The path of the temporary folder involved in the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowExtractionFailedMessageBoxAsync(string tempFolderPath);

    /// <summary>
    ///     Displays a download failure message when the temporary file is locked, with an option to open the temp folder.
    /// </summary>
    /// <param name="tempFolderPath">The path of the temporary folder involved in the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task ShowDownloadFileLockedMessageBoxAsync(string tempFolderPath);

    /// <summary>
    ///     Displays a warning when PCSX2 configuration injection fails due to permission issues.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task Pcsx2ConfigurationInjectionPermissionErrorMessageBoxAsync();

    /// <summary>
    ///     Displays a MAME ROM set error with an option to visit the PleasureDome website.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task MameRomSetErrorMessageBoxAsync();

    /// <summary>
    ///     Displays a MAME unknown system error with an option to visit the PleasureDome website.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task MameUnknownSystemErrorMessageBoxAsync();

    /// <summary>
    ///     Displays an error when MAME cannot load an image file, with an option to visit the PleasureDome website.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task MameUnableToLoadImageMessageBoxAsync();

    /// <summary>
    ///     Displays an error that the Geolith libretro DLL does not support compressed files, with an option to visit a wiki
    ///     page.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task GeolithDoesNotSupportCompressedFilesMessageBoxAsync();

    /// <summary>
    ///     Displays a warning when Azahar configuration injection fails due to permission issues.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task AzaharConfigurationInjectionPermissionErrorMessageBoxAsync();

}
