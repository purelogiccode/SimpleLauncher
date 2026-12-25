using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
using IApplicationLifetime = SimpleLauncher.Core.Interfaces.IApplicationLifetime;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;
using Microsoft.Extensions.Configuration;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Checks for new application releases on GitHub, falling back to the secondary
///     server when GitHub is unreachable. Avalonia port of the WPF CheckForUpdatesService.
///     When the user accepts an update, the single updater shared with the WPF app
///     (Updater.exe) is re-downloaded from the release assets (falling back to the local
///     copy when offline) and launched; the application then shuts down.
/// </summary>
internal partial class AvaloniaCheckForUpdatesService
{
    private const string RepoName = "SimpleLauncher";

    private const string SecondaryServerBaseUrl =
        "https://assets.purelogiccode.com/Simple%20Launcher/Simple%20Launcher/";

    private const string UpdaterFileName = "Updater";

    private static readonly string[] RepoOwners = ["purelogiccode"];
    private readonly IApplicationLifetime _applicationLifetime;
    private readonly IConfiguration _configuration;
    private readonly IExternalLinkService _externalLinks;
    private readonly HttpClient _httpClient;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBoxLibrary;
    private readonly IServiceProvider? _serviceProvider;
    private readonly string _updaterDirectory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaCheckForUpdatesService" /> class.
    /// </summary>
    /// <param name="httpClientFactory">The factory used to create the HTTP client for GitHub API requests.</param>
    /// <param name="messageBoxLibrary">The message box service used to prompt the user about updates.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="applicationLifetime">The application lifetime used to shut down the app after launching the updater.</param>
    /// <param name="configuration">The application configuration containing download URLs.</param>
    /// <param name="externalLinks">The platform adapter used for manual download links.</param>
    /// <param name="serviceProvider">The service provider used to resolve the optional update-log window.</param>
    public AvaloniaCheckForUpdatesService(IHttpClientFactory httpClientFactory,
        IUserDialogService messageBoxLibrary, ILogger logger, IApplicationLifetime applicationLifetime,
        IConfiguration configuration, IExternalLinkService externalLinks, IServiceProvider? serviceProvider = null)
        : this(httpClientFactory, messageBoxLibrary, logger, applicationLifetime,
            AppDomain.CurrentDomain.BaseDirectory, configuration, externalLinks, serviceProvider)
    {
    }

    /// <summary>
    ///     Test seam: resolves the updater against an isolated directory so tests never
    ///     touch (or launch) the real updater shipped in the application output.
    /// </summary>
    internal AvaloniaCheckForUpdatesService(IHttpClientFactory httpClientFactory,
        IUserDialogService messageBoxLibrary, ILogger logger, IApplicationLifetime applicationLifetime,
        string updaterDirectory, IConfiguration configuration, IExternalLinkService externalLinks,
        IServiceProvider? serviceProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _httpClient = httpClientFactory.CreateClient("UpdateCheckerClient");
        _messageBoxLibrary = messageBoxLibrary;
        _logger = logger;
        _applicationLifetime = applicationLifetime;
        _configuration = configuration;
        _externalLinks = externalLinks;
        _serviceProvider = serviceProvider;
        _updaterDirectory = updaterDirectory;
    }

    /// <summary>
    ///     Name of the updater executable shipped next to the application.
    /// </summary>
    internal static string UpdaterExecutableName => OperatingSystem.IsWindows()
        ? $"{UpdaterFileName}.exe"
        : UpdaterFileName;

    /// <summary>
    ///     Name of this application's executable, passed to the updater so it waits for
    ///     and restarts the correct app. The Windows release ships the Avalonia app as
    ///     <c>SimpleLauncher.exe</c>; the Linux/macOS payloads keep the historical name.
    /// </summary>
    internal static string AppExecutableName => OperatingSystem.IsWindows()
        ? "SimpleLauncher.exe"
        : "SimpleLauncher.Avalonia";

    /// <summary>
    ///     Gets the current runtime identifier used for release/updater asset names,
    ///     mirroring the updater's GitHubService (win-x64/win-arm64/linux-x64/linux-arm64/osx-arm64).
    ///     macOS always resolves to osx-arm64/osx-x64 so a mac build can never pick a Linux
    ///     payload by mistake.
    /// </summary>
    internal static string CurrentRuntimeIdentifier
    {
        get
        {
            var arch = RuntimeInformation.ProcessArchitecture;
            if (OperatingSystem.IsWindows()) return arch == Architecture.Arm64 ? "win-arm64" : "win-x64";
            if (OperatingSystem.IsMacOS()) return arch == Architecture.Arm64 ? "osx-arm64" : "osx-x64";

            return arch == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        }
    }

