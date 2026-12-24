using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services;

/// <summary>
///     Creates default system and image folders for a newly added system.
/// </summary>
public static class CreateDefaultSystemFoldersService
{
    /// <summary>
    ///     Creates the system folder, image folder, and all additional default folders for the specified system.
    /// </summary>
    /// <param name="systemName">The name of the system.</param>
    /// <param name="systemFolder">The path to the system's ROM folder.</param>
    /// <param name="systemImageFolder">The path to the system's image folder.</param>
    /// <param name="configuration">The application configuration for additional folder settings.</param>
    /// <param name="logErrors">The service used to log errors.</param>
    /// <param name="messageBox">The service used to display message boxes to the user.</param>
    public static async Task CreateFoldersAsync(string systemName, string systemFolder, string systemImageFolder,
        IConfiguration configuration, ILogger logErrors, IMessageBoxLibraryService messageBox)
    {
        // AppImage, Flatpak and macOS .app installs run from a read-only mount, so the
        // additional folders must live in the per-user content folder there. Using
        // AppDomain.CurrentDomain.BaseDirectory directly made every default folder
        // creation fail with "Read-only file system" on those packages.
        var baseDirectory = PathHelper.BaseFolder;
        var additionalFolders = configuration.GetValue<string[]>("AdditionalFolders") ??
        [
            "roms", "images", "title_snapshots", "gameplay_snapshots", "videos", "manuals", "walkthrough", "cabinets",
            "carts", "flyers", "pcbs"
        ];
        var resolvedSystemFolder = PathHelper.ResolveRelativeToAppDirectory(systemFolder);
        var resolvedSystemImageFolder = PathHelper.ResolveRelativeToAppDirectory(systemImageFolder);

        try
        {
            if (!string.IsNullOrEmpty(resolvedSystemFolder) && !Directory.Exists(resolvedSystemFolder))
            {
                try
                {
                    Directory.CreateDirectory(resolvedSystemFolder);
                }
                catch (Exception ex)
                {
                    // Notify developer
                    logErrors.Error(ex, "Error creating the primary system folder");

                    // Notify user
                    await messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));
                }
            }

            if (!string.IsNullOrEmpty(resolvedSystemImageFolder) && !Directory.Exists(resolvedSystemImageFolder))
            {
                try
                {
                    Directory.CreateDirectory(resolvedSystemImageFolder);
                }
                catch (Exception ex)
                {
                    // Notify developer
                    logErrors.Error(ex, "Error creating the primary image folder");

                    // Notify user
                    await messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));
                }
            }

            foreach (var folder in additionalFolders)
            {
                var folderPath = Path.Combine(baseDirectory, folder, systemName);
                if (Directory.Exists(folderPath)) continue;

                try
                {
                    Directory.CreateDirectory(folderPath);
                }
                catch (Exception ex)
                {
                    // Notify developer
                    logErrors.Error(ex, $"Error creating the {folder} folder.");

                    // Notify user
                    await messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));
                }
            }
        }
        catch (Exception ex)
        {
            // Notify developer
            const string contextMessage =
                "The application failed to create the necessary folders for the newly added system.";
            logErrors.Error(ex, contextMessage);

            // Notify user
            await messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));

            throw;
        }
    }
}
