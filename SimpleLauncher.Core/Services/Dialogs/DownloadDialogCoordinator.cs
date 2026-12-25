using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates download and extraction failure dialogs over <see cref="IUserDialogService" />
///     so the Avalonia dialog adapter stays free of message catalogs and debug-logging side
///     effects.
/// </summary>
public static class DownloadDialogCoordinator
{
    /// <summary>
    ///     Shows the extraction failure troubleshooting dialog.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task ExtractionFailedAsync(this IUserDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("Extractionfailed"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Ensurethefileisnotcorrupted"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("EnsureyouhaveenoughspaceintheHDD"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("GrantSimpleLauncheradministrative"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("EnsuretheSimpleLauncherfolder"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("Temporarilydisableyourantivirus"));
        return dialogs.ShowAsync(UserDialogRequest.Error(message, UserDialogText.Localized("Error")));
    }

    /// <summary>
    ///     Logs the failed image-pack download system and shows the extracted-file failure prompt,
    ///     opening the temporary folder when the user agrees.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="externalLinks">The platform adapter used to open the temp folder.</param>
    /// <param name="tempFolderPath">The temporary folder containing the downloaded archive.</param>
    /// <param name="logger">Optional logger for the diagnostic debug entry.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task DownloadedFileExtractionFailedAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, string? tempFolderPath, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        logger?.Debug("Extraction failed. Temp folder: {TempFolderPath}", tempFolderPath);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("ExtractionFailedMessage"),
                UserDialogText.Localized("OpenTempFolderQuestion")
            ],
            UserDialogText.Localized("ExtractionFailedTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes ||
            string.IsNullOrWhiteSpace(tempFolderPath)) return;

        if (await externalLinks.TryOpenFolderAsync(tempFolderPath)) return;

        await dialogs.ShowAsync(UserDialogRequest.Error(
            "ErrorOpeningFolderMessage", "ErrorOpeningFolderTitle"));
    }

    /// <summary>
    ///     Logs the locked temp folder and shows the "downloaded file is locked" troubleshooting prompt,
    ///     opening the temporary folder when the user agrees.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="externalLinks">The platform adapter used to open the temp folder.</param>
    /// <param name="tempFolderPath">The temporary folder containing the locked download.</param>
    /// <param name="logger">Optional logger for the diagnostic debug entry.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task ExtractionFileLockedAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, string? tempFolderPath, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        logger?.Debug("File is locked. Temp folder: {TempFolderPath}", tempFolderPath);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("Downloadedfileislocked"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("GrantSimpleLauncheradministrative"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("EnsuretheSimpleLauncher"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("OpenTempFolderQuestion"));
        var request = UserDialogRequest.Compose(message, UserDialogText.Localized("Error"),
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes ||
            string.IsNullOrWhiteSpace(tempFolderPath)) return;

        // WPF parity: open the temp folder and surface an error only when that fails.
        if (await externalLinks.TryOpenFolderAsync(tempFolderPath)) return;

        await dialogs.ShowAsync(UserDialogRequest.Error(
            "ErrorOpeningFolderMessage", "ErrorOpeningFolderTitle"));
    }

    /// <summary>
    ///     Logs the locked temp folder and shows the "download file is locked" troubleshooting prompt,
    ///     opening the temporary folder when the user agrees.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="externalLinks">The platform adapter used to open the temp folder.</param>
    /// <param name="tempFolderPath">The temporary folder containing the locked download.</param>
    /// <param name="logger">Optional logger for the diagnostic debug entry.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task DownloadFileLockedAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, string? tempFolderPath, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        logger?.Debug("Download file is locked. Temp folder: {TempFolderPath}", tempFolderPath);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("DownloadFileLockedMessage"),
                UserDialogText.Localized("OpenTempFolderQuestion")
            ],
            UserDialogText.Localized("DownloadFailedTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes ||
            string.IsNullOrWhiteSpace(tempFolderPath)) return;

        if (await externalLinks.TryOpenFolderAsync(tempFolderPath)) return;

        await dialogs.ShowAsync(UserDialogRequest.Error(
            "ErrorOpeningFolderMessage", "ErrorOpeningFolderTitle"));
    }

    /// <summary>
    ///     Logs the failed image-pack download system and shows the generic download-link error.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="selectedSystem">The system whose image pack failed to download.</param>
    /// <param name="logger">Optional logger for the diagnostic debug entry.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task ImagePackDownloadErrorAsync(this IUserDialogService dialogs,
        EasyModeSystemConfig? selectedSystem, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        logger?.Debug("Image pack download error for system '{System}'", selectedSystem?.SystemName);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("Erroropeningthedownloadlink"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Theerrorwasreportedtothedeveloper"));
        return dialogs.ShowAsync(UserDialogRequest.Error(message, UserDialogText.Localized("Error")));
    }

    /// <summary>
    ///     Shows the emulator download error and opens the emulator download link when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="externalLinks">The platform adapter used to open the download link.</param>
    /// <param name="selectedSystem">The system whose emulator failed to download.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task EmulatorDownloadErrorAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, EasyModeSystemConfig selectedSystem, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        ArgumentNullException.ThrowIfNull(selectedSystem);

        return ShowDownloadErrorAsync(dialogs, externalLinks, selectedSystem.Emulators?.Emulator?.EmulatorDownloadLink,
            logger, "Error opening the emulator download link");
    }

    /// <summary>
    ///     Shows the core download error and opens the core download link when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the message.</param>
    /// <param name="externalLinks">The platform adapter used to open the download link.</param>
    /// <param name="selectedSystem">The system whose core failed to download.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task CoreDownloadErrorAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, EasyModeSystemConfig selectedSystem, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        ArgumentNullException.ThrowIfNull(selectedSystem);

        return ShowDownloadErrorAsync(dialogs, externalLinks, selectedSystem.Emulators?.Emulator?.CoreDownloadLink,
            logger, "Error opening the core download link");
    }

    private static async Task ShowDownloadErrorAsync(IUserDialogService dialogs,
        IExternalLinkService externalLinks, string? downloadLink, ILogger? logger, string logContext)
    {
        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Downloaderror"),
                UserDialogText.Localized("Wouldyouliketoberedirected")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;
        if (string.IsNullOrEmpty(downloadLink)) return;

        if (!await externalLinks.TryOpenUrlAsync(downloadLink))
        {
            logger?.Information(logContext);
            await dialogs.ShowAsync(
                UserDialogRequest.Error("SimpleLaunchercouldnotopenthedownloadlink", "Error"));
        }
    }
}
