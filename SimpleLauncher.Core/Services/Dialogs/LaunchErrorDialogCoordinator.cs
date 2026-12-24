using System.Diagnostics;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates launch-failure dialogs and the optional "open the error log" workflow on top
///     of <see cref="IUserDialogService" />. Kept separate from the dialog UI adapter so callers
///     compose localized requests and log-opening side effects through one small component.
/// </summary>
public static class LaunchErrorDialogCoordinator
{
    /// <summary>
    ///     Shows the generic game-launch failure dialog and opens the error log when requested.
    /// </summary>
    public static async Task CouldNotLaunchGameAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("SimpleLaunchercouldnotlaunch"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("MakesuretheROMorISOyouretrying"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("IfyouaretryingtorunRetroarchensurethattheBIOS"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("Alsomakesureyouarecallingtheemulator"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("YoucanturnoffthiserrormessageinExpertmode"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Doyouwanttoopenthefile"));
        var request = UserDialogRequest.Compose(message, UserDialogText.Localized("Error"),
            MessageBoxButton.YesNo, MessageBoxImage.Error);

        var result = await dialogs.ShowDialogAsync(request);
        if (result == MessageBoxResult.Yes && !string.IsNullOrEmpty(logPath))
            _ = TryOpenLogFile(logPath, logger);
    }

    /// <summary>
    ///     Shows the "could not launch this game" dialog and, when requested, opens the error log or
    ///     reports that it is missing.
    /// </summary>
    public static async Task CouldNotLaunchThisGameAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("SimpleLaunchercouldnotlaunchthisgame"),
                UserDialogText.Localized("Dowanttoopenthefileerroruserlog")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlogwasnotfound", logger);
    }

    /// <summary>
    ///     Shows the launch-error dialog for the selected game and optionally opens the error log.
    /// </summary>
    public static async Task ErrorLaunchingGameAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Therewasanerrorlaunchingtheselected"),
                UserDialogText.Localized("Dowanttoopenthefileerroruserlog")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlogwasnotfound", logger);
    }

    /// <summary>
    ///     Shows the invalid game-file-path help dialog and optionally opens the error log.
    /// </summary>
    public static async Task FilePathIsInvalidAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("SimpleLaunchercouldnotlaunch"),
                UserDialogText.Concat(
                    UserDialogText.Localized("Thefilepathisinvalid"),
                    UserDialogText.Literal("\n"),
                    UserDialogText.Localized("networkPathIssue"),
                    UserDialogText.Literal("\n"),
                    UserDialogText.Localized("usbDeviceIssue"),
                    UserDialogText.Literal("\n"),
                    UserDialogText.Localized("oneDriveIssue"),
                    UserDialogText.Literal("\n"),
                    UserDialogText.Localized("Avoidusingspecialcharactersinthefilepath")),
                UserDialogText.Localized("YoucanturnoffthiserrormessageinExpertmode"),
                UserDialogText.Localized("Doyouwanttoopenthefile")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlogwas", logger);
    }

    /// <summary>
    ///     Shows the gamepad-controller error dialog and optionally opens the error log.
    /// </summary>
    public static async Task GamePadErrorAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("TherewasanerrorwiththeGamePadController"),
                UserDialogText.Localized("GrantSimpleLauncheradministrative"),
                UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"),
                UserDialogText.Localized("Doyouwanttoopenthefile")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlogwas", logger);
    }

