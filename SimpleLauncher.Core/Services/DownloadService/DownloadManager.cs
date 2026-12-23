using System.Diagnostics;
using System.Runtime.Versioning;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.CleanAndDeleteFiles;
using SimpleLauncher.Core.Services.ExtractFiles;

namespace SimpleLauncher.Core.Services.DownloadService;

/// <inheritdoc />
/// <summary>
///     Manages the download and extraction of files with progress reporting and cancellation support.
/// </summary>
public class DownloadManager : IDisposable
{
    // Constants
    private const int RetryMaxAttempts = 3;
    private const int RetryBaseDelayMs = 1000;


    // Preflight headroom only. A fixed multi-GB threshold rejected small downloads (a 20 MB
    // image pack) on a disk that was merely a little full; the streaming write reports a real
    // ENOSPC and the partial file is removed on failure, so 256 MB is enough headroom.
    private const long DefaultRequiredSpaceBytes = 256L * 1024 * 1024; // 256 MB
    private readonly IDispatcherService _dispatcherService;
    private readonly IExtractionService _extractionService;

    // Private fields
    private readonly HttpClient _httpClient;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly Lock _lock = new();

    // Serializes DownloadFileAsync so a second call cannot Reset/dispose the
    // CancellationTokenSource while a first download is still using it (CORE-08).
    // Only one download owns the shared CTS and the shared status flags at a time.
    private readonly SemaphoreSlim _downloadGate = new(1, 1);
    private readonly ILogger _logger;
    private readonly IResourceProvider _resourceProvider;
    private CancellationTokenSource? _cancellationTokenSource;
    private bool _disposed;

    // Volatile backing fields for thread-safe state access across async/thread boundaries
    private volatile bool _isDownloadCompleted;
    private volatile bool _isFileLockedDuringDownload;
    private volatile bool _isUserCancellation;

    // Incremented by CancelDownload. A download snapshots it when the call starts: if the
    // value changed before the download's state reset, the stop request belongs to this
    // download and must not be discarded. Guarded by _lock.
    private long _cancelEpoch;

    /// <summary>
    ///     Initializes a new instance of the DownloadManager.
    /// </summary>
    public DownloadManager(IHttpClientFactory httpClientFactory, IExtractionService extractionService,
        ILogger logErrors, IResourceProvider resourceProvider, IDispatcherService dispatcherService)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _extractionService = extractionService ?? throw new ArgumentNullException(nameof(extractionService));
        _logger = logErrors ?? throw new ArgumentNullException(nameof(logErrors));
        _resourceProvider = resourceProvider ?? throw new ArgumentNullException(nameof(resourceProvider));
        _dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

        // Initialize temp folder
        TempFolder = Path.Combine(Path.GetTempPath(), "SimpleLauncher");

        try
        {
            Directory.CreateDirectory(TempFolder);
        }
        catch (Exception ex)
        {
            // Notify developer
            _logger.Error(ex, $"Error creating temp folder: {TempFolder}");
        }

        // Get HttpClient from the factory
        _httpClient = _httpClientFactory.CreateClient("DownloadClient")
                      ?? throw new InvalidOperationException(
                          "IHttpClientFactory.CreateClient returned null for 'DownloadClient'.");

