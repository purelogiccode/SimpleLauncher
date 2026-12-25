using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates startup/recovery dialogs that offer an updater-based reinstall or a controlled
///     shutdown, over <see cref="IUserDialogService" /> and <see cref="IApplicationRecoveryService" />.
/// </summary>
public static class RecoveryDialogCoordinator
{
    /// <summary>
    ///     Shows the unexpected parameters.md load failure prompt.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task ErrorWhileLoadingParametersMdAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Unexpectederrorwhileloadingparametersmd",
            "DoyouwanttoautomaticreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the no-valid-systems prompt after parsing parameters.md.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task NoSystemInParametersMdAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Novalidsystemsfoundinthefileparametersmd",
            "DoyouwanttoautomaticreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the failed-to-load-parameters.md prompt.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FailedToLoadParametersMdAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Unabletoloadparametersmd",
            "DoyouwanttoautomaticreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the missing-parameters.md prompt.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FileParametersMdIsMissingAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Thefileparametersmdismissing",
            "DoyouwanttoautomaticreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the empty-parameters.md prompt.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task FileParametersMdIsEmptyAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Thefileparametersmdisempty",
            "DoyouwanttoautomaticreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the corrupt-mame.dat prompt: reinstall on Yes, or shut down on any other answer.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task ReinstallSimpleLauncherFileCorruptedAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("SimpleLaunchercouldnotloadthefilemamedat",
            "DoyouwanttoautomaticallyreinstallSimpleLaunchertofixit");
        return PromptReinstallOrShutdownAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the missing-mame.dat prompt and offers an updater-based reinstall.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task ReinstallSimpleLauncherFileMissingAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Thefilemamedatcouldnotbefound",
            "DoyouwanttoautomaticallyreinstallSimpleLaunchertofixit");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the missing ROM-history database prompt and offers an updater-based reinstall.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompt.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task NoHistoryXmlOrDatFoundAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery)
    {
        var request = CreateReinstallQuestion("Nohistoryxmlfilefound2",
            "DoyouwanttoreinstallSimpleLauncher");
        return PromptReinstallAsync(dialogs, recovery, request);
    }

    /// <summary>
    ///     Shows the corrupt-system.xml recovery prompt, optionally opens the error log on Yes,
    ///     and then shuts the application down.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompts.</param>
    /// <param name="logPath">The full path to the log file, if available.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <param name="logger">Optional logger for log-open failures.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task SystemXmlIsCorruptedAsync(this IUserDialogService dialogs, string? logPath,
        IApplicationRecoveryService? recovery, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (dialogs is IUserDialogAvailability { HasDialogOwner: false }) return;

        var message = UserDialogText.Concat(
            UserDialogText.Localized("systemxmliscorrupted"),
            UserDialogText.Literal(" "),
            UserDialogText.Localized("Pleasefixitmanuallyordeleteit"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Ifyouchoosetodeleteit"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Theapplicationwillshutdown"),
            UserDialogText.Localized("Wouldyouliketoopentheerroruserlog"));
        var request = UserDialogRequest.Compose(message, UserDialogText.Localized("Error"),
            MessageBoxButton.YesNo, MessageBoxImage.Error);

        var result = await dialogs.ShowDialogAsync(request);
        if (result == MessageBoxResult.Yes &&
            !LaunchErrorDialogCoordinator.TryOpenLogFile(logPath, logger))
        {
            await dialogs.ShowAsync(UserDialogRequest.Error("Thefileerroruserlog", "Error"));
        }

        recovery?.Shutdown();
    }

    /// <summary>
    ///     Shows the missing-required-files prompt. Yes triggers reinstall; any other answer
    ///     (including No, Cancel, Escape or closing the dialog) explains the shutdown and then
    ///     shuts the application down. Without a dialog owner the prompt is skipped.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the prompts.</param>
    /// <param name="recovery">Host recovery actions; may be null in unit tests.</param>
    /// <param name="fileList">The newline-separated list of missing required files.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task HandleMissingRequiredFilesAsync(this IUserDialogService dialogs,
        IApplicationRecoveryService? recovery, string fileList)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (dialogs is IUserDialogAvailability { HasDialogOwner: false }) return;

        var request = UserDialogRequest.Question(
            UserDialogText.Concat(
                UserDialogText.Localized("Thefollowingrequiredfilesaremissing"),
                UserDialogText.Literal("\n" + fileList + "\n\n"),
                UserDialogText.Localized("DoyouwanttoreinstallSimpleLauncher")),
            UserDialogText.Localized("MissingRequiredFiles"));
        var result = await dialogs.ShowDialogAsync(request);

        if (result == MessageBoxResult.Yes)
        {
            if (recovery is not null) _ = recovery.ReinstallAndShutdownAsync();
            return;
        }

        var guidance = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("PleasereinstallSimpleLauncher"),
                UserDialogText.Localized("Theapplicationwillshutdown")
            ],
            UserDialogText.Localized("MissingRequiredFiles"), MessageBoxButton.Ok, MessageBoxImage.Error);
        await dialogs.ShowAsync(guidance);
        recovery?.Shutdown();
    }

    private static UserDialogRequest CreateReinstallQuestion(string messageKey, string questionKey)
    {
        return UserDialogRequest.Question(
            UserDialogText.Concat(
                UserDialogText.Localized(messageKey),
                UserDialogText.Literal("\n\n"),
                UserDialogText.Localized(questionKey)),
            UserDialogText.Localized("Error"));
    }

    private static async Task PromptReinstallAsync(IUserDialogService dialogs,
        IApplicationRecoveryService? recovery, UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (await dialogs.ShowDialogAsync(request) == MessageBoxResult.Yes && recovery is not null)
            _ = recovery.ReinstallAndShutdownAsync();
    }

    private static async Task PromptReinstallOrShutdownAsync(IUserDialogService dialogs,
        IApplicationRecoveryService? recovery, UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (dialogs is IUserDialogAvailability { HasDialogOwner: false }) return;

        var result = await dialogs.ShowDialogAsync(request);
        if (result == MessageBoxResult.Yes)
        {
            if (recovery is not null) _ = recovery.ReinstallAndShutdownAsync();
        }
        else
        {
            // Any non-Yes answer (No, Cancel, Escape or closing the dialog) must shut down:
            // the application cannot run safely without the missing/corrupt required data.
            recovery?.Shutdown();
        }
    }
}
