using System.Net.NetworkInformation;

namespace SimpleLauncher.Avalonia.Updater.Services;

/// <summary>
///     Service that orchestrates the entire update process using other specialized services.
/// </summary>
internal class UpdateService
{
    private readonly string _appDirectory;
    private readonly DokanService _dokanService;
    private readonly DownloadService _downloadService;
    private readonly GitHubService _gitHubService;
    private readonly ProcessService _processService;
    private readonly ZipService _zipService;

    /// <summary>
    ///     Initializes a new instance of the UpdateService class.
    /// </summary>
    public UpdateService(
        GitHubService gitHubService,
        DownloadService downloadService,
        ZipService zipService,
        ProcessService processService,
        DokanService dokanService,
        string appDirectory)
    {
        _gitHubService = gitHubService;
        _downloadService = downloadService;
        _zipService = zipService;
        _processService = processService;
        _dokanService = dokanService;
        _appDirectory = appDirectory;

        // Wire up service events. _downloadService is subscribed once here; DokanService no
        // longer forwards the same DownloadService events (that delivered every message and
        // progress update twice, once directly and once through DokanService).
        _gitHubService.LogMessage += (_, e) => LogMessage?.Invoke(this, e);
        _downloadService.LogMessage += (_, e) => LogMessage?.Invoke(this, e);
        _downloadService.ProgressChanged += OnDownloadProgressChanged;
        _zipService.LogMessage += (_, e) => LogMessage?.Invoke(this, e);
        _zipService.ProgressChanged += OnExtractionProgressChanged;
        _processService.LogMessage += (_, e) => LogMessage?.Invoke(this, e);
        _dokanService.LogMessage += (_, e) => LogMessage?.Invoke(this, e);
    }

    /// <summary>
    ///     Event raised when Dokan is not installed and the user should be prompted.
    ///     Returns true if the user wants to install Dokan, false otherwise.
    /// </summary>
    public Func<Task<bool>>? DokanInstallationPrompt { get; set; }

    /// <summary>
    ///     Event raised when a log message should be displayed.
    /// </summary>
    public event EventHandler<EventArgs<string>>? LogMessage;

    /// <summary>
    ///     Event raised when download progress changes.
    /// </summary>
    public event EventHandler<DownloadProgressEventArgs>? DownloadProgressChanged;

    /// <summary>
    ///     Event raised when download progress should be reset.
    /// </summary>
    public event EventHandler? DownloadProgressReset;

    /// <summary>
    ///     Event raised when extraction progress changes.
    /// </summary>
    public event EventHandler<ExtractionProgressEventArgs>? ExtractionProgressChanged;

    /// <summary>
    ///     Event raised when extraction starts (to configure progress bar).
    /// </summary>
    public event EventHandler? ExtractionStarted;

    /// <summary>
    ///     Event raised when extraction completes.
    /// </summary>
    public event EventHandler? ExtractionCompleted;

