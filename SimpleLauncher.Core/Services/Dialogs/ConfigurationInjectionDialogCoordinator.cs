using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.Dialogs;

/// <summary>
///     Coordinates configuration-injection permission dialogs over <see cref="IUserDialogService" />
///     so the Avalonia dialog adapter stays free of emulator-specific message catalogs.
/// </summary>
public static class ConfigurationInjectionDialogCoordinator
{
    /// <summary>
    ///     Shows the Azahar configuration-injection permission warning.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task AzaharConfigurationPermissionErrorAsync(this IUserDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("AzaharConfigPermissionError1"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("AzaharConfigPermissionError2"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("AzaharConfigPermissionError3"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("AzaharConfigPermissionError4"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("AzaharConfigPermissionError5"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("AzaharConfigPermissionError6"));
        return dialogs.ShowAsync(UserDialogRequest.Warning(message, UserDialogText.Localized("InjectionFailed")));
    }

    /// <summary>
    ///     Shows the PCSX2 configuration-injection permission warning.
    /// </summary>
    /// <param name="dialogs">The dialog service used to display the warning.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task Pcsx2ConfigurationPermissionErrorAsync(this IUserDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);

        var message = UserDialogText.Concat(
            UserDialogText.Localized("Pcsx2ConfigPermissionError1"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Pcsx2ConfigPermissionError2"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Pcsx2ConfigPermissionError3"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("Pcsx2ConfigPermissionError4"),
            UserDialogText.Literal("\n"),
            UserDialogText.Localized("Pcsx2ConfigPermissionError5"),
            UserDialogText.Literal("\n\n"),
            UserDialogText.Localized("Pcsx2ConfigPermissionError6"));
        return dialogs.ShowAsync(UserDialogRequest.Warning(message, UserDialogText.Localized("InjectionFailed")));
    }
}
