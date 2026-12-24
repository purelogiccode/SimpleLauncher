using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services.QuitOrReinstall;
using SimpleLauncher.Avalonia.Views;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;

namespace SimpleLauncher.Avalonia.Services.AvaloniaServices;

internal class MessageBoxLibraryService : IMessageBoxLibraryService
{
    private readonly IConfiguration _configuration;
    private readonly LocalizationService _localization;
    private readonly ILogger? _logger;
    private readonly IWindowContext _ctx;
    private readonly IServiceProvider? _serviceProvider;

    public MessageBoxLibraryService(IWindowContext c, IConfiguration configuration,
        LocalizationService localization, IServiceProvider? serviceProvider = null, ILogger? logger = null)
    {
        _ctx = c;
        _configuration = configuration;
        _localization = localization;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    private T Resolve<T>() where T : notnull
    {
        var provider = _serviceProvider ??
                       throw new InvalidOperationException("Service provider is not available.");
        return provider.GetRequiredService<T>();
    }

    /// <summary>
    ///     Displays a dialog described by localization keys, resolving the active language pack
    ///     and formatting any supplied arguments.
    /// </summary>
    public Task ShowAsync(UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var owner = O;
        if (owner is null) return Task.CompletedTask;

        return ShowAsync(owner,
            request.ResolveMessage(key => _localization.GetString(key)),
            request.ResolveTitle(key => _localization.GetString(key)),
            ToMessageButtons(request.Buttons), ToMessageIcon(request.Image));
    }

    /// <summary>
    ///     Displays a dialog described by localization keys and returns the selected button.
    /// </summary>
    public async Task<MessageBoxResult> ShowDialogAsync(UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var owner = O;
        if (owner is null) return MessageBoxResult.Cancel;

        return await ShowAsync(owner,
            request.ResolveMessage(key => _localization.GetString(key)),
            request.ResolveTitle(key => _localization.GetString(key)),
            ToMessageButtons(request.Buttons), ToMessageIcon(request.Image));
    }

    /// <summary>
    ///     The current owner window, or null when no window exists yet (e.g. startup
    ///     failures reported before the main window is shown). Never throws: every dialog
    ///     guards on <c>null</c>, and a throw here escaped those guards as an unobserved
    ///     task exception (bugs 67739/67737: "No window available").
    /// </summary>
    private Window? O
    {
        get
        {
            try
            {
                return _ctx.PlatformWindow as Window;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }


    public async Task ShowEmulatorDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem)
    {
        if (O == null) return;
        var downloaderror = _localization.GetString("Downloaderror", "Download error.");
        var wouldyouliketoberedirected = _localization.GetString("Wouldyouliketoberedirected",
            "Would you like to be redirected to the download page?");
        var error = _localization.GetString("Error", "Error");

        var result = await ShowAsync(O, $"{downloaderror}\n\n{wouldyouliketoberedirected}", error,
            MessageButtons.YesNo, MessageIcon.Error);
        if (result != MessageBoxResult.Yes) return;

        var downloadLink = selectedSystem.Emulators?.Emulator?.EmulatorDownloadLink;
        if (string.IsNullOrEmpty(downloadLink)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadLink,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser / broken link): not a bug report.
            _logger?.Information(ex, "Error opening the emulator download link");
            await ShowAsync(UserDialogRequest.Error("SimpleLaunchercouldnotopenthedownloadlink", "Error"));
        }
    }


    public Task ExtractionFailedMessageBoxAsync()
    {
        if (O == null) return Task.CompletedTask;
        var extractionfailed = _localization.GetString("Extractionfailed", "Extraction failed.");
        var ensurethefileisnotcorrupted =
            _localization.GetString("Ensurethefileisnotcorrupted", "Ensure the file is not corrupted.");
        var ensureyouhaveenoughspaceintheHdd = _localization.GetString("EnsureyouhaveenoughspaceintheHDD",
            "Ensure you have enough space in the HDD to extract the file.");
        var grantSimpleLauncheradministrative = _localization.GetString("GrantSimpleLauncheradministrative",
            "Grant 'Simple Launcher' administrative access and try again.");
        var ensuretheSimpleLauncherfolder = _localization.GetString("EnsuretheSimpleLauncherfolder",
            "Ensure the 'Simple Launcher' folder is a writable directory.");
        var temporarilydisableyourantivirus = _localization.GetString("Temporarilydisableyourantivirus",
            "Temporarily disable your antivirus software and try again.");
        var error = _localization.GetString("Error", "Error");
        return ShowAsync(O, $"{extractionfailed}\n\n{ensurethefileisnotcorrupted}\n" +
                            $"{ensureyouhaveenoughspaceintheHdd}\n{grantSimpleLauncheradministrative}\n" +
                            $"{ensuretheSimpleLauncherfolder}\n{temporarilydisableyourantivirus}", error,
            MessageButtons.Ok, MessageIcon.Error);
    }


    public async Task ReinstallSimpleLauncherFileMissingMessageBoxAsync()
    {
        if (O == null) return;

        var result = await ShowAsync(O,
            $"{_localization.GetString("Thefilemamedatcouldnotbefound", "The file 'mame.dat' could not be found in the application folder.")}\n\n" +
            $"{_localization.GetString("DoyouwanttoautomaticallyreinstallSimpleLaunchertofixit", "Do you want to automatically reinstall 'Simple Launcher' to fix it?")}",
            _localization.GetString("Error", "Error"), MessageButtons.YesNo, MessageIcon.Question);

        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }

    public async Task ShowCoreDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem)
    {
        if (O == null) return;
        var downloaderror = _localization.GetString("Downloaderror", "Download error.");
        var wouldyouliketoberedirected = _localization.GetString("Wouldyouliketoberedirected",
            "Would you like to be redirected to the download page?");
        var error = _localization.GetString("Error", "Error");

        var result = await ShowAsync(O, $"{downloaderror}\n\n{wouldyouliketoberedirected}", error,
            MessageButtons.YesNo, MessageIcon.Error);
        if (result != MessageBoxResult.Yes) return;

        var downloadLink = selectedSystem.Emulators?.Emulator?.CoreDownloadLink;
        if (string.IsNullOrEmpty(downloadLink)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadLink,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser / broken link): not a bug report.
            _logger?.Information(ex, "Error opening the core download link");
            await ShowAsync(UserDialogRequest.Error("SimpleLaunchercouldnotopenthedownloadlink", "Error"));
        }
    }

    public async Task NoHistoryXmlOrDatFoundMessageBoxAsync()
    {
        if (O == null) return;
        var nohistoryxmlfilefound = _localization.GetString("Nohistoryxmlfilefound2",
            "No 'history.dat' or 'history.xml' file found in the application folder.");
        var doyouwanttoreinstallSimpleLauncher = _localization.GetString("DoyouwanttoreinstallSimpleLauncher",
            "Do you want to reinstall 'Simple Launcher' to fix the issue?");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{nohistoryxmlfilefound}\n\n{doyouwanttoreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);

        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public async Task FailedToLoadParametersMdMessageBoxAsync()
    {
        if (O == null) return;
        var unabletoloadparametersmd = _localization.GetString("Unabletoloadparametersmd",
            "Unable to load 'parameters.md'. The file may be corrupted or in use.");
        var doyouwanttoautomaticreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoautomaticreinstallSimpleLauncher",
            "Do you want to automatic reinstall 'Simple Launcher' to fix it.");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{unabletoloadparametersmd}\n\n" +
                                        $"{doyouwanttoautomaticreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);
        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public async Task ThereWasAnErrorMountingTheFileMessageBoxAsync(int? exitCode = null)
    {
        if (O == null) return;
        _logger?.Debug("File mounting error. Exit code: {ExitCode}", exitCode);
        var simpleLauncherCouldNotMount = _localization.GetString("SimpleLaunchercouldnotmount",
            "'Simple Launcher' could not mount the selected game.");
        var reasonMessage = exitCode switch
        {
            -1073741510 => _localization.GetString("ThisDokanVersionIncompatible",
                "The installed version of Dokan may be incompatible. Try reinstalling or updating Dokan."),
            -1073741515 => _localization.GetString("Dokannotinstalled",
                "Dokan library is not installed. Dokan is required for mounting ZIP, CHD and disk image files."),
            _ => _localization.GetString("ThismaybeduetoDokannotbeinginstalled2",
                "This may be due to Dokan not being installed. Dokan is required for mounting ZIP, CHD and disk image files.")
        };
        var doYouWantToOpenBrowser = _localization.GetString("DoyouwanttoopenyourbrowsertodownloadDokan",
            "Do you want to open your browser to download Dokan?");
        var error = _localization.GetString("Error", "Error");
        var messageBoxResult = await ShowAsync(O,
            $"{simpleLauncherCouldNotMount}\n\n{reasonMessage}\n\n{doYouWantToOpenBrowser}",
            error, MessageButtons.YesNo, MessageIcon.Question);

        if (messageBoxResult != MessageBoxResult.Yes) return;

        var downloadPageUrl = _configuration.GetValue<string>("Urls:DokanyWebsite")
                              ?? "https://github.com/dokan-dev/dokany";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadPageUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser / headless session): not a bug report.
            _logger?.Information(ex, "Could not open the Dokan website");
            await ShowAsync(O,
                _localization.GetString("Anerroroccurredwhileopeningyourbrowser",
                    "An error occurred while opening your browser."),
                error, MessageButtons.Ok, MessageIcon.Error);
        }
    }


    public async Task HandleMissingRequiredFilesMessageBoxAsync(string fileList)
    {
        if (O == null) return;

        var thefollowingrequiredfilesaremissing = _localization.GetString(
            "Thefollowingrequiredfilesaremissing", "The following required file(s) are missing:");
        var missingRequiredFiles = _localization.GetString("MissingRequiredFiles", "Missing Required Files");
        var doyouwanttoreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoreinstallSimpleLauncher", "Do you want to reinstall 'Simple Launcher' to fix the issue?");

        var result = await ShowAsync(O,
            $"{thefollowingrequiredfilesaremissing}\n" +
            $"{fileList}\n\n" +
            $"{doyouwanttoreinstallSimpleLauncher}",
            missingRequiredFiles, MessageButtons.YesNo, MessageIcon.Question);

        if (result == MessageBoxResult.Yes)
        {
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
        }
        else
        {
            var pleasereinstallSimpleLauncher = _localization.GetString("PleasereinstallSimpleLauncher",
                "Please reinstall 'Simple Launcher' manually to fix the issue.");
            var theapplicationwillshutdown = _localization.GetString("Theapplicationwillshutdown",
                "The application will shutdown.");
            await ShowAsync(O, $"{pleasereinstallSimpleLauncher}\n\n{theapplicationwillshutdown}",
                missingRequiredFiles, MessageButtons.Ok, MessageIcon.Error);
            Resolve<AvaloniaQuitSimpleLauncher>().SimpleQuitApplication();
        }
    }


    public Task AzaharConfigurationInjectionPermissionErrorMessageBoxAsync()
    {
        if (O == null) return Task.CompletedTask;
        var title = _localization.GetString("InjectionFailed", "Injection Failed");
        var message1 = _localization.GetString("AzaharConfigPermissionError1",
            "Failed to inject Azahar configuration. The emulator is installed in a protected system directory.");
        var message2 = _localization.GetString("AzaharConfigPermissionError2",
            "The configuration file could not be modified due to insufficient permissions.");
        var message3 = _localization.GetString("AzaharConfigPermissionError3", "To fix this, either:");
        var message4 = _localization.GetString("AzaharConfigPermissionError4",
            "1. Run Simple Launcher as administrator, or");
        var message5 = _localization.GetString("AzaharConfigPermissionError5",
            @"2. Install Azahar in a user directory (e.g., C:\Users\YourName\Azahar)");
        var message6 = _localization.GetString("AzaharConfigPermissionError6",
            "The game will launch with the emulator's default settings.");
        return ShowAsync(O, $"{message1}\n\n{message2}\n\n{message3}\n{message4}\n{message5}\n\n" +
                            $"{message6}", title, MessageButtons.Ok, MessageIcon.Warning);
    }


    public async Task SystemXmlIsCorruptedMessageBoxAsync(string? logPath)
    {
        if (O == null) return;

        var systemxmliscorrupted = _localization.GetString("systemxmliscorrupted",
            "'system.xml' is corrupted or could not be opened.");
        var pleasefixitmanuallyordeleteit = _localization.GetString("Pleasefixitmanuallyordeleteit",
            "Please fix it manually or delete it.");
        var ifyouchoosetodeleteit = _localization.GetString("Ifyouchoosetodeleteit",
            "If you choose to delete it, 'Simple Launcher' will create a new one for you.");
        var theapplicationwillshutdown =
            _localization.GetString("Theapplicationwillshutdown", "The application will shutdown.");
        var wouldyouliketoopentheerroruserlog = _localization.GetString("Wouldyouliketoopentheerroruserlog",
            "Would you like to open the 'error_user.log' file to investigate the issue?");
        var error = _localization.GetString("Error", "Error");

        var result = await ShowAsync(O, $"{systemxmliscorrupted} {pleasefixitmanuallyordeleteit}\n\n" +
                                        $"{ifyouchoosetodeleteit}\n\n" +
                                        $"{theapplicationwillshutdown}" +
                                        $"{wouldyouliketoopentheerroruserlog}", error, MessageButtons.YesNo,
            MessageIcon.Error);

        if (result == MessageBoxResult.Yes)
        {
            if (!TryOpenLogFile(logPath))
            {
                await ShowAsync(O,
                    _localization.GetString("Thefileerroruserlog", "The file 'error_user.log' was not found!"),
                    error, MessageButtons.Ok, MessageIcon.Error);
            }
        }

        Resolve<AvaloniaQuitSimpleLauncher>().SimpleQuitApplication();
    }


    public async Task FileParametersMdIsEmptyMessageBoxAsync()
    {
        if (O == null) return;
        var thefileparametersmdisempty =
            _localization.GetString("Thefileparametersmdisempty", "The file 'parameters.md' is empty.");
        var doyouwanttoautomaticreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoautomaticreinstallSimpleLauncher",
            "Do you want to automatic reinstall 'Simple Launcher' to fix it.");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{thefileparametersmdisempty}\n\n" +
                                        $"{doyouwanttoautomaticreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);
        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public async Task GeolithDoesNotSupportCompressedFilesMessageBoxAsync()
    {
        if (O == null) return;
        var title = _localization.GetString("Error", "Error");
        var message1 = _localization.GetString("GeolithLibretroDllDoesNotSupportZIP1",
            "'geolith_libretro.dll' does not support ZIP, 7Z or RAR files.");
        var message2 = _localization.GetString("GeolithLibretroDllDoesNotSupportZIP2", "It only support NEO files.");
        var message3 = _localization.GetString("GeolithLibretroDllDoesNotSupportZIP3",
            "Please ensure you are running a compatible ROM set.");
        var message4 = _localization.GetString("GeolithLibretroDllDoesNotSupportZIP4",
            "Would you like to visit the url 'wiki.terraonion.com' to get more info about that?");
        var result = await ShowAsync(O, $"{message1}\n\n{message2}\n\n{message3}\n\n{message4}", title,
            MessageButtons.YesNo, MessageIcon.Warning);
        if (result == MessageBoxResult.Yes)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://wiki.terraonion.com/index.php/Neobuilder_Guide",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Could not open browser");
                await ShowAsync(O,
                    $"{_localization.GetString("Couldnotopenbrowser", "Could not open browser: ")}{ex.Message}",
                    _localization.GetString("Error", "Error"), MessageButtons.Ok, MessageIcon.Error);
            }
        }
    }


    public Task Pcsx2ConfigurationInjectionPermissionErrorMessageBoxAsync()
    {
        if (O == null) return Task.CompletedTask;
        var title = _localization.GetString("InjectionFailed", "Injection Failed");
        var message1 = _localization.GetString("Pcsx2ConfigPermissionError1",
            "Failed to inject PCSX2 configuration. The emulator is installed in a protected system directory.");
        var message2 = _localization.GetString("Pcsx2ConfigPermissionError2",
            "The configuration file could not be modified due to insufficient permissions.");
        var message3 = _localization.GetString("Pcsx2ConfigPermissionError3", "To fix this, either:");
        var message4 = _localization.GetString("Pcsx2ConfigPermissionError4",
            "1. Run Simple Launcher as administrator, or");
        var message5 = _localization.GetString("Pcsx2ConfigPermissionError5",
            @"2. Install PCSX2 in a user directory (e.g., C:\Users\YourName\PCSX2)");
        var message6 = _localization.GetString("Pcsx2ConfigPermissionError6",
            "The game will launch with the emulator's default settings.");
        return ShowAsync(O, $"{message1}\n\n{message2}\n\n{message3}\n{message4}\n{message5}\n\n" +
                            $"{message6}", title, MessageButtons.Ok, MessageIcon.Warning);
    }


    public Task FailedToSaveSettingsMessageBoxAsync()
    {
        if (O == null) return Task.CompletedTask;
        return ShowAsync(O,
            _localization.GetString("FailedToSaveSettings",
                "Failed to save settings. Please check that the application folder is writable and not locked by another process."),
            _localization.GetString("Error", "Error"), MessageButtons.Ok, MessageIcon.Error);
    }

    public async Task ReinstallSimpleLauncherFileCorruptedMessageBoxAsync()
    {
        if (O == null) return;

        var simpleLaunchercouldnotloadthefilemamedat = _localization.GetString(
            "SimpleLaunchercouldnotloadthefilemamedat",
            "'Simple Launcher' could not load the file 'mame.dat' or it is corrupted.");
        var doyouwanttoautomaticallyreinstall =
            _localization.GetString("DoyouwanttoautomaticallyreinstallSimpleLaunchertofixit",
                "Do you want to automatically reinstall 'Simple Launcher' to fix it?");
        var error = _localization.GetString("Error", "Error");

        var result = await ShowAsync(O,
            $"{simpleLaunchercouldnotloadthefilemamedat}\n\n" +
            $"{doyouwanttoautomaticallyreinstall}", error, MessageButtons.YesNo, MessageIcon.Question);

        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
        else
            Resolve<AvaloniaQuitSimpleLauncher>().SimpleQuitApplication();
    }


    public async Task NoSystemInParametersMdMessageBoxAsync()
    {
        if (O == null) return;
        var novalidsystemsfoundinthefileparametersmd = _localization.GetString(
            "Novalidsystemsfoundinthefileparametersmd", "No valid systems found in the file 'parameters.md'.");
        var doyouwanttoautomaticreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoautomaticreinstallSimpleLauncher",
            "Do you want to automatic reinstall 'Simple Launcher' to fix it.");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{novalidsystemsfoundinthefileparametersmd}\n\n" +
                                        $"{doyouwanttoautomaticreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);
        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public async Task DokanDriverNotInstalledMessageBoxAsync()
    {
        if (O == null) return;
        var dokanDriverNotFound = _localization.GetString("DokanDriverNotFound",
            "The Dokan file system driver (dokan2.dll) is required to mount archives as virtual drives. It does not appear to be installed on this system.");
        var doYouWantToOpenBrowser =
            _localization.GetString("DoyouwanttoopenyourbrowsertodownloadDokan",
                "Do you want to open your browser to download Dokan?");
        var error = _localization.GetString("Error", "Error");
        var messageBoxResult = await ShowAsync(O, $"{dokanDriverNotFound}\n\n{doYouWantToOpenBrowser}", error,
            MessageButtons.YesNo, MessageIcon.Question);

        // WPF parity: open the configured Dokan page only when the user agrees.
        if (messageBoxResult != MessageBoxResult.Yes) return;

        var downloadPageUrl = _configuration.GetValue<string>("Urls:DokanyWebsite")
                              ?? "https://github.com/dokan-dev/dokany";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadPageUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser / headless session): not a bug report.
            _logger?.Information(ex, "Could not open the Dokan website");
            await ShowAsync(O,
                _localization.GetString("Anerroroccurredwhileopeningyourbrowser",
                    "An error occurred while opening your browser."),
                error, MessageButtons.Ok, MessageIcon.Error);
        }
    }


    public async Task FileIsLockedMessageBoxAsync(string? tempFolderPath)
    {
        if (O == null) return;
        _logger?.Debug("File is locked. Temp folder: {TempFolderPath}", tempFolderPath);
        var downloadedFileIsLocked =
            _localization.GetString("Downloadedfileislocked", "Downloaded file is locked.");
        var grantAdministrative = _localization.GetString("GrantSimpleLauncheradministrative",
            "Grant 'Simple Launcher' administrative access and try again.");
        var disableAntivirus = _localization.GetString("Youcanalsotemporarilydisableyourantivirussoftware",
            "You can also temporarily disable your antivirus software or add 'Simple Launcher' folder to the antivirus exclusion list.");
        var ensureWritable = _localization.GetString("EnsuretheSimpleLauncher",
            "Ensure the 'Simple Launcher' folder is a writable directory.");
        var openTempFolderQuestion = _localization.GetString("OpenTempFolderQuestion",
            "Would you like to open the temporary folder to inspect the file?");
        var error = _localization.GetString("Error", "Error");

        var result = await ShowAsync(O,
            $"{downloadedFileIsLocked}\n\n{grantAdministrative}\n\n{disableAntivirus}\n\n{ensureWritable}\n\n{openTempFolderQuestion}",
            error, MessageButtons.YesNo, MessageIcon.Question);

        if (result != MessageBoxResult.Yes || string.IsNullOrWhiteSpace(tempFolderPath)) return;

        // WPF parity: open the temp folder and surface an error only when that fails.
        if (await ExternalLinkHelper.TryOpenFolderAsync(tempFolderPath, O)) return;

        await ShowAsync(O,
            _localization.GetString("ErrorOpeningFolderMessage", "Could not open the temporary folder."),
            _localization.GetString("ErrorOpeningFolderTitle", "Error Opening Folder"),
            MessageButtons.Ok, MessageIcon.Error);
    }


    public async Task ErrorWhileLoadingParametersMdMessageBoxAsync()
    {
        if (O == null) return;
        var unexpectederrorwhileloadingparametersmd = _localization.GetString(
            "Unexpectederrorwhileloadingparametersmd", "Unexpected error while loading 'parameters.md'.");
        var doyouwanttoautomaticreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoautomaticreinstallSimpleLauncher",
            "Do you want to automatic reinstall 'Simple Launcher' to fix it.");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{unexpectederrorwhileloadingparametersmd}\n\n" +
                                        $"{doyouwanttoautomaticreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);
        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public Task ShowDownloadFileLockedMessageBoxAsync(string tempFolderPath)
    {
        if (O == null) return Task.CompletedTask;
        _logger?.Debug("Download file is locked. Temp folder: {TempFolderPath}", tempFolderPath);
        var downloadFileLockedMessage = _localization.GetString("DownloadFileLockedMessage",
            "The download could not be completed because the temporary file is locked by another process (e.g., antivirus software).");
        var openTempFolderQuestion = _localization.GetString("OpenTempFolderQuestion",
            "Would you like to open the temporary folder to inspect the file?");
        var downloadFailedTitle = _localization.GetString("DownloadFailedTitle", "Download Failed");
        return ShowAsync(O, $"{downloadFileLockedMessage}\n\n{openTempFolderQuestion}", downloadFailedTitle,
            MessageButtons.YesNo, MessageIcon.Question);
    }

    public async Task MameUnableToLoadImageMessageBoxAsync()
    {
        if (O == null) return;

        var title = _localization.GetString("UnableToLoadImage", "Unable to Load Image");
        var message1 = _localization.GetString("MameUnableToLoadImageError1",
            "MAME emulator could not load the image file.");
        var message2 = _localization.GetString("MameUnableToLoadImageError2",
            "MAME is very restrictive about the filename of the game.");
        var message3 = _localization.GetString("MameUnableToLoadImageError3",
            "The filename of your game must match the expected filename to run on MAME.");
        var message4 = _localization.GetString("MameUnableToLoadImageError4",
            "Please ensure you are running a compatible ROM set.");
        var message5 = _localization.GetString("MameUnableToLoadImageError5",
            "Would you like to visit the PleasureDome website to download a compatible ROM set?");
        var result = await ShowAsync(O,
            $"{message1}\n\n" +
            $"{message2}\n\n" +
            $"{message3}\n\n" +
            $"{message4}\n\n" +
            $"{message5}", title, MessageButtons.YesNo, MessageIcon.Warning);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                var url = _configuration.GetValue<string>("Urls:PleasureDomeWebsite") ??
                          "https://pleasuredome.github.io/pleasuredome/index.html";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Could not open browser");
            }
        }
    }


    public async Task FileParametersMdIsMissingMessageBoxAsync()
    {
        if (O == null) return;
        var thefileparametersmdismissing =
            _localization.GetString("Thefileparametersmdismissing", "The file 'parameters.md' is missing.");
        var doyouwanttoautomaticreinstallSimpleLauncher = _localization.GetString(
            "DoyouwanttoautomaticreinstallSimpleLauncher",
            "Do you want to automatic reinstall 'Simple Launcher' to fix it.");
        var error = _localization.GetString("Error", "Error");
        var result = await ShowAsync(O, $"{thefileparametersmdismissing}\n\n" +
                                        $"{doyouwanttoautomaticreinstallSimpleLauncher}", error,
            MessageButtons.YesNo, MessageIcon.Question);
        if (result == MessageBoxResult.Yes)
            _ = Resolve<AvaloniaCheckForUpdatesService>().ReinstallAndShutdownAsync();
    }


    public async Task InstallUpdateManuallyMessageBoxAsync()
    {
        if (O == null) return;
        var therewasanerrorinstallingorupdating = _localization.GetString("Therewasanerrorinstallingorupdating",
            "There was an error installing or updating the application.");
        var wouldyouliketoberedirectedtothedownloadpage = _localization.GetString(
            "Wouldyouliketoberedirectedtothedownloadpage",
            "Would you like to be redirected to the download page to install or update it manually?");
        var error = _localization.GetString("Error", "Error");
        var messageBoxResult = await ShowAsync(O, $"{therewasanerrorinstallingorupdating}\n\n" +
                                                  $"{wouldyouliketoberedirectedtothedownloadpage}", error,
            MessageButtons.YesNo, MessageIcon.Question);

        if (messageBoxResult != MessageBoxResult.Yes) return;

        var downloadPageUrl = _configuration.GetValue<string>("Urls:GitHubReleases") ??
                              "https://github.com/purelogiccode/SimpleLauncher/releases/latest/";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadPageUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser): not a bug report.
            _logger?.Information(ex, "Error in method InstallUpdateManuallyMessageBoxAsync");
            var anerroroccurredwhileopeningthebrowser = _localization.GetString(
                "Anerroroccurredwhileopeningthebrowser", "An error occurred while opening the browser.");
            var theerrorwasreportedtothedeveloper = _localization.GetString("Theerrorwasreportedtothedeveloper",
                "The error was reported to the developer who will try to fix the issue.");
            await ShowAsync(O, $"{anerroroccurredwhileopeningthebrowser}\n\n{theerrorwasreportedtothedeveloper}",
                error, MessageButtons.Ok, MessageIcon.Error);
        }
    }


    public async Task MameUnknownSystemErrorMessageBoxAsync()
    {
        if (O == null) return;

        var title = _localization.GetString("UnknownSystemError", "Unknown System Error");
        var message1 = _localization.GetString("MameUnknownSystemError1",
            "MAME emulator could not find a matching compatible system to launch.");
        var message2 = _localization.GetString("MameUnknownSystemError2",
            "MAME is very restrictive about the filename of the game.");
        var message3 = _localization.GetString("MameUnknownSystemError3",
            "The filename of your game must match the expected filename to run on MAME.");
        var message4 = _localization.GetString("MameUnknownSystemError4",
            "Please ensure you are running a compatible ROM set.");
        var message5 = _localization.GetString("MameUnknownSystemError5",
            "Would you like to visit the PleasureDome website to download a compatible ROM set?");
        var result = await ShowAsync(O,
            $"{message1}\n\n" +
            $"{message2}\n\n" +
            $"{message3}\n\n" +
            $"{message4}\n\n" +
            $"{message5}", title, MessageButtons.YesNo, MessageIcon.Warning);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                var url = _configuration.GetValue<string>("Urls:PleasureDomeWebsite") ??
                          "https://pleasuredome.github.io/pleasuredome/index.html";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Could not open browser");
            }
        }
    }


    public async Task UpdaterLaunchFailedMessageBoxAsync()
    {
        if (O == null) return;
        var updaterLaunchFailed = _localization.GetString("UpdaterLaunchFailed", "Failed to launch the Updater.");
        var accessDeniedExplanation = _localization.GetString("AccessDeniedExplanation",
            "This may be due to insufficient permissions or Windows security settings blocking the file.");
        var wouldyouliketoberedirectedtothedownloadpage = _localization.GetString(
            "Wouldyouliketoberedirectedtothedownloadpage",
            "Would you like to be redirected to the download page to install or update it manually?");
        var error = _localization.GetString("Error", "Error");
        var messageBoxResult = await ShowAsync(O, $"{updaterLaunchFailed}\n\n{accessDeniedExplanation}\n\n" +
                                                  $"{wouldyouliketoberedirectedtothedownloadpage}", error,
            MessageButtons.YesNo, MessageIcon.Question);

        if (messageBoxResult != MessageBoxResult.Yes) return;

        var downloadPageUrl = _configuration.GetValue<string>("Urls:GitHubReleases") ??
                              "https://github.com/purelogiccode/SimpleLauncher/releases/latest/";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadPageUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Expected condition (no default browser): not a bug report.
            _logger?.Information(ex, "Error in method UpdaterLaunchFailedMessageBoxAsync");
            var anerroroccurredwhileopeningthebrowser = _localization.GetString(
                "Anerroroccurredwhileopeningthebrowser", "An error occurred while opening the browser.");
            var theerrorwasreportedtothedeveloper = _localization.GetString("Theerrorwasreportedtothedeveloper",
                "The error was reported to the developer who will try to fix the issue.");
            await ShowAsync(O, $"{anerroroccurredwhileopeningthebrowser}\n\n{theerrorwasreportedtothedeveloper}",
                error, MessageButtons.Ok, MessageIcon.Error);
        }
    }


    public async Task MameRomSetErrorMessageBoxAsync()
    {
        if (O == null) return;

        var title = _localization.GetString("ROMFilesNotFound", "ROM Files Not Found");
        var message1 = _localization.GetString("MameRomSetError1",
            "MAME emulator could not find required files to launch this game.");
        var message2 = _localization.GetString("MameRomSetError2x",
            "MAME is very restrictive about the filename of the game.");
        var message3 = _localization.GetString("MameRomSetError3",
            "Please ensure you are running a compatible ROM set.");
        var message4 = _localization.GetString("MameRomSetError4",
            "Would you like to visit the PleasureDome website to download a compatible ROM set?");
        var result = await ShowAsync(O,
            $"{message1}\n\n" +
            $"{message2}\n\n" +
            $"{message3}\n\n" +
            $"{message4}", title, MessageButtons.YesNo, MessageIcon.Warning);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                var url = _configuration.GetValue<string>("Urls:PleasureDomeWebsite") ??
                          "https://pleasuredome.github.io/pleasuredome/index.html";
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Could not open browser");
            }
        }
    }


    public Task ShowImagePackDownloadErrorMessageBoxAsync(EasyModeSystemConfig selectedSystem)
    {
        if (O == null) return Task.CompletedTask;
        _logger?.Debug("Image pack download error for system '{System}'", selectedSystem?.SystemName);
        var erroropeningthedownloadlink =
            _localization.GetString("Erroropeningthedownloadlink", "Error opening the download link.");
        var theerrorwasreportedtothedeveloper = _localization.GetString("Theerrorwasreportedtothedeveloper",
            "The error was reported to the developer who will try to fix the issue.");
        var error = _localization.GetString("Error", "Error");
        return ShowAsync(O, $"{erroropeningthedownloadlink}\n\n{theerrorwasreportedtothedeveloper}", error,
            MessageButtons.Ok, MessageIcon.Error);
    }


    public Task ShowExtractionFailedMessageBoxAsync(string tempFolderPath)
    {
        if (O == null) return Task.CompletedTask;
        _logger?.Debug("Extraction failed. Temp folder: {TempFolderPath}", tempFolderPath);
        var extractionFailedMessage = _localization.GetString("ExtractionFailedMessage",
            "The file was downloaded successfully, but automatic extraction failed. This can happen if an antivirus program is scanning or locking the file.");
        var openTempFolderQuestion = _localization.GetString("OpenTempFolderQuestion",
            "Would you like to open the temporary folder to inspect the file?");
        var extractionFailedTitle = _localization.GetString("ExtractionFailedTitle", "Extraction Failed");
        return ShowAsync(O, $"{extractionFailedMessage}\n\n{openTempFolderQuestion}", extractionFailedTitle,
            MessageButtons.YesNo, MessageIcon.Question);
    }


    private async Task<MessageBoxResult> ShowAsync(
        Window? owner, string message, string caption,
        MessageButtons buttons, MessageIcon icon)
    {
        if (owner is null) return MessageBoxResult.Cancel;

        // Dialogs are thread-affine. Store scanners run on thread-pool threads and may report
        // an image download timeout from there; constructing the Avalonia window on a worker
        // thread throws "The calling thread cannot access this object because a different
        // thread owns it" (bugs 70837/70892). Always create and show the dialog on the UI thread.
        if (Dispatcher.UIThread.CheckAccess())
            return await MessageDialogWindow.ShowAsync(GetDialogOwner(owner), message, caption, buttons, icon,
                _localization);

        return await Dispatcher.UIThread.InvokeAsync(() =>
            MessageDialogWindow.ShowAsync(GetDialogOwner(owner), message, caption, buttons, icon, _localization));
    }

    private static MessageButtons ToMessageButtons(MessageBoxButton buttons)
    {
        return buttons switch
        {
            MessageBoxButton.Ok => MessageButtons.Ok,
            MessageBoxButton.OkCancel => MessageButtons.OkCancel,
            MessageBoxButton.YesNo => MessageButtons.YesNo,
            MessageBoxButton.YesNoCancel => MessageButtons.YesNoCancel,
            _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, "Unsupported dialog button set.")
        };
    }

    private static MessageIcon ToMessageIcon(MessageBoxImage image)
    {
        return image switch
        {
            MessageBoxImage.None => MessageIcon.None,
            MessageBoxImage.Information => MessageIcon.Information,
            MessageBoxImage.Warning => MessageIcon.Warning,
            MessageBoxImage.Error => MessageIcon.Error,
            MessageBoxImage.Question => MessageIcon.Question,
            _ => throw new ArgumentOutOfRangeException(nameof(image), image, "Unsupported dialog image.")
        };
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
    private bool TryOpenLogFile(string? logPath)
    {
        string actualPath;
        try
        {
            actualPath = PathHelper.ResolveActualLogFile(logPath);
        }
        catch (Exception ex)
        {
            _logger?.Information(ex, "Failed to resolve the error log file");
            return false;
        }

        if (string.IsNullOrWhiteSpace(actualPath) || !File.Exists(actualPath))
            return false;

        if (TryStartProcess(new ProcessStartInfo { FileName = actualPath, UseShellExecute = true }))
            return true;

        // Fall back to a plain text editor when no application is associated with .log.
        var editor = OperatingSystem.IsWindows()
            ? "notepad.exe"
            : OperatingSystem.IsMacOS()
                ? "open"
                : "xdg-open";

        var fallback = new ProcessStartInfo { FileName = editor, UseShellExecute = false };
        fallback.ArgumentList.Add(actualPath);
        return TryStartProcess(fallback);
    }

    /// <summary>
    ///     Starts a process, treating a missing handler or an unavailable desktop session as an
    ///     expected user-environment condition rather than an application bug.
    /// </summary>
    private bool TryStartProcess(ProcessStartInfo startInfo)
    {
        try
        {
            Process.Start(startInfo);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.Information(ex, "Failed to open the error log file");
            return false;
        }
    }

    /// <summary>
    ///     WPF parity: <c>MessageBox.Show</c> without an explicit owner uses the active window.
    ///     Owning the dialog by the window that actually invoked it (Easy Mode, a config window)
    ///     keeps it above that modal child; always owning it by the MainWindow leaves the dialog
    ///     as a sibling transient on X11 and the window manager may stack it behind the child,
    ///     so the caller's loading overlay never clears (user-reported "Add System stuck").
    /// </summary>
    private static Window GetDialogOwner(Window owner)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return owner;

        var windows = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?
            .Windows;
        if (windows is null) return owner;

        // Keep a visible caller as the owner: a dialog raised from a modal child must not
        // be reparented to the main window (which may be disabled behind that child).
        if (owner.IsVisible) return owner;

        var active = windows.FirstOrDefault(window => window.IsActive && window.IsVisible);
        if (active is not null) return active;

        // Never hand Avalonia a non-visible owner: ShowDialog throws
        // "Cannot show window with non-visible owner" (bug 70148).
        return windows.FirstOrDefault(window => window.IsVisible) ?? owner;
    }
}
