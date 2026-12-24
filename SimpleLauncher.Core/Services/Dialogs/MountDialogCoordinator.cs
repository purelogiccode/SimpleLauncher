using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates mount-failure and Dokan-driver dialogs and their optional Dokan download
///     link over <see cref="IUserDialogService" />, <see cref="IExternalLinkService" />, and
///     configuration.
/// </summary>
public static class MountDialogCoordinator
{
    private const string DefaultDokanDownloadUrl = "https://github.com/dokan-dev/dokany";

    /// <summary>
    ///     Shows the "could not mount" error with an exit-code-specific reason and opens the
    ///     configured Dokan download page when the user accepts.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the error.</param>
    /// <param name="externalLinks">The platform adapter used to open the Dokan page; defaults to shell launching when null.</param>
    /// <param name="configuration">The application configuration containing the Dokan URL.</param>
    /// <param name="exitCode">The exit code returned by the mount process, if available.</param>
    /// <param name="logger">Optional logger for diagnostic and link-open failure entries.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task ThereWasAnErrorMountingTheFileAsync(this IUserDialogService dialogs,
        IExternalLinkService? externalLinks = null, IConfiguration? configuration = null, int? exitCode = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        logger?.Debug("File mounting error. Exit code: {ExitCode}", exitCode);

        var reasonKey = exitCode switch
        {
            -1073741510 => "ThisDokanVersionIncompatible",
            -1073741515 => "Dokannotinstalled",
            _ => "ThismaybeduetoDokannotbeinginstalled2"
        };
        var request = UserDialogRequest.Compose(
            UserDialogText.Concat(
                UserDialogText.Localized("SimpleLaunchercouldnotmount"),
                UserDialogText.Literal("\n\n"),
                UserDialogText.Localized(reasonKey),
                UserDialogText.Literal("\n\n"),
                UserDialogText.Localized("DoyouwanttoopenyourbrowsertodownloadDokan")),
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        await OpenDokanDownloadOrReportErrorAsync(dialogs, externalLinks, configuration, logger);
    }

    /// <summary>
    ///     Shows the missing-Dokan-driver error and opens the configured Dokan download page
    ///     when the user accepts.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the error.</param>
    /// <param name="externalLinks">The platform adapter used to open the Dokan page; defaults to shell launching when null.</param>
    /// <param name="configuration">The application configuration containing the Dokan URL.</param>
    /// <param name="logger">Optional logger for link-open failure entries.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task DokanDriverNotInstalledAsync(this IUserDialogService dialogs,
        IExternalLinkService? externalLinks = null, IConfiguration? configuration = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("DokanDriverNotFound"),
                UserDialogText.Localized("DoyouwanttoopenyourbrowsertodownloadDokan")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (await dialogs.ShowDialogAsync(request) != MessageBoxResult.Yes) return;

        await OpenDokanDownloadOrReportErrorAsync(dialogs, externalLinks, configuration, logger);
    }

    private static async Task OpenDokanDownloadOrReportErrorAsync(IUserDialogService dialogs,
        IExternalLinkService? externalLinks, IConfiguration? configuration, ILogger? logger)
    {
        var downloadPageUrl = configuration?.GetValue<string>("Urls:DokanyWebsite");
        if (string.IsNullOrWhiteSpace(downloadPageUrl)) downloadPageUrl = DefaultDokanDownloadUrl;

        var links = externalLinks ?? new SystemExternalLinkService();
        if (await links.TryOpenUrlAsync(downloadPageUrl)) return;

        // Expected condition (no default browser / headless session): not a bug report.
        logger?.Information("Could not open the Dokan website");
        await dialogs.ShowAsync(UserDialogRequest.Error(
            "Anerroroccurredwhileopeningyourbrowser", "Error"));
    }
}