    /// <summary>
    ///     Executes the complete update process.
    /// </summary>
    /// <param name="processId">The process ID of the main application to wait for, or null.</param>
    /// <param name="targetAppProcessName">The application process name to wait for and restart (WPF or Avalonia).</param>
    /// <param name="ignoredFiles">Files to exclude during extraction (typically updater files).</param>
    /// <param name="cancellationToken">Token to cancel the update operation.</param>
    /// <returns>The result of the update operation.</returns>
    public async Task<UpdateResult> ExecuteUpdateAsync(int? processId, string targetAppProcessName,
        string[] ignoredFiles,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_appDirectory))
        {
            return new UpdateResult
            {
                Success = false,
                ErrorMessage = "Could not determine the application directory.",
                RequiresManualUpdate = true
            };
        }

        // Self-updating from an archive viewer's temporary extraction cannot work: the
        // viewer deletes the folder when the app closes, and the restart then fails with
        // "Access is denied" (bug #68272). Refuse early with actionable guidance instead
        // of installing a doomed copy and reporting a crash on restart.
        if (ProcessService.IsArchiveTempDirectory(_appDirectory))
        {
            Log.Information(
                "Automatic update skipped: application directory is an archive viewer's temporary folder: {Directory}",
                _appDirectory);
            return new UpdateResult
            {
                Success = false,
                RequiresManualUpdate = true,
                ErrorMessage =
                    "Simple Launcher is running from a temporary folder created by an archive viewer " +
                    "(WinRAR/7-Zip). Updates cannot be installed there because the folder is deleted when " +
                    "the viewer closes.\n\nExtract the release ZIP to a permanent folder first, then update " +
                    "from there.\n\nWould you like to open the releases page to get a fresh ZIP?"
            };
        }

        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            return new UpdateResult
            {
                Success = false,
                ErrorMessage = "No network connection available. Please check your internet connection and try again.",
                RequiresManualUpdate = true
            };
        }

        try
        {
            // Wait for the main application to exit. Individual steps intentionally do not
            // log Warning+ themselves: the outer catch below classifies every failure exactly
            // once, so one failed update cannot file duplicate bug reports from several layers.
            await _processService.WaitForProcessExitAsync(processId, targetAppProcessName, cancellationToken);

            // Fetch the latest release from GitHub (with secondary-server fallback)
            var (_, assetUrl, fallbackAssetUrl) =
                await _gitHubService.GetLatestReleaseAssetUrlAsync(cancellationToken);

            // Download the update file to memory (retrying from the secondary server if the primary download fails)
            DownloadProgressReset?.Invoke(this, EventArgs.Empty);
            var updateFileStream =
                await DownloadWithFallbackAsync(assetUrl, fallbackAssetUrl, cancellationToken);

            // Configure ignored files for ZIP extraction
            _zipService.IgnoredFiles = ignoredFiles;

            // Extract the ZIP file
            try
            {
                ExtractionStarted?.Invoke(this, EventArgs.Empty);
                await _zipService.ExtractFromStreamAsync(updateFileStream, cancellationToken);
                ExtractionCompleted?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                await updateFileStream.DisposeAsync();
            }

            LogMessage?.Invoke(this, new EventArgs<string>("Update installed successfully."));

            return new UpdateResult
            {
                Success = true
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A file that stays locked by another process is an expected user-environment
            // condition — report it to the user with actionable guidance instead of a bug.
            if (ex is FileLockedException)
            {
                Log.Information(ex, "Automatic update failed: a file is still in use by another process");
                LogMessage?.Invoke(this,
                    new EventArgs<string>(
                        "The update could not be installed because a file is still in use by another process."));
                return new UpdateResult
                {
                    Success = false,
                    ErrorMessage =
                        "The update could not be installed because a file is still in use by another process.\n\n" +
                        "Close Simple Launcher (and any antivirus scan of the install folder), then try again — " +
                        "or update manually.",
                    RequiresManualUpdate = true
                };
            }

            // Network/transport failures (both sources already retried), a locked/denied
            // destination, an oversize payload and the app-did-not-exit timeout are expected
            // user conditions — log at Information, not as a bug. Only unexpected exceptions
            // are errors, and this is the single Error log for the whole update attempt.
            if (ex is HttpRequestException or IOException or TimeoutException or UnauthorizedAccessException
                or OutOfMemoryException or InvalidUpdateMetadataException)
                Log.Information(ex, "Automatic update failed");
            else
                Log.Error(ex, "Automatic update failed");

            LogMessage?.Invoke(this, new EventArgs<string>($"Automatic update failed: {ex.Message}"));
            return new UpdateResult
            {
                Success = false,
                ErrorMessage = "Automatic update failed.",
                RequiresManualUpdate = true
            };
        }
    }

    /// <summary>
    ///     Downloads the update file: one immediate retry of the primary source with a
    ///     short cancellable backoff, then the secondary server.
    ///     UPD-19: HttpClient.Timeout surfaces as TaskCanceledException with the user
    ///     token NOT cancelled, so a timeout is correctly treated as a transport
    ///     failure here — only a genuinely user-cancelled token skips the
    ///     retry/fallback and rethrows.
    /// </summary>
    private async Task<MemoryStream> DownloadWithFallbackAsync(string assetUrl, string? fallbackAssetUrl,
        CancellationToken cancellationToken)
    {
        var hasFallback = !string.IsNullOrEmpty(fallbackAssetUrl) &&
                          !string.Equals(assetUrl, fallbackAssetUrl, StringComparison.OrdinalIgnoreCase);

        Exception? lastPrimaryError = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await _downloadService.DownloadToMemoryAsync(assetUrl, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // User actually cancelled — don't retry or fall back
                throw;
            }
            catch (Exception ex)
            {
                lastPrimaryError = ex;
                Log.Information(ex, "Download from the primary source failed (attempt {Attempt}/2)", attempt);

                if (attempt == 1)
                {
                    LogMessage?.Invoke(this,
                        new EventArgs<string>(
                            $"Download from the primary source failed ({ex.Message}). Retrying..."));
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                }
            }
        }

        if (hasFallback)
        {
            LogMessage?.Invoke(this,
                new EventArgs<string>(
                    "Download from the primary source failed. Retrying from the secondary server..."));
            Log.Information(lastPrimaryError,
                "Download from the primary source failed twice; retrying from the secondary server: {FallbackUrl}",
                fallbackAssetUrl);
            DownloadProgressReset?.Invoke(this, EventArgs.Empty);
            return await _downloadService.DownloadToMemoryAsync(fallbackAssetUrl!, cancellationToken);
        }

        throw lastPrimaryError!;
    }

    /// <summary>
    ///     Restarts the main application after a successful update.
    /// </summary>
    /// <param name="targetAppProcessName">The application process name to restart (WPF or Avalonia).</param>
    /// <returns>True if the restart was successful, false otherwise.</returns>
    public bool RestartMainApplication(string targetAppProcessName)
    {
        // ProcessService appends the platform-appropriate extension and migrates the old
        // Windows "SimpleLauncher.Avalonia" name to the renamed SimpleLauncher.exe.
        return _processService.RestartApplication(_appDirectory, targetAppProcessName, "-whatsnew");
    }

    /// <summary>
    ///     Opens the manual download page for the user to download the update manually.
    /// </summary>
    public void OpenManualDownloadPage()
    {
        _processService.OpenUrl(GitHubService.GetReleasesPageUrl());
    }

    /// <summary>
    ///     Checks if Dokan is installed and offers to install it if missing.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the Dokan download/install wait.</param>
    public async Task CheckAndInstallDokanAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_dokanService.IsDokanInstalled())
            {
                LogMessage?.Invoke(this, new EventArgs<string>("Dokan is already installed. No action needed."));
                return;
            }

            // Dokan is not installed - ask the user
            LogMessage?.Invoke(this, new EventArgs<string>("Dokan library is not installed."));

            if (DokanInstallationPrompt != null)
            {
                var shouldInstall = await DokanInstallationPrompt.Invoke();
                if (!shouldInstall)
                {
                    LogMessage?.Invoke(this, new EventArgs<string>("Skipping Dokan installation."));
                    return;
                }
            }
            else
            {
                LogMessage?.Invoke(this,
                    new EventArgs<string>("No prompt handler configured. Skipping Dokan installation."));
                return;
            }

            // User chose to install Dokan
            LogMessage?.Invoke(this, new EventArgs<string>("Starting Dokan download and installation..."));
            await _dokanService.DownloadAndInstallDokanAsync(cancellationToken);
            LogMessage?.Invoke(this, new EventArgs<string>("Dokan installer has been launched."));
        }
        catch (OperationCanceledException)
        {
            // UPD-19: user cancellation is not an error — propagate without a bug report.
            throw;
        }
        catch (Exception ex)
        {
            // Download/install failures are expected user conditions (DokanService logs
            // them at Information) and unexpected ones were already reported there.
            // Stay at Information here so the bug-report sink never sees a second
            // Warning+ event for the same error.
            Log.Information(ex, "Error during Dokan installation check");
            LogMessage?.Invoke(this, new EventArgs<string>($"Error during Dokan check/installation: {ex.Message}"));
        }
    }

    private void OnDownloadProgressChanged(object? sender, EventArgs<DownloadProgressInfo> e)
    {
        var info = e.Value;
        string statusText;
        if (info.Percentage >= 0)
        {
            var speedText = DownloadService.FormatBytes(info.BytesPerSecond) + "/s";
            statusText =
                $"{DownloadService.FormatBytes(info.BytesRead)} / {DownloadService.FormatBytes(info.TotalBytes)} ({info.Percentage:F1}%) - {speedText}";
        }
        else
        {
            statusText = $"Downloaded: {DownloadService.FormatBytes(info.BytesRead)}";
        }

        DownloadProgressChanged?.Invoke(this, new DownloadProgressEventArgs
        {
            Percentage = info.Percentage,
            StatusText = statusText
        });
    }

    private void OnExtractionProgressChanged(object? sender, EventArgs<ExtractionProgressInfo> e)
    {
        var info = e.Value;
        var statusText = info.CurrentFile != null
            ? $"Extracting ({info.ExtractedCount}): {info.CurrentFile}"
            : "Extraction complete";

        ExtractionProgressChanged?.Invoke(this, new ExtractionProgressEventArgs
        {
            StatusText = statusText
        });
    }
}