    /// <summary>
    ///     Name of the unified release package asset for a raw version and runtime identifier,
    ///     e.g. release_5.8.1_win-x64.zip. On Windows the bundle contains the Avalonia app as
    ///     SimpleLauncher.exe.
    /// </summary>
    internal static string ReleaseAssetName(string rawVersion, string rid)
    {
        return $"release_{rawVersion}_{rid}.zip";
    }

    /// <summary>
    ///     Name of the self-contained AppImage asset for a raw version and runtime identifier,
    ///     e.g. SimpleLauncher-5.8.4-linux-x64.AppImage. AppImages update by replacing the
    ///     outer file, so they do not use the portable release ZIP or the Updater.
    /// </summary>
    internal static string AppImageAssetName(string rawVersion, string rid)
    {
        return $"SimpleLauncher-{rawVersion}-{rid}.AppImage";
    }

    /// <summary>
    ///     Name of the single updater package asset for a runtime identifier,
    ///     e.g. updater_win-x64.zip.
    /// </summary>
    internal static string UpdaterAssetName(string rid)
    {
        return $"updater_{rid}.zip";
    }

    private string CurrentVersion
    {
        get
        {
            try
            {
                return NormalizeVersion(Assembly.GetExecutingAssembly().GetName().Version?.ToString());
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error getting CurrentVersion");
                return "0.0.0.0";
            }
        }
    }

    /// <summary>
    ///     Checks for updates silently and prompts the user if an update is available.
    ///     WPF parity: always shows the update window when a newer version is found.
    /// </summary>
    /// <param name="cancellationToken">Token cancelled when application shutdown begins.</param>
    /// <returns>A task representing the asynchronous update check operation.</returns>
    public async Task SilentCheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (PackagingEnvironment.UpdatesManagedExternally)
        {
            // Flatpak installs are updated by the software center (flatpak update), never by
            // the in-app updater: the payload lives on a read-only /app mount and the store
            // owns the release channel. macOS .app installs are replaced manually with the
            // next unsigned DMG, so they also skip the in-app updater.
            _logger.Information(
                "This install is updated outside the app (Flatpak software center or a new macOS DMG); skipping the update check");
            return;
        }

