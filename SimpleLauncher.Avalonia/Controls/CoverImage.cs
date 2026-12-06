using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Controls;

/// <summary>
///     An <see cref="Image" /> that loads a local cover file asynchronously. Cache hits are applied
///     synchronously; misses are decoded on the thread pool and applied only if the control is still
///     attached and still bound to the same path (virtualized lists recycle containers constantly).
/// </summary>
internal sealed class CoverImage : Image
{
    /// <summary>
    ///     Defines the <see cref="SourcePath" /> property.
    /// </summary>
    public static readonly StyledProperty<string?> SourcePathProperty =
        AvaloniaProperty.Register<CoverImage, string?>(nameof(SourcePath));

    private CancellationTokenSource? _loadCts;
    private string? _appliedPath;
    private bool _attached;

    static CoverImage()
    {
        SourcePathProperty.Changed.AddClassHandler<CoverImage>(static (image, e) => image.OnSourcePathChanged(e));
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CoverImage" /> class.
    /// </summary>
    public CoverImage()
    {
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            StartLoadIfNeeded();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            CancelPendingLoad();
        };
    }

    /// <summary>
    ///     Gets or sets the local cover file path to load.
    /// </summary>
    public string? SourcePath
    {
        get => GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    private void OnSourcePathChanged(AvaloniaPropertyChangedEventArgs e)
    {
        var path = e.GetNewValue<string?>();

        CancelPendingLoad();
        _appliedPath = null;

        // Clear the previous cover immediately: a recycled card must never show the art of the
        // game that occupied the container before it.
        Source = null;

        if (_attached && !string.IsNullOrWhiteSpace(path)) StartLoad(path);
    }

    private void StartLoadIfNeeded()
    {
        var path = SourcePath;
        if (string.IsNullOrWhiteSpace(path)) return;

        if (Source is not null && string.Equals(_appliedPath, path, StringComparison.Ordinal))
        {
            // A reload may have invalidated the decoded cache because the cover file was
            // replaced under the same path (screenshot/manual replacement). Keep the
            // bitmap only while it is still the cached instance.
            if (ReferenceEquals(CoverImageLoader.GetCached(path), Source)) return;
        }

        StartLoad(path);
    }

    private void StartLoad(string path)
    {
        var cached = CoverImageLoader.GetCached(path);
        if (cached is not null)
        {
            SetSource(path, cached);
            return;
        }

        // A decode for this control is already running; reattaching must not start a second one.
        if (_loadCts is not null) return;

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        _ = LoadAsync(path, cts);
    }

    private async Task LoadAsync(string path, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            var bitmap = await CoverImageLoader.LoadAsync(path, token).ConfigureAwait(false);
            if (bitmap is null || token.IsCancellationRequested) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested &&
                    _attached &&
                    string.Equals(SourcePath, path, StringComparison.Ordinal))
                {
                    SetSource(path, bitmap);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by another path or detached; expected while scrolling.
        }
        catch (InvalidOperationException)
        {
            // Dispatcher shut down mid-load; nothing left to update.
        }
        catch (Exception ex)
        {
            // Never let a background cover decode escape as an unobserved task exception.
            Log.Debug(ex, "Cover image load failed for {Path}", path);
        }
        finally
        {
            // The control may outlive many scroll cycles: release the completed source so a
            // later reattach can retry and virtualized cards do not accumulate CTS objects.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _loadCts, null, cts), cts))
                cts.Dispose();
        }
    }

    private void SetSource(string path, Bitmap bitmap)
    {
        _appliedPath = path;
        Source = bitmap;
    }

    private void CancelPendingLoad()
    {
        var cts = Interlocked.Exchange(ref _loadCts, null);
        if (cts is null) return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException ex)
        {
            Log.Debug(ex, "Cover image loader was already disposed; continuing shutdown");
        }

        cts.Dispose();
    }
}