    /// <summary>
    ///     Shows the RetroArch parameter troubleshooting dialog and optionally opens the error log.
    /// </summary>
    public static async Task RetroArchParameterIssueAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("RetroArchParameterIssue"),
                UserDialogText.Localized("RetroArchParameterIssue2"),
                UserDialogText.Localized("RetroArchParameterIssue3"),
                UserDialogText.Localized("RetroArchParameterIssue4"),
                UserDialogText.Localized("Doyouwanttoopenthefileerroruserlog")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes && !string.IsNullOrEmpty(logPath))
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlogwas", logger);
    }

    /// <summary>
    ///     Shows the generic "there was an error launching this game" dialog and optionally opens the error log.
    /// </summary>
    public static async Task ThereWasAnErrorLaunchingThisGameAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Therewasanerrorlaunchingthisgame"),
                UserDialogText.Localized("YoucanturnoffthiserrormessageinExpertmode"),
                UserDialogText.Localized("Doyouwanttoopenthefile")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlog", logger);
    }

    /// <summary>
    ///     Shows the "unable to launch this game" prompt and optionally opens the error log.
    /// </summary>
    public static async Task WouldYouLikeToOpenTheLogAsync(this IUserDialogService dialogs, string? logPath,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("SimpleLauncherWasUnableToLaunchThisGame"),
                UserDialogText.Localized("Wouldyouliketoopentheerroruserlogfiletodebug")
            ],
            UserDialogText.Localized("Error"), MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes && !string.IsNullOrEmpty(logPath))
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlog", logger);
    }

    /// <summary>
    ///     Shows the batch-file failure dialog with optional exit code/error detail and opens the error log on request.
    /// </summary>
    public static async Task BatchFileFailedAsync(this IUserDialogService dialogs, string batchFilePath,
        string errorDetail, string? logPath, int? exitCode = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var batchFileName = Path.GetFileName(batchFilePath);
        var explanationKey = exitCode < 0
            ? "Theprogramlaunchedbythisbatch"
            : "Batchfilefailedexplanation";

        var message = UserDialogText.Concat(
            UserDialogText.Localized("Batchfilefailed"),
            UserDialogText.Literal("\n\n" + batchFileName + "\n\n"),
            UserDialogText.Literal(exitCode.HasValue ? $"Exit code: {exitCode.Value}\n\n" : ""),
            UserDialogText.Literal(!string.IsNullOrEmpty(errorDetail) ? $"Error: {errorDetail}\n\n" : ""),
            UserDialogText.Localized(explanationKey),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("YoucanturnoffthiserrormessageinExpertmode"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Doyouwanttoopenthefile"));
        var request = UserDialogRequest.Compose(message, UserDialogText.Localized("Error"),
            MessageBoxButton.YesNo, MessageBoxImage.Error);

        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes)
            await OpenLogOrReportMissingAsync(dialogs, logPath, "Thefileerroruserlog", logger);
    }

    private static async Task OpenLogOrReportMissingAsync(IUserDialogService dialogs, string? logPath,
        string missingLogKey, ILogger? logger)
    {
        if (!TryOpenLogFile(logPath, logger))
            await dialogs.ShowAsync(UserDialogRequest.Error(missingLogKey, "Error"));
    }

    /// <summary>
    ///     Opens the newest error log file with the operating system's default handler.
    /// </summary>
    /// <remarks>
    ///     The configured base name is date-stamped by the Serilog rolling sink, and .log files often
    ///     have no registered handler on Windows. This helper resolves the real file, falls back to a
    ///     plain text editor, and returns false (never throws) so callers can show an accurate message
    ///     instead of reporting a Win32Exception as an application bug (bug 70618).
    /// </remarks>
    internal static bool TryOpenLogFile(string? logPath, ILogger? logger)
    {
        string actualPath;
        try
        {
            actualPath = PathHelper.ResolveActualLogFile(logPath);
        }
        catch (Exception ex)
        {
            logger?.Information(ex, "Failed to resolve the error log file");
            return false;
        }

        if (string.IsNullOrWhiteSpace(actualPath) || !File.Exists(actualPath))
            return false;

        if (TryStartProcess(new ProcessStartInfo { FileName = actualPath, UseShellExecute = true }, logger))
            return true;

        // Fall back to a plain text editor when no application is associated with .log.
        var editor = OperatingSystem.IsWindows()
            ? "notepad.exe"
            : OperatingSystem.IsMacOS()
                ? "open"
                : "xdg-open";

        var fallback = new ProcessStartInfo { FileName = editor, UseShellExecute = false };
        fallback.ArgumentList.Add(actualPath);
        return TryStartProcess(fallback, logger);
    }

    /// <summary>
    ///     Starts a process, treating a missing handler or an unavailable desktop session as an
    ///     expected user-environment condition rather than an application bug.
    /// </summary>
    private static bool TryStartProcess(ProcessStartInfo startInfo, ILogger? logger)
    {
        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch (Exception ex)
        {
            logger?.Information(ex, "Failed to open the error log file");
            return false;
        }
    }
}