        // Initialize cancellation token source
        _cancellationTokenSource = new CancellationTokenSource();
    }

    // Properties
    /// <summary>
    ///     Gets a value indicating whether the download was completed successfully.
    /// </summary>
    internal bool IsDownloadCompleted
    {
        get => _isDownloadCompleted;
        private set => _isDownloadCompleted = value;
    }

    /// <summary>
    ///     Gets a value indicating whether the download was canceled by the user.
    /// </summary>
    internal bool IsUserCancellation
    {
        get => _isUserCancellation;
        private set => _isUserCancellation = value;
    }

    /// <summary>
    ///     Gets the temporary folder used for downloads.
    /// </summary>
    internal string TempFolder { get; }

    /// <summary>
    ///     Maximum time without received data before a download attempt is treated as stalled.
    ///     The resilience pipeline only wraps SendAsync (headers), so without this a connection
    ///     that dies while the body is streaming would keep the read loop waiting forever (BUG-08).
    ///     Tests shorten it.
    /// </summary>
    internal TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Gets a value indicating whether the file was locked during the download attempt.
    /// </summary>
    internal bool IsFileLockedDuringDownload
    {
        get => _isFileLockedDuringDownload;
        private set => _isFileLockedDuringDownload = value;
    }

    /// <summary>
    ///     Releases all resources used by the DownloadManager, canceling any ongoing download.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;

        CancellationTokenSource? cts;
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            cts = _cancellationTokenSource;
            _cancellationTokenSource = null;
        }

        // Cancel and dispose outside the lock to prevent deadlock
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore
        }

        cts?.Dispose();

        _httpClient?.Dispose();

        try
        {
            _downloadGate.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Ignore - already disposed.
        }

        GC.SuppressFinalize(this);
    }

    // Events
    /// <summary>
    ///     Event raised when download progress changes.
    /// </summary>
    public event EventHandler<DownloadProgressEventArgs> DownloadProgressChanged = null!;

    // Methods
    /// <summary>
    ///     Cancels any ongoing download operation.
    /// </summary>
    internal void CancelDownload()
    {
        CancellationTokenSource? cts;
        lock (_lock)
        {
            if (_disposed)
                return;

            IsUserCancellation = true;
            _cancelEpoch++;
            cts = _cancellationTokenSource;
        }

        // Cancel outside the lock to prevent blocking and handle disposal races
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore - the CTS was already disposed
        }
    }

    /// <summary>
    ///     Replaces the cancellation token source for a new download attempt, but only when no
    ///     stop request arrived since <paramref name="expectedEpoch" /> was captured. Returns
    ///     false (leaving <see cref="IsUserCancellation" /> set) when a cancel raced with the
    ///     reset, so the request can never be swallowed by a fresh, uncancelled token source.
    /// </summary>
    private bool TryResetCancellationToken(long expectedEpoch)
    {
        CancellationTokenSource? oldCts;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, nameof(DownloadManager));

            if (_cancelEpoch != expectedEpoch)
            {
                IsUserCancellation = true;
                return false;
            }

            oldCts = _cancellationTokenSource;
            _cancellationTokenSource = new CancellationTokenSource();
        }

        // Dispose outside the lock to prevent deadlock and ObjectDisposedException races
        try
        {
            oldCts?.Cancel();
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Debug(ex, "Object was already disposed; continuing shutdown");
        }

        oldCts?.Dispose();
        return true;
    }

    /// <summary>
    ///     Downloads a file from the specified URL to a temporary location.
    /// </summary>
    /// <param name="downloadUrl">The URL to download from.</param>
    /// <param name="fileName">Optional custom file name to use.</param>
    /// <returns>The path to the downloaded file, or null if the download failed.</returns>
    internal async Task<string?> DownloadFileAsync(string downloadUrl, string? fileName = null)
    {
        // Snapshot the cancel epoch at invocation: a stop request that arrives after this
        // point (while the download is queued on the gate or mid-reset) must cancel this
        // download. A stop request from an earlier session does not change this value.
        long cancelEpochAtStart;
        lock (_lock)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DownloadManager));

            cancelEpochAtStart = _cancelEpoch;
        }

        // Serialize downloads so a second call can never Reset/dispose the shared
        // CancellationTokenSource while a first download still owns its token (CORE-08).
        try
        {
            await _downloadGate.WaitAsync();
        }
        catch (ObjectDisposedException ex)
        {
            throw new ObjectDisposedException(nameof(DownloadManager), ex);
        }

        try
        {
            bool canceledWhileQueued;
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed || _cancellationTokenSource == null,
                    nameof(DownloadManager));

                // Ordered against CancelDownload: either the stop request is seen here
                // (and honored) or CancelDownload runs after the reset and cancels the new
                // CTS — the flag clearing below can never swallow a pending stop request.
                canceledWhileQueued = _cancelEpoch != cancelEpochAtStart;
                if (canceledWhileQueued)
                {
                    IsUserCancellation = true;
                }
                else
                {
                    IsDownloadCompleted = false;
                    IsUserCancellation = false;
                    IsFileLockedDuringDownload = false;
                }
            }

            if (canceledWhileQueued)
            {
                _logger.Debug(
                    $"Download start skipped because a stop request arrived while it was queued: {downloadUrl}");
                return null;
            }

            // Reset the cancellation token source at the beginning of every download attempt.
            // Safe here: the gate guarantees no other download is using the old CTS. The reset
            // is atomic against CancelDownload (epoch check), so a stop request that lands
            // between the queued check above and this point is honored, not swallowed.
            if (!TryResetCancellationToken(cancelEpochAtStart))
            {
                _logger.Debug($"Download start aborted by a stop request: {downloadUrl}");
                return null;
            }

            // Determine a safe file name confined to TempFolder (CORE-05).
            // Both the caller-supplied fileName and the URL-derived name are untrusted:
            // strip directories, query strings, and invalid chars, then verify containment.
            fileName = GetSafeDownloadFileName(fileName, downloadUrl);

            // Create temp file path (guaranteed inside TempFolder by GetSafeDownloadFileName)
            var downloadFilePath = Path.Combine(TempFolder, fileName);

            // Attempt to delete any existing file to avoid file-lock issues
            // from a previous failed or cancelled download
            if (File.Exists(downloadFilePath))
            {
                try
                {
                    File.Delete(downloadFilePath);
                }
                catch
                {
                    // File may be locked by another process; proceed and let FileStream report the error
                }
            }

            // Check disk space
            var diskSpaceCheckResult = CheckAvailableDiskSpace(TempFolder);
            switch (diskSpaceCheckResult)
            {
                case false:
                    await RaiseProgressChangedAsync(new DownloadProgressEventArgs
                    {
                        ProgressPercentage = 0,
                        StatusMessage = GetResourceString("InsufficientdiskspaceinSimpleLauncherHDD",
                            "Insufficient disk space.")
                    });
                    throw new IOException("Insufficient disk space in 'Simple Launcher' HDD.");
                case null:
                    await RaiseProgressChangedAsync(new DownloadProgressEventArgs
                    {
                        ProgressPercentage = 0,
                        StatusMessage = GetResourceString("CannotCheckDiskSpace",
                            "Cannot check available disk space. The path may be inaccessible or you may lack permissions.")
                    });
                    throw new IOException(
                        "Cannot check disk space for 'Simple Launcher' HDD. The path may be inaccessible or you may lack permissions.");
            }

            CancellationToken token;
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed || _cancellationTokenSource == null, nameof(DownloadManager));

                token = _cancellationTokenSource.Token;
            }

            var currentRetry = 0;

            while (currentRetry <= RetryMaxAttempts && !IsUserCancellation)
            {
                try
                {
                    await DownloadWithProgressAsync(downloadUrl, downloadFilePath, token);

                    if (IsDownloadCompleted) return downloadFilePath;

                    currentRetry++;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
                                               or Polly.Timeout.TimeoutRejectedException)
                {
                    if (IsUserCancellation)
                    {
                        // A user cancel must not leave the partial download behind (BUG-07).
                        await DeleteFiles.TryDeleteFileAsync(downloadFilePath, _logger);
                        return null;
                    }

                    // Check for file lock specifically (by HResult first: the Windows
                    // exception message is localized and the English text check fails on
                    // non-English systems).
                    if (IsFileLockedError(ex) ||
                        ex.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase))
                    {
                        IsFileLockedDuringDownload = true;
                        await DeleteFiles.TryDeleteFileAsync(downloadFilePath, _logger);
                        return null;
                    }

                    currentRetry++;

                    // Cleanup partial file before retry
                    await DeleteFiles.TryDeleteFileAsync(downloadFilePath, _logger);

                    if (currentRetry > RetryMaxAttempts)
                    {
                        // Expected condition (download failed after all retries — slow/unreachable
                        // network, resilience timeouts): not a bug, keep it out of the bug report
                        // service (see bug 65965).
                        _logger.Information(ex, $"Download failed after all retries for {downloadUrl}");
                        break;
                    }

                    var delay = RetryBaseDelayMs * (int)Math.Pow(2, currentRetry - 1);
                    await RaiseProgressChangedAsync(new DownloadProgressEventArgs
                    {
                        ProgressPercentage = 0,
                        StatusMessage = $"Download error. Retrying ({currentRetry}/{RetryMaxAttempts})..."
                    });

                    try
                    {
                        await Task.Delay(delay, token);
                    }
                    catch (OperationCanceledException)
                    {
                        // A cancel during the retry delay must not leave the partial file.
                        await DeleteFiles.TryDeleteFileAsync(downloadFilePath, _logger);
                        return null;
                    }
                }
            }

            // Every attempt either failed or ended cleanly with fewer bytes than the
            // server declared (truncated response). Never leave that partial file behind
            // in the shared temp folder.
            await DeleteFiles.TryDeleteFileAsync(downloadFilePath, _logger);
            return null;
        }
        finally
        {
            try
            {
                _downloadGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Manager was disposed while the download was finishing; nothing to release.
            }
        }
    }


    /// <summary>
    ///     Extracts a compressed file to the specified destination, or installs a single-file
    ///     download (Linux .AppImage / .run / .sh emulators) by copying it into the destination.
    /// </summary>
    /// <param name="filePath">The path to the compressed file.</param>
    /// <param name="destinationPath">The destination path to extract to.</param>
    /// <returns>True if the extraction was successful, otherwise false.</returns>
    internal async Task<bool> ExtractFileAsync(string filePath, string destinationPath)
    {
        try
        {
            await _dispatcherService.InvokeAsync(() =>
            {
                OnProgressChanged(new DownloadProgressEventArgs
                {
                    ProgressPercentage = 0,
                    StatusMessage = GetResourceString("Extracting",
                        $"Extracting to {destinationPath}...")
                });
            });

            // Single-file emulator downloads (e.g. the .AppImage links used by the Linux Easy
            // Mode manifest) are not archives: install them directly instead of failing the
            // extraction and reporting a bug (bug #67537). macOS emulators are commonly
            // distributed as DMGs, which the archive extractor cannot open; mount the image
            // and install the .app bundle instead.
            var result = IsSingleFileExecutableDownload(filePath)
                ? await InstallSingleFileAsync(filePath, destinationPath)
                : OperatingSystem.IsMacOS() && IsDiskImageDownload(filePath)
                    ? await InstallMacDiskImageAsync(filePath, destinationPath)
                    : await _extractionService.ExtractToFolderAsync(filePath, destinationPath);

            if (result)
            {
                await _dispatcherService.InvokeAsync(() =>
                {
                    OnProgressChanged(new DownloadProgressEventArgs
                    {
                        ProgressPercentage = 100,
                        StatusMessage = GetResourceString("ExtractionCompleted", "Extraction completed successfully.")
                    });
                });
            }
            else
            {
                await _dispatcherService.InvokeAsync(() =>
                {
                    OnProgressChanged(new DownloadProgressEventArgs
                    {
                        ProgressPercentage = 0,
                        StatusMessage = GetResourceString("ExtractionFailed", "Extraction failed.")
                    });
                });
            }

            return result;
        }
        catch (Exception ex)
        {
            await _dispatcherService.InvokeAsync(() =>
            {
                OnProgressChanged(new DownloadProgressEventArgs
                {
                    ProgressPercentage = 0,
                    StatusMessage = GetResourceString("ExtractionError", $"Extraction error: {ex.Message}")
                });
            });

            // Notify developer
            _logger.Error(ex, $"Error extracting file: {filePath} to {destinationPath}");

            return false;
        }
    }

    /// <summary>
    ///     Returns true for downloaded files that are single-file executables rather than
    ///     archives: Linux AppImages and .run/.sh wrappers, which are installed by copying
    ///     them into the destination folder (bug #67537).
    /// </summary>
    internal static bool IsSingleFileExecutableDownload(string filePath)
    {
        var extension = Path.GetExtension(filePath);
        return extension.Equals(".appimage", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".run", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".sh", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Installs a single-file download (e.g. a Linux .AppImage emulator) by copying it into
    ///     the destination folder and, on Unix, adding the execute bits so the emulator can be
    ///     launched straight away (bug #67537).
    /// </summary>
    private async Task<bool> InstallSingleFileAsync(string filePath, string destinationPath)
    {
        var resolvedDestinationPath = PathHelper.ResolveRelativeToAppDirectory(destinationPath);
        if (string.IsNullOrEmpty(resolvedDestinationPath))
        {
            // Notify developer
            _logger.Error(
                $"Error installing the downloaded file: the destination path could not be resolved: {destinationPath}");
            return false;
        }

        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(fileName))
        {
            // Notify developer
            _logger.Error($"Error installing the downloaded file: the file name could not be determined: {filePath}");
            return false;
        }

        var destinationFilePath = Path.Combine(resolvedDestinationPath, fileName);

        try
        {
            Directory.CreateDirectory(resolvedDestinationPath);

            // Copy rather than move: the temp file lives in the shared SimpleLauncher temp
            // folder and a cross-device rename fails on Unix when /tmp is a different filesystem.
            await Task.Run(() => File.Copy(filePath, destinationFilePath, true));

            if (!OperatingSystem.IsWindows())
            {
                // AppImages and .run/.sh wrappers are launched directly: without the execute
                // bits Process.Start fails with EACCES (LB-18).
                try
                {
                    ExtractionService.EnsureExecuteBits(destinationFilePath);
                }
                catch (Exception ex)
                {
                    _logger.Debug(
                        $"[DownloadManager] Could not set the execute bits on {destinationFilePath}: {ex.Message}");
                }
            }

            _logger.Information($"Downloaded file installed directly (not an archive): {destinationFilePath}");
            return true;
        }
        catch (Exception ex)
        {
            // Notify developer
            _logger.Error(ex, $"Error installing the downloaded file: {filePath} to {destinationPath}");
            return false;
        }
    }

    /// <summary>
    ///     Returns true for a macOS disk image download (.dmg). DMGs are mounted with
    ///     <c>hdiutil</c> and their <c>.app</c> bundles are copied into the destination;
    ///     they are not archives the normal extractor can open.
    /// </summary>
    internal static bool IsDiskImageDownload(string filePath)
    {
        return Path.GetExtension(filePath).Equals(".dmg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Installs a macOS emulator shipped as a DMG: mounts the image read-only, copies
    ///     every top-level <c>.app</c> bundle into the destination with <c>ditto</c> (which
    ///     preserves the bundle's code signature and resource forks), clears the quarantine
    ///     attribute so the freshly installed app can launch, and restores the execute bits
    ///     on the bundle's Mach-O executables.
    /// </summary>
    /// <param name="filePath">The downloaded .dmg file.</param>
    /// <param name="destinationPath">The folder that receives the .app bundle(s).</param>
    [SupportedOSPlatform("macos")]
    private async Task<bool> InstallMacDiskImageAsync(string filePath, string destinationPath)
    {
        var resolvedDestinationPath = PathHelper.ResolveRelativeToAppDirectory(destinationPath);
        if (string.IsNullOrEmpty(resolvedDestinationPath))
        {
            _logger.Information(
                $"Error installing the macOS disk image: the destination path could not be resolved: {destinationPath}");
            return false;
        }

        var mountPoint = Path.Combine(TempFolder, $"dmg-{Guid.NewGuid():N}");
        var attached = false;
        try
        {
            Directory.CreateDirectory(resolvedDestinationPath);
            Directory.CreateDirectory(mountPoint);

            var attach = await RunProcessAsync("hdiutil",
                ["attach", "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mountPoint, filePath],
                TimeSpan.FromMinutes(5));
            if (attach.ExitCode != 0)
            {
                // Expected user-environment condition (damaged/unsupported image): Information.
                _logger.Information(
                    $"Could not mount the macOS disk image: {filePath}. hdiutil exit code {attach.ExitCode}: {attach.StandardError.Trim()}");
                return false;
            }
            attached = true;

            var appBundles = Directory.EnumerateDirectories(mountPoint, "*.app", SearchOption.TopDirectoryOnly)
                .ToList();
            if (appBundles.Count == 0)
            {
                _logger.Information(
                    $"The macOS disk image does not contain a top-level .app bundle: {filePath}");
                return false;
            }

            foreach (var appBundle in appBundles)
            {
                var destinationApp = Path.Combine(resolvedDestinationPath, Path.GetFileName(appBundle));
                if (Directory.Exists(destinationApp))
                {
                    Directory.Delete(destinationApp, true);
                }

                var copy = await RunProcessAsync("ditto", [appBundle, destinationApp], TimeSpan.FromMinutes(10));
                if (copy.ExitCode != 0)
                {
                    _logger.Information(
                        $"Could not copy {Path.GetFileName(appBundle)} out of the macOS disk image. ditto exit code {copy.ExitCode}: {copy.StandardError.Trim()}");
                    return false;
                }

                // The image carries the quarantine flag from the download; without clearing it
                // Gatekeeper blocks the emulator the user just installed from Easy Mode.
                await RunProcessAsync("xattr",
                    ["-dr", "com.apple.quarantine", destinationApp], TimeSpan.FromMinutes(1));

                MakeAppBundleExecutable(destinationApp);
            }

            _logger.Information(
                $"Installed {appBundles.Count} macOS app bundle(s) from {Path.GetFileName(filePath)} into {resolvedDestinationPath}");
            return true;
        }
        catch (Exception ex)
        {
            // Expected user-environment condition (unmountable/corrupt image): Information.
            _logger.Information(ex, $"Error installing the macOS disk image: {filePath}");
            return false;
        }
        finally
        {
            if (attached)
            {
                await RunProcessAsync("hdiutil", ["detach", mountPoint, "-force"], TimeSpan.FromMinutes(1));
            }

            try
            {
                if (Directory.Exists(mountPoint)) Directory.Delete(mountPoint, true);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not remove the DMG mount point {mountPoint}: {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Restores the execute bits on every Mach-O executable inside a freshly copied
    ///     <c>.app</c> bundle (zip/DMG extraction does not always preserve them on Unix).
    /// </summary>
    [SupportedOSPlatform("macos")]
    private void MakeAppBundleExecutable(string appBundlePath)
    {
        var macOsDirectory = Path.Combine(appBundlePath, "Contents", "MacOS");
        if (!Directory.Exists(macOsDirectory)) return;

        foreach (var executable in Directory.EnumerateFiles(macOsDirectory, "*", SearchOption.AllDirectories))
        {
            try
            {
                ExtractionService.EnsureExecuteBits(executable);
            }
            catch (Exception ex)
            {
                _logger.Debug(
                    $"[DownloadManager] Could not set the execute bits on {executable}: {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Runs an external process with an argument list (never a shell string) and returns
    ///     its exit code and captured output. A timeout kills the process and reports -1.
    /// </summary>
    private async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process();
        process.StartInfo = startInfo;
        process.Start();
        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (Exception ex)
            {
                _logger.Debug($"[DownloadManager] process.Kill() failed: {ex.Message}");
            }

            return (-1, await standardOutputTask, $"timed out after {timeout.TotalSeconds:N0}s");
        }

        return (process.ExitCode, await standardOutputTask, await standardErrorTask);
    }

    private async Task DownloadWithProgressAsync(string downloadUrl, string destinationPath,
        CancellationToken cancellationToken)
    {
        // Create request
        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);

        using var response =
            await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;

        // Ensure the temp folder exists before opening the file. The folder is created in the
        // constructor but the startup cleanup (CleanSimpleLauncherFolderService) deletes it in the
        // background while the app runs — without this, FileMode.Create throws
        // DirectoryNotFoundException and the download fails without ever starting.
        Directory.CreateDirectory(TempFolder);

        // Open stream: always start fresh (retries are handled by the resilience pipeline)
        await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write,
            FileShare.ReadWrite, 8192, true);
        await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);

        var buffer = new byte[8192];
        var totalBytesRead = 0L;
        var lastProgressUpdate = DateTime.Now;

        // The resilience pipeline wraps only SendAsync, so a connection that dies while the body
        // is streaming would keep this read loop waiting forever. Reset an idle timer before every
        // read: a stalled attempt fails like a network error (and is retried) instead of hanging.
        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        while (true)
        {
            stallCts.CancelAfter(StallTimeout);
            int bytesRead;
            try
            {
                bytesRead = await contentStream.ReadAsync(buffer, stallCts.Token);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException(
                    $"Download stalled: no data received for {StallTimeout.TotalSeconds:0.#} seconds.",
                    ex);
            }

            if (bytesRead <= 0) break;

            if (IsUserCancellation) throw new TaskCanceledException();

            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
            totalBytesRead += bytesRead;

            // Throttle UI updates to 10fps
            if ((DateTime.Now - lastProgressUpdate).TotalMilliseconds >= 100)
            {
                // Content-Length 0 (or missing) must not produce NaN/Infinity percentages.
                var progressPercentage = totalBytes is > 0 ? (double)totalBytesRead / totalBytes.Value * 100 : 0;
                var sizeStatus = totalBytes.HasValue
                    ? $"{FormatFileSize.FormatToHumanReadable(totalBytesRead)} of {FormatFileSize.FormatToHumanReadable(totalBytes.Value)}"
                    : $"{FormatFileSize.FormatToHumanReadable(totalBytesRead)}";

                await RaiseProgressChangedAsync(new DownloadProgressEventArgs
                {
                    BytesReceived = totalBytesRead,
                    TotalBytesToReceive = totalBytes,
                    ProgressPercentage = progressPercentage,
                    StatusMessage =
                        $"{GetResourceString("Downloading", "Downloading")}: {sizeStatus} ({progressPercentage:F1}%)"
                });
                lastProgressUpdate = DateTime.Now;
            }
        }

        // Final validation
        if (!totalBytes.HasValue || totalBytesRead >= totalBytes.Value)
        {
            IsDownloadCompleted = true;
            await RaiseProgressChangedAsync(new DownloadProgressEventArgs
            {
                BytesReceived = totalBytesRead,
                TotalBytesToReceive = totalBytes,
                ProgressPercentage = 100,
                StatusMessage =
                    $"{GetResourceString("Downloadcomplete2", "Download complete")}: {FormatFileSize.FormatToHumanReadable(totalBytesRead)}"
            });
        }
    }

    /// <summary>
    ///     Checks if there is enough disk space available in the specified folder.
    /// </summary>
    private static bool? CheckAvailableDiskSpace(string folderPath, long requiredSpace = DefaultRequiredSpaceBytes)
    {
        try
        {
            folderPath = Path.GetFullPath(folderPath);

            // DriveInfo rejects UNC roots ("Drive name must be a root directory"), which
            // turned every download into "Cannot check disk space" when %TEMP% is
            // redirected to a file share (VDI/roaming profiles). The check is advisory,
            // so treat an unavailable free-space figure as "enough" and let the download
            // proceed instead of failing it. On Unix the real mount containing the path is
            // resolved (Path.GetPathRoot would always return "/").
            if (Path.GetPathRoot(folderPath)?.StartsWith('\\') == true) return true;

            var driveInfo = PathHelper.GetDriveInfoForPath(folderPath);
            if (driveInfo is null || !driveInfo.IsReady) return true;
            return driveInfo.AvailableFreeSpace > requiredSpace;
        }
        catch
        {
            // If we can't check disk space (e.g., network drive issues, permissions),
            // return null to indicate inability to check rather than insufficient space.
            return null;
        }
    }

    private static bool IsFileLockedError(Exception ex)
    {
        return ex is UnauthorizedAccessException ||
               ex is IOException
               {
                   HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021)
               };
    }

    /// <summary>
    ///     Derives a safe file name confined to <see cref="TempFolder" /> (CORE-05).
    ///     Strips directories, URL query/fragment, and invalid chars; falls back to a GUID
    ///     name when the result is empty or would escape <see cref="TempFolder" />.
    /// </summary>
    private string GetSafeDownloadFileName(string? fileName, string downloadUrl)
    {
        if (string.IsNullOrEmpty(fileName))
            fileName = DeriveFileNameFromUrl(downloadUrl);

        // Strip any directory components (handles "../../evil.exe", "C:\evil", "a/b").
        fileName = Path.GetFileName(fileName);

        // Remove invalid file-name chars.
        var invalid = Path.GetInvalidFileNameChars();
        if (fileName.IndexOfAny(invalid) >= 0)
        {
            var builder = new System.Text.StringBuilder(fileName.Length);
            foreach (var c in fileName)
            {
                if (Array.IndexOf(invalid, c) < 0)
                    builder.Append(c);
            }

            fileName = builder.ToString();
        }

        fileName = fileName.Trim().Trim('.');
        if (string.IsNullOrEmpty(fileName))
            fileName = "download_" + Guid.NewGuid().ToString("N");

        // Containment check: never allow escape from TempFolder.
        try
        {
            var fullTemp = Path.GetFullPath(TempFolder);
            if (!fullTemp.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                fullTemp += Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(Path.Combine(fullTemp, fileName));
            if (!fullPath.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase))
                return "download_" + Guid.NewGuid().ToString("N");
        }
        catch
        {
            return "download_" + Guid.NewGuid().ToString("N");
        }

        return fileName;
    }

    private static string DeriveFileNameFromUrl(string downloadUrl)
    {
        try
        {
            // Prefer URI parsing so "?x=1" / "#frag" never end up in the file name.
            if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri))
            {
                var name = Path.GetFileName(uri.AbsolutePath);
                name = Uri.UnescapeDataString(name).Trim();
                if (!string.IsNullOrEmpty(name))
                    return name;
            }
            else
            {
                var cut = downloadUrl.Split(['?', '#'], 2)[0];
                var name = Path.GetFileName(cut).Trim();
                if (!string.IsNullOrEmpty(name))
                    return name;
            }
        }
        catch
        {
            // Fall through to GUID fallback below.
        }

        return "download_" + Guid.NewGuid().ToString("N");
    }

    /// <summary>
    ///     Gets a localized string from resources.
    /// </summary>
    /// <param name="resourceKey">The resource key.</param>
    /// <param name="defaultValue">The default value if the resource is not found.</param>
    /// <returns>The localized string or the default value.</returns>
    private string GetResourceString(string resourceKey, string defaultValue)
    {
        return _resourceProvider.GetString(resourceKey, defaultValue);
    }

    /// <summary>
    ///     Raises the DownloadProgressChanged event.
    ///     NOTE: invoked on the caller's thread. Download-path callers must go through
    ///     <see cref="RaiseProgressChangedAsync" /> so UI subscribers always run on the
    ///     dispatcher thread (CORE-09). ExtractFileAsync already marshals explicitly.
    /// </summary>
    /// <param name="e">The event arguments.</param>
    protected virtual void OnProgressChanged(DownloadProgressEventArgs e)
    {
        DownloadProgressChanged?.Invoke(this, e);
    }

    /// <summary>
    ///     Marshals a progress event to the UI dispatcher thread (CORE-09).
    ///     Progress reporting is best-effort: a dispatcher failure (e.g. shutdown)
    ///     must never fail the download itself, so it is logged and swallowed.
    /// </summary>
    private async Task RaiseProgressChangedAsync(DownloadProgressEventArgs e)
    {
        try
        {
            await _dispatcherService.InvokeAsync(() => OnProgressChanged(e));
        }
        catch (Exception ex)
        {
            _logger.Debug($"[DownloadManager] Progress dispatch failed: {ex.Message}");
        }
    }
}