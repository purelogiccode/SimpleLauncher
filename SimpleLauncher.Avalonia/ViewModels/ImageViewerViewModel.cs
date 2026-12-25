using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     ViewModel for the ImageViewerWindow.
/// </summary>
internal class ImageViewerViewModel : ObservableObject
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly CancellationTokenSource _loadCts = new();
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="ImageViewerViewModel" />.</summary>
    /// <param name="logErrors">The logger instance.</param>
    /// <param name="messageBox">The message box service for error notifications.</param>
    public ImageViewerViewModel(ILogger logErrors, IUserDialogService messageBox)
    {
        _logger = logErrors;
        _messageBox = messageBox;
    }

    /// <summary>
    ///     Gets or sets the image source to display.
    /// </summary>
    public Bitmap? ImageSource
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    ///     Loads an image from a file path.
    /// </summary>
    /// <param name="imagePath">The path to the image file.</param>
    public async Task LoadImageFromPathAsync(string? imagePath)
    {
        if (_disposed) return;

        // Explicit guard: a null path is "no image", not an exception-driven dialog (AV-01).
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            ReplaceImageSource(null);
            return;
        }

        try
        {
            // Decode straight from the file stream: no intermediate byte[] doubling memory (AV-01).
            // Allow the file to be replaced/read concurrently by the cover cache or antivirus.
            await using var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 8192, useAsync: true);
            _loadCts.Token.ThrowIfCancellationRequested();
            var bitmap = Bitmap.DecodeToWidth(fs, 1200);
            if (_disposed || _loadCts.IsCancellationRequested)
            {
                bitmap.Dispose();
                return;
            }

            ReplaceImageSource(bitmap);
        }
        catch (OperationCanceledException) when (_loadCts.IsCancellationRequested)
        {
            // Window closed while loading: do not touch the disposed view or show an error.
        }
        catch (Exception ex)
        {
            if (_disposed) return;

            // Notify developer
            const string contextMessage = "Failed to load the image in the Image Viewer window.";
            _logger.Error(ex, contextMessage);

            // Notify user
            await ShowLoadErrorAsync();

            ReplaceImageSource(null);
        }
    }

    /// <summary>
    ///     Loads an image from a URI (local or web).
    /// </summary>
    /// <param name="imageUri">The URI of the image.</param>
    public async Task LoadImageFromUriAsync(Uri? imageUri)
    {
        if (_disposed) return;

        if (imageUri is null || !UrlHelper.IsHttpUrl(imageUri.AbsoluteUri))
        {
            ReplaceImageSource(null);
            return;
        }

        try
        {
            // Download a private copy: loader-cached bitmaps are shared with other views
            // and must never be disposed by ReplaceImageSource (AV-05).
            var imageData = await HttpClient.GetByteArrayAsync(imageUri, _loadCts.Token);
            if (_disposed || _loadCts.IsCancellationRequested) return;
            using var ms = new MemoryStream(imageData);
            var bitmap = Bitmap.DecodeToWidth(ms, 1200);
            if (_disposed || _loadCts.IsCancellationRequested)
            {
                bitmap.Dispose();
                return;
            }

            ReplaceImageSource(bitmap);
        }
        catch (OperationCanceledException) when (_loadCts.IsCancellationRequested)
        {
            // Window closed while downloading: quietly discard the late result.
        }
        catch (Exception ex)
        {
            if (_disposed) return;

            _logger.Error(ex, $"Failed to load image from URI in ImageViewerWindow: {imageUri}");
            ReplaceImageSource(null);
        }
    }

    /// <summary>
    ///     Clears the bound image, disposing the previous bitmap and cancelling any in-flight load.
    /// </summary>
    public void ClearImage()
    {
        _disposed = true;
        _loadCts.Cancel();
        ReplaceImageSource(null);
    }

    /// <summary>
    ///     Swaps the bound bitmap, disposing the previous one so native memory is never
    ///     leaked across loads (AV-01). Late results after closing are disposed immediately.
    /// </summary>
    private void ReplaceImageSource(Bitmap? bitmap)
    {
        if (_disposed && bitmap is not null)
        {
            bitmap.Dispose();
            return;
        }

        var old = ImageSource;
        ImageSource = bitmap;
        try
        {
            old?.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed (e.g. by window teardown racing a load); nothing to do.
        }
    }

    /// <summary>
    ///     Shows the load-error dialog without ever faulting the caller's task, so
    ///     fire-and-forget callers cannot produce unobserved exceptions.
    /// </summary>
    private async Task ShowLoadErrorAsync()
    {
        try
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("FailedtoloadtheimageintheImage", "Error", additionalMessageKeys: ["Theimagemaybecorruptedorinaccessible", "Theerrorwasreportedtothedeveloper"]));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to show the image viewer error dialog");
        }
    }
}
