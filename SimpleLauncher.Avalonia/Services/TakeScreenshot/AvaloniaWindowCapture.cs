// ReSharper disable once RedundantUsingDirective

using System.Drawing;
// ReSharper disable once RedundantUsingDirective
using System.Drawing.Imaging;
// ReSharper disable once RedundantUsingDirective
using ILogger = Serilog.ILogger;

#if WINDOWS
namespace SimpleLauncher.Avalonia.Services.TakeScreenshot;

/// <summary>
///     Captures a region of the screen into a PNG file (Windows-only).
///     Mirrors the capture pattern used by <see cref="AvaloniaActiveWindowScreenshotService" />.
/// </summary>
internal static class AvaloniaWindowCapture
{
    /// <summary>
    ///     Captures the given screen rectangle and saves it as a PNG file. The image is
    ///     encoded in memory and written with <see cref="ScreenshotFileWriter.TryWrite" />
    ///     instead of <c>Image.Save(path)</c>, which reported filesystem failures as an opaque
    ///     GDI+ "generic error" (bug #70990).
    /// </summary>
    /// <param name="left">Left coordinate of the rectangle in screen pixels.</param>
    /// <param name="top">Top coordinate of the rectangle in screen pixels.</param>
    /// <param name="width">Width of the rectangle in pixels.</param>
    /// <param name="height">Height of the rectangle in pixels.</param>
    /// <param name="screenshotPath">Destination PNG file path.</param>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <returns><c>true</c> when the PNG was written; <c>false</c> otherwise.</returns>
    public static bool CaptureRectangleToPng(int left, int top, int width, int height, string screenshotPath,
        ILogger logger)
    {
        byte[] pngBytes;
        using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                new Point(left, top),
                Point.Empty,
                new Size(width, height));

            using var buffer = new MemoryStream();
            bitmap.Save(buffer, ImageFormat.Png);
            pngBytes = buffer.ToArray();
        }

        var directory = Path.GetDirectoryName(screenshotPath) ?? "";
        var fileName = Path.GetFileName(screenshotPath);
        if (!ScreenshotFileWriter.TryWrite(pngBytes, directory, fileName, out var error))
        {
            // Missing permissions/full disk are user-environment conditions, not app bugs.
            logger.Information(error,
                "[AvaloniaWindowCapture] Could not save the screenshot to '{ScreenshotPath}'",
                screenshotPath);
            return false;
        }

        logger.Debug("[AvaloniaWindowCapture] Screenshot saved: {Path}", screenshotPath);
        return true;
    }
}
#endif
