using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates post-launch emulator error dialogs and their optional help-page links over
///     <see cref="IUserDialogService" /> and <see cref="IExternalLinkService" />.
/// </summary>
public static class EmulatorErrorDialogCoordinator
{
    private const string GeolithHelpUrl = "https://wiki.terraonion.com/index.php/Neobuilder_Guide";
    private const string PleasureDomeFallbackUrl = "https://pleasuredome.github.io/pleasuredome/index.html";

    /// <summary>
    ///     Shows the Geolith compressed-ROM warning and opens the wiki help page when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <param name="externalLinks">The platform adapter used to open the help page.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task GeolithCompressedFilesWarningAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("GeolithLibretroDllDoesNotSupportZIP1"),
                UserDialogText.Localized("GeolithLibretroDllDoesNotSupportZIP2"),
                UserDialogText.Localized("GeolithLibretroDllDoesNotSupportZIP3"),
                UserDialogText.Localized("GeolithLibretroDllDoesNotSupportZIP4")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        if (!await externalLinks.TryOpenUrlAsync(GeolithHelpUrl))
        {
            logger?.Information("Could not open browser");
            await dialogs.ShowAsync(UserDialogRequest.Compose(
                UserDialogText.Concat(
                    UserDialogText.Localized("Couldnotopenbrowser"),
                    UserDialogText.Literal(" " + GeolithHelpUrl)),
                UserDialogText.Localized("Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
        }
    }

    /// <summary>
    ///     Shows the MAME ROM-set error and opens the configured PleasureDome page when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <param name="externalLinks">The platform adapter used to open the URL.</param>
    /// <param name="configuration">The application configuration containing the PleasureDome URL.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task MameRomSetErrorAsync(this IUserDialogService dialogs, IExternalLinkService externalLinks,
        IConfiguration configuration, ILogger? logger = null)
    {
        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("MameRomSetError1"),
                UserDialogText.Localized("MameRomSetError2x"),
                UserDialogText.Localized("MameRomSetError3"),
                UserDialogText.Localized("MameRomSetError4")
            ],
            UserDialogText.Localized("ROMFilesNotFound"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

        return ShowAndOpenPleasureDomeAsync(dialogs, externalLinks, configuration, logger, request);
    }

    /// <summary>
    ///     Shows the MAME unknown-system error and opens the configured PleasureDome page when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <param name="externalLinks">The platform adapter used to open the URL.</param>
    /// <param name="configuration">The application configuration containing the PleasureDome URL.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task MameUnknownSystemErrorAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, IConfiguration configuration, ILogger? logger = null)
    {
        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("MameUnknownSystemError1"),
                UserDialogText.Localized("MameUnknownSystemError2"),
                UserDialogText.Localized("MameUnknownSystemError3"),
                UserDialogText.Localized("MameUnknownSystemError4"),
                UserDialogText.Localized("MameUnknownSystemError5")
            ],
            UserDialogText.Localized("UnknownSystemError"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

        return ShowAndOpenPleasureDomeAsync(dialogs, externalLinks, configuration, logger, request);
    }

    /// <summary>
    ///     Shows the MAME unable-to-load-image error and opens the configured PleasureDome page when requested.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <param name="externalLinks">The platform adapter used to open the URL.</param>
    /// <param name="configuration">The application configuration containing the PleasureDome URL.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task MameUnableToLoadImageAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, IConfiguration configuration, ILogger? logger = null)
    {
        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("MameUnableToLoadImageError1"),
                UserDialogText.Localized("MameUnableToLoadImageError2"),
                UserDialogText.Localized("MameUnableToLoadImageError3"),
                UserDialogText.Localized("MameUnableToLoadImageError4"),
                UserDialogText.Localized("MameUnableToLoadImageError5")
            ],
            UserDialogText.Localized("UnableToLoadImage"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

        return ShowAndOpenPleasureDomeAsync(dialogs, externalLinks, configuration, logger, request);
    }

    private static async Task ShowAndOpenPleasureDomeAsync(IUserDialogService dialogs,
        IExternalLinkService externalLinks, IConfiguration configuration, ILogger? logger,
        UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        ArgumentNullException.ThrowIfNull(configuration);

        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        var url = configuration.GetValue<string>("Urls:PleasureDomeWebsite") ?? PleasureDomeFallbackUrl;
        if (!await externalLinks.TryOpenUrlAsync(url))
            logger?.Information("Could not open browser");
    }
}
