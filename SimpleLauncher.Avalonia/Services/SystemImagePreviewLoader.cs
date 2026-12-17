using Avalonia.Media.Imaging;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Loads the bitmap shown in the Edit System window's image preview.
/// </summary>
internal static class SystemImagePreviewLoader
{
    private const int PreviewWidth = 300;

    /// <summary>
    ///     Decodes <paramref name="imagePath" /> into a preview bitmap. A missing, corrupt,
    ///     unreadable or locked image file is an expected user-asset condition: it is logged at
    ///     Information (never as a bug) and returns <c>null</c> so the caller can fall back to
    ///     the bundled default image (bugs 71143-71152).
    /// </summary>
    /// <param name="imagePath">The full path of the system image file.</param>
    /// <param name="logger">The logger used for diagnostics.</param>
    /// <returns>The decoded bitmap, or <c>null</c> when the image cannot be loaded.</returns>
    internal static Bitmap? TryLoad(string imagePath, ILogger logger)
    {
        return TryLoad(imagePath, logger, static stream => Bitmap.DecodeToWidth(stream, PreviewWidth));
    }

    /// <summary>
    ///     Test seam: decodes <paramref name="imagePath" /> with the supplied decoder so the
    ///     corrupt-image error path can be exercised without a real Skia render platform.
    /// </summary>
    internal static Bitmap? TryLoad(string imagePath, ILogger logger, Func<Stream, Bitmap> decode)
    {
        try
        {
            using var stream = File.OpenRead(imagePath);
            return decode(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                       or NotSupportedException)
        {
            // Avalonia raises ArgumentException ("Unable to load bitmap from provided data")
            // for a corrupt/empty/half-written image file (e.g. an interrupted image pack).
            logger.Information(ex,
                "Could not load system image preview from {ImagePath}: the image file is invalid, locked or unreadable. Falling back to the default image",
                imagePath);
            return null;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Error loading system image preview: {ImagePath}", imagePath);
            return null;
        }
    }
}
