using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates update-install guidance dialogs and their GitHub-releases link over
///     <see cref="IUserDialogService" /> and <see cref="IExternalLinkService" />.
/// </summary>
public static class UpdateDialogCoordinator
{
    private const string DefaultReleasesUrl = "https://github.com/purelogiccode/SimpleLauncher/releases/latest/";

    /// <summary>
    ///     Shows the manual-update guidance prompt and opens the configured releases page when
    ///     the user accepts.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="externalLinks">The platform adapter used to open the releases page.</param>
    /// <param name="configuration">The application configuration containing the releases URL.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task InstallUpdateManuallyAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, IConfiguration configuration, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        ArgumentNullException.ThrowIfNull(configuration);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Therewasanerrorinstallingorupdating"),
                UserDialogText.Localized("Wouldyouliketoberedirectedtothedownloadpage")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        if (!await externalLinks.TryOpenUrlAsync(ResolveReleasesUrl(configuration)))
        {
            logger?.Information("Error in method InstallUpdateManuallyMessageBoxAsync");
            await ShowBrowserFailureAsync(dialogs);
        }
    }

    /// <summary>
    ///     Shows the updater-launch failure prompt and opens the configured releases page when
    ///     the user accepts.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="externalLinks">The platform adapter used to open the releases page.</param>
    /// <param name="configuration">The application configuration containing the releases URL.</param>
    /// <param name="logger">Optional logger for link-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task UpdaterLaunchFailedAsync(this IUserDialogService dialogs,
        IExternalLinkService externalLinks, IConfiguration configuration, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(externalLinks);
        ArgumentNullException.ThrowIfNull(configuration);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("UpdaterLaunchFailed"),
                UserDialogText.Localized("AccessDeniedExplanation"),
                UserDialogText.Localized("Wouldyouliketoberedirectedtothedownloadpage")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        if (!await externalLinks.TryOpenUrlAsync(ResolveReleasesUrl(configuration)))
        {
            logger?.Information("Error in method UpdaterLaunchFailedMessageBoxAsync");
            await ShowBrowserFailureAsync(dialogs);
        }
    }

    private static string ResolveReleasesUrl(IConfiguration configuration)
    {
        return configuration.GetValue<string>("Urls:GitHubReleases") ?? DefaultReleasesUrl;
    }

    private static Task ShowBrowserFailureAsync(IUserDialogService dialogs)
    {
        return dialogs.ShowAsync(UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Anerroroccurredwhileopeningthebrowser"),
                UserDialogText.Localized("Theerrorwasreportedtothedeveloper")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
    }
}