        try
        {
            var (latestVersion, releasePackageUrl, updaterZipAssetUrl, _) =
                await GetLatestReleaseInfoAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (latestVersion == null)
            {
                _logger.Information(
                    "Silent update check: could not determine the latest version (GitHub and the secondary server are unreachable)");
                return;
            }

            if (!IsNewVersionAvailable(CurrentVersion, latestVersion))
            {
                _logger.Information(
                    "Silent update check: no update available (current {CurrentVersion}, latest {LatestVersion})",
                    CurrentVersion, latestVersion);
                return;
            }

            _logger.Information("Silent update check: update {LatestVersion} available (current {CurrentVersion})",
                latestVersion, CurrentVersion);

            // WPF parity: prompt the user directly instead of just raising an event
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _messageBoxLibrary.ShowDialogAsync(UserDialogRequest.Compose(
                    UserDialogText.Concat(
                        UserDialogText.Localized("Thereisasoftwareupdateavailable"),
                        UserDialogText.Literal("\n"),
                        UserDialogText.Localized("Thecurrentversionis"),
                        UserDialogText.Literal(" " + CurrentVersion + "\n"),
                        UserDialogText.Localized("Theupdateversionis"),
                        UserDialogText.Literal(" " + latestVersion + "\n\n"),
                        UserDialogText.Localized("Doyouwanttodownloadandinstall")),
                    UserDialogText.Localized("UpdateAvailable"),
                    MessageBoxButton.YesNo));
            if (result == CoreMessageBoxResult.Yes)
            {
                if (PackagingEnvironment.IsAppImage)
                {
                    _logger.Information("AppImage update to {LatestVersion} confirmed by user", latestVersion);
                    await UpdateAppImageAsync(releasePackageUrl, latestVersion, TryGetMainWindow());
                    return;
                }

                _logger.Information("Update to {LatestVersion} confirmed by user; launching the updater",
                    latestVersion);
                await ShowUpdateWindowAsync(releasePackageUrl, updaterZipAssetUrl, TryGetMainWindow());
            }
        }
        catch (OperationCanceledException ex)
        {
            // HttpClient timeouts surface as TaskCanceledException (an
            // OperationCanceledException): an expected user-environment condition
            // (slow/flaky network — bug 68021), logged at Information so the
            // silent check never files a bug report.
            _logger.Information(ex, "Silent update check canceled (network timeout or user canceled)");
        }
        catch (TimeoutException ex)
        {
            // Same expected condition as above (bug 68021).
            _logger.Information(ex, "Silent update check timed out");
        }
        catch (HttpRequestException ex)
        {
            // Expected user-environment condition (offline, DNS failure, connection
            // refused): the silent check must never file a bug report.
            _logger.Information(ex, "Silent update check network failure");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error checking for updates (silent)");
        }
    }

    /// <summary>
    ///     Checks for updates manually and notifies the user whether an update is available or not.
    /// </summary>
    /// <param name="owner">The owner window for update dialogs (may be null).</param>
    /// <returns>A task representing the asynchronous update check operation.</returns>
    internal async Task ManualCheckForUpdatesAsync(Window? owner)
    {
        if (PackagingEnvironment.UpdatesManagedExternally)
        {
            // The store owns the update channel; a manual check can only point the user at
            // the release page (or at `flatpak update`). macOS .app installs download the
            // next DMG from the same release page.
            _logger.Information(
                "This install is updated outside the app (Flatpak software center or a new macOS DMG)");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
            return;
        }

        try
        {
            var (latestVersion, releasePackageUrl, updaterZipAssetUrl, _) = await GetLatestReleaseInfoAsync();

            if (latestVersion == null)
            {
                // Expected condition (both sources unreachable / offline); the user is
                // already notified via the message box below — not a bug report.
                _logger.Information(
                    "Could not determine the latest version (GitHub and the secondary server are unreachable)");
                await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
                return;
            }

            if (IsNewVersionAvailable(CurrentVersion, latestVersion))
            {
                var result = await _messageBoxLibrary.ShowDialogAsync(UserDialogRequest.Compose(
                    UserDialogText.Concat(
                        UserDialogText.Localized("Thereisasoftwareupdateavailable"),
                        UserDialogText.Literal("\n"),
                        UserDialogText.Localized("Thecurrentversionis"),
                        UserDialogText.Literal(" " + CurrentVersion + "\n"),
                        UserDialogText.Localized("Theupdateversionis"),
                        UserDialogText.Literal(" " + latestVersion + "\n\n"),
                        UserDialogText.Localized("Doyouwanttodownloadandinstall")),
                    UserDialogText.Localized("UpdateAvailable"),
                    MessageBoxButton.YesNo));
                if (result == CoreMessageBoxResult.Yes)
                {
                    if (PackagingEnvironment.IsAppImage)
                    {
                        _logger.Information("AppImage update to {LatestVersion} confirmed by user", latestVersion);
                        await UpdateAppImageAsync(releasePackageUrl, latestVersion, owner);
                        return;
                    }

                    _logger.Information("Update to {LatestVersion} confirmed by user; launching the updater",
                        latestVersion);
                    await ShowUpdateWindowAsync(releasePackageUrl, updaterZipAssetUrl, owner);
                }
            }
            else
            {
                await _messageBoxLibrary.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Localized("thereisnoupdateavailable"), UserDialogText.Literal("\n\n"), UserDialogText.Localized("Thecurrentversionis"), UserDialogText.Literal(" " + CurrentVersion)), UserDialogText.Localized("Noupdateavailable")));
            }
        }
        catch (Exception ex)
        {
            if (ex is HttpRequestException or OperationCanceledException)
            {
                // Expected user-environment condition (offline or timed out while the user
                // explicitly checked): the user is notified via the message box below —
                // not a bug report.
                _logger.Information(ex, "Error checking for updates (manual)");
            }
            else
            {
                _logger.Error(ex, "Error checking for updates (manual)");
            }

            await _messageBoxLibrary.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    /// <summary>
    ///     Launches the updater (downloading it from the release assets first when it is
    ///     not shipped next to the app) and shuts the application down. Port of the WPF
    ///     ReinstallSimpleLauncher flow — the updater replaces the app files while the
    ///     application process is exiting, then restarts it.
    /// </summary>
    /// <param name="updaterZipAssetUrl">URL of the updater package, or null when unknown.</param>
    public async Task ReinstallAndShutdownAsync(string? updaterZipAssetUrl = null)
    {
        if (PackagingEnvironment.UpdatesManagedExternally)
        {
            _logger.Information(
                "Reinstall requested from an externally managed install; pointing the user at the manual download page");
            await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
            return;
        }

        if (PackagingEnvironment.IsAppImage)
        {
            try
            {
                var (latestVersion, appImageUrl, _, _) = await GetLatestReleaseInfoAsync();
                await UpdateAppImageAsync(appImageUrl, latestVersion, TryGetMainWindow());
            }
            catch (Exception ex)
            {
                _logger.Information(ex, "AppImage reinstall failed");
                await _messageBoxLibrary.InstallUpdateManuallyAsync(_externalLinks, _configuration, _logger);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(updaterZipAssetUrl))
        {
            try
            {
                var (_, _, foundUpdaterUrl, _) = await GetLatestReleaseInfoAsync();
                updaterZipAssetUrl = foundUpdaterUrl;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to resolve the updater package URL for reinstall");
            }
        }

        await LaunchUpdaterAndShutdownAsync(updaterZipAssetUrl);
    }

}
