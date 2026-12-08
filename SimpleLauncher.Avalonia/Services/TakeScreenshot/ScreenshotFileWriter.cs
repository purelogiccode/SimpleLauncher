using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Diagnostics;

namespace SimpleLauncher.Avalonia.Services.TakeScreenshot;

/// <summary>
///     Result of writing a captured screenshot to disk.
/// </summary>
/// <param name="Path">The absolute path the PNG was written to, or <c>null</c> when every attempt failed.</param>
/// <param name="Error">The exception that prevented the primary (application folder) write, if any.</param>
/// <param name="UsedFallback">Whether the file was written to the per-user data folder instead of the application folder.</param>
internal sealed record ScreenshotSaveResult(string? Path, Exception? Error, bool UsedFallback);

/// <summary>
///     Writes captured PNG screenshots. The application folder is preferred so portable installs
///     keep the images next to the executable, but read-only installs, restrictive ACLs or a full
///     disk made <c>Image.Save(path)</c> fail with the opaque GDI+ "A generic error occurred"
///     (bug #70990). Screenshots are therefore encoded in memory and written with
///     <c>File.WriteAllBytes</c>, falling back to the per-user data folder when the
///     application folder is not writable.
/// </summary>
internal static class ScreenshotFileWriter
{
    private const string FolderName = "screenshot";

    /// <summary>
    ///     Saves the PNG bytes next to the application, falling back to the per-user data folder.
    /// </summary>
    /// <param name="pngBytes">The encoded PNG image.</param>
    /// <param name="fileName">The file name to create inside the screenshot folder.</param>
    /// <returns>The save result; <see cref="ScreenshotSaveResult.Path" /> is <c>null</c> when nothing could be written.</returns>
    public static ScreenshotSaveResult Save(byte[] pngBytes, string fileName)
    {
        var primaryDirectory = Path.Combine(PathHelper.BaseFolder, FolderName);
        if (TryWrite(pngBytes, primaryDirectory, fileName, out var primaryError))
            return new ScreenshotSaveResult(Path.Combine(primaryDirectory, fileName), null, false);

        var fallbackDirectory = Path.Combine(AppDataPaths.SimpleLauncherDataFolder, FolderName);
        if (!string.Equals(primaryDirectory, fallbackDirectory, StringComparison.OrdinalIgnoreCase) &&
            TryWrite(pngBytes, fallbackDirectory, fileName, out _))
            return new ScreenshotSaveResult(Path.Combine(fallbackDirectory, fileName), primaryError, true);

        return new ScreenshotSaveResult(null, primaryError, false);
    }

    /// <summary>
    ///     Writes the PNG bytes into the given directory, creating it when needed.
    /// </summary>
    /// <param name="pngBytes">The encoded PNG image.</param>
    /// <param name="directory">The target directory.</param>
    /// <param name="fileName">The file name to create inside the directory.</param>
    /// <param name="error">The exception that prevented the write, or <c>null</c> on success.</param>
    /// <returns><c>true</c> when the file was written.</returns>
    public static bool TryWrite(byte[] pngBytes, string directory, string fileName, out Exception? error)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, fileName), pngBytes);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = ex;
            return false;
        }
    }
}
