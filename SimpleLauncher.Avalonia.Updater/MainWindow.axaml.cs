using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.Updater.Services;

namespace SimpleLauncher.Avalonia.Updater;

/// <summary>
///     Main window for the single updater that manages the update process for the Avalonia
///     SimpleLauncher app and migrates legacy WPF installs to it.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly string AppDirectory = AppDomain.CurrentDomain.BaseDirectory;

    /// <summary>
    ///     Shared HttpClient instance for the entire Updater application.
    /// </summary>
    internal static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromMinutes(5) };

    // Files to exclude during extraction to prevent self-destruction
    private static readonly string[] IgnoredFiles =
    [
        "Updater",
        "Updater.exe",
        "Updater.pdb",
        "Updater.dll",
        "Updater.deps.json",
        "Updater.runtimeconfig.json"
    ];

    private readonly string[] _args;
    private readonly CancellationTokenSource _cts;

    private readonly UpdateService _updateService;

    // UPD-18: re-entrancy guard — Opened can fire more than once.
    private int _updateStarted;

    // UPD-19: tracks a genuine user cancel (Cancel button / window close) so the
    // OperationCanceledException catch can tell it apart from a transport timeout,
    // which surfaces as TaskCanceledException with the token uncancelled.
    private volatile bool _cancelRequested;

    static MainWindow()
    {
        HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleLauncher-Updater");
    }

    /// <summary>
    ///     Parameterless constructor for the Avalonia runtime resource loader.
    /// </summary>
    public MainWindow() : this([])
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="MainWindow" /> class.
    /// </summary>
    /// <param name="args">Command line arguments, typically containing the process ID of the main application.</param>
    public MainWindow(string[] args)
    {
        InitializeComponent();
        _args = args;

        // Initialize services
        _updateService = CreateUpdateService();
        WireUpServiceEvents();

        Opened += (_, _) =>
        {
            Activate();
            Topmost = false; // Release topmost after initial show so user can switch away if needed
        };

        var applicationVersion = GetApplicationVersion();
        Log($"Updater version: {applicationVersion}\n");

        // Start update process async when window is loaded.
        // UPD-18: a second Opened must not start a concurrent extraction/restart.
        _cts = new CancellationTokenSource();
        Opened += async (_, _) =>
        {
            if (Interlocked.Exchange(ref _updateStarted, 1) == 1)
                return;
            await ExecuteUpdateAsync(_cts.Token);
        };

        // UPD-13: release the update cancellation source with the window.
        Closed += (_, _) =>
        {
            _cancelRequested = true;
            _cts.Cancel();
            _cts.Dispose();
        };
    }

    /// <summary>
    ///     Disposes the HttpClient instance. Should be called when the application is shutting down.
    ///     UPD-13: WPF parity — the Avalonia updater previously never disposed it.
    /// </summary>
    public static void DisposeHttpClient()
    {
        HttpClient.Dispose();
    }

    /// <summary>
    ///     Creates and configures the UpdateService with all required dependencies.
    /// </summary>
    private static UpdateService CreateUpdateService()
    {
        var gitHubService = new GitHubService(HttpClient);
        var downloadService = new DownloadService(HttpClient);
        var zipService = new ZipService(AppDirectory);
        var processService = new ProcessService();
        var dokanService = new DokanService(downloadService);

        return new UpdateService(gitHubService, downloadService, zipService, processService, dokanService,
            AppDirectory);
    }

    /// <summary>
    ///     Wires up event handlers for the UpdateService events.
    /// </summary>
    private void WireUpServiceEvents()
    {
        _updateService.LogMessage += (_, e) => Log(e.Value);
        _updateService.DownloadProgressChanged += (_, e) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                DownloadProgressBar.Value = e.Percentage;
                ProgressStatusText.Text = e.StatusText;
            });
        };
        _updateService.DownloadProgressReset += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                DownloadProgressBar.Value = 0;
                ProgressStatusText.Text = "Preparing download...";
            });
        };
        _updateService.ExtractionStarted += (_, _) =>
            Dispatcher.UIThread.Post(() => ProgressStatusText.Text = "Extracting files...");
        _updateService.ExtractionProgressChanged +=
            (_, e) => Dispatcher.UIThread.Post(() => ProgressStatusText.Text = e.StatusText);
        _updateService.ExtractionCompleted += (_, _) =>
            Dispatcher.UIThread.Post(() => ProgressStatusText.Text = "Extraction complete");
        _updateService.DokanInstallationPrompt += () =>
        {
            if (!OperatingSystem.IsWindows()) return Task.FromResult(false); // Dokan is Windows-only

            return Dispatcher.UIThread.InvokeAsync(() => DialogHelper.ShowYesNoAsync(this,
                "Dokan library is not installed.\n\n" +
                "Dokan is required for mounting ZIP, CHD and disk image files.\n\n" +
                "Do you want to download and install it now?",
                "Dokan Not Found"));
        };
    }

    /// <summary>
    ///     Gets the version of the currently executing assembly.
    /// </summary>
    private static string GetApplicationVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version?.ToString() ?? "Version not available";
    }

    /// <summary>
    ///     Executes the update process asynchronously with error handling and bug reporting.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the update operation.</param>
    private async Task ExecuteUpdateAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Parse process ID from command line arguments. UPD-08: the PID is validated
            // against the expected main-app process name — an unrelated/reused PID is
            // ignored (falling back to the by-name wait) instead of stalling the update.
            int? parsedPid = null;
            if (_args.Length > 0 &&
                int.TryParse(_args[0], CultureInfo.InvariantCulture, out var pid) && pid > 0)
            {
                parsedPid = pid;
            }

            // New releases pass the target application as the second argument; older WPF
            // releases passed only the PID, so the application is detected from the process
            // name as a fallback. On Linux/macOS the fallback must be the Avalonia process
            // name, not the Windows "SimpleLauncher" executable.
            var defaultAppProcessName = OperatingSystem.IsWindows()
                ? ProcessService.WindowsAppProcessName
                : ProcessService.AvaloniaAppProcessName;
            var targetAppProcessName =
                ProcessService.TryResolveAppProcessName(_args.Length > 1 ? _args[1] : null, parsedPid)
                ?? defaultAppProcessName;

            int? processId = null;
            if (parsedPid.HasValue)
            {
                processId = ProcessService.ValidateProcessId(parsedPid.Value, targetAppProcessName);
                if (!processId.HasValue)
                    Log($"Ignoring invalid process ID argument: {_args[0]} — waiting by process name instead.");
            }

            Log($"Target application: {targetAppProcessName}");

            CancelButton.IsEnabled = true;

            // Execute the update through the service
            var result = await _updateService.ExecuteUpdateAsync(processId, targetAppProcessName, IgnoredFiles,
                cancellationToken);

            if (result.Success)
            {
                await DialogHelper.ShowMessageAsync(this, "Update installed successfully.", "Success");

                // Restart the application FIRST: it is already closed, and the optional
                // Dokan step below can be cancelled (e.g. the user closes this window while
                // the success dialog is up) — that must never leave the user with no app.
                // UPD-16: only close on a real restart — a null/failed start must
                // tell the user to launch manually instead of vanishing.
                var restarted = _updateService.RestartMainApplication(targetAppProcessName);
                if (!restarted)
                {
                    Log("Update installed, but the application could not be restarted automatically.");
                    var restartHint = ProcessService.IsArchiveTempDirectory(AppDirectory)
                        ? "\n\nSimple Launcher appears to be running from a temporary archive folder " +
                          "(WinRAR/7-Zip). Extract the release ZIP to a permanent folder and start it from there."
                        : string.Empty;
                    await DialogHelper.ShowMessageAsync(this,
                        "Update installed successfully, but Simple Launcher could not be restarted automatically.\n\n" +
                        "Please start it manually." + restartHint,
                        "Restart Failed");
                }

                // Check if Dokan is installed and offer to install it if missing (Windows only).
                // A cancel during this optional step must not hide the successful restart.
                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        await _updateService.CheckAndInstallDokanAsync(cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        Serilog.Log.Information("Dokan check cancelled after a successful update");
                    }
                }

                Close();
            }
            else if (result.RequiresManualUpdate)
            {
                await RedirectToDownloadPageAsync(result.ErrorMessage ??
                                             "Automatic update failed.\n\nWould you like to update manually?");
            }
        }
        catch (OperationCanceledException)
        {
            // UPD-19: a genuine user cancel vs. a transport/timeout cancel
            // (HttpClient.Timeout leaves the user token uncancelled).
            if (_cancelRequested)
            {
                Serilog.Log.Information("Update was cancelled by the user");
                Log("Update was cancelled by the user.");
                ProgressStatusText.Text = "Cancelled";
                CancelButton.IsEnabled = false;
            }
            else
            {
                Serilog.Log.Information("Update timed out waiting for a network response");
                Log("Update timed out waiting for a network response.");
                await RedirectToDownloadPageAsync(
                    "The update timed out while contacting the update server.\n\nWould you like to update manually?");
            }
        }
        catch (Exception ex)
        {
            // Report bug to the bug report API
            Serilog.Log.Error(ex, "Error during main update execution");

            Log($"An error occurred during update process: {ex.Message}");
            Log("Please update manually.");
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _cancelRequested = true;
        _cts.Cancel();
        CancelButton.IsEnabled = false;
        Log("Cancelling update...");
    }

    private async Task RedirectToDownloadPageAsync(string message)
    {
        var result = await DialogHelper.ShowYesNoAsync(this, message, "Error");
        if (result) _updateService.OpenManualDownloadPage();

        Close();
    }

    private void Log(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Log(message));
            return;
        }

        // Route the user-visible updater progress through Serilog as well, so the log file
        // and the bug-report context contain the same sequence the window shows.
        Serilog.Log.Information("Updater: {Message}", message);

        if (IsLoaded)
        {
            try
            {
                LogTextBox.Text += $"{DateTime.Now:HH:mm:ss} - {message}{Environment.NewLine}";
                LogTextBox.CaretIndex = LogTextBox.Text?.Length ?? 0;
            }
            catch (InvalidOperationException ex)
            {
                // The window can close while an update is still writing progress; this is a
                // normal lifecycle race, not a bug.
                Serilog.Log.Debug(ex, "Could not append an update message to the closed log window");
            }
        }
    }
}