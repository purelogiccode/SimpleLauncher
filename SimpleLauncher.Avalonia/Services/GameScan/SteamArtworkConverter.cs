#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SimpleLauncher.Core.Services.FileSystem;
#endif

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Windows-only image conversions for Steam cached JPG artwork and Source mod icons.
///     Other target frameworks expose the same methods as safe no-ops.
/// </summary>
internal static class SteamArtworkConverter
{
    /// <summary>
    ///     Converts a Source mod's <c>game.ico</c> into the PNG artwork path.
    /// </summary>
    /// <returns>True when the icon was converted and saved.</returns>
    public static bool TryWriteSourceModIcon(string modDir, string windowsImagesPath,
        string sanitizedGameName, string destArtworkPath)
    {
#if WINDOWS
        var modIcon = Path.Combine(modDir, "game.ico");
        if (!File.Exists(modIcon)) return false;

        try
        {
            using var icon = new Icon(modIcon, 256, 256);
            using var bmp = icon.ToBitmap();
            var tempIconPath = Path.Combine(windowsImagesPath,
                $".{sanitizedGameName}.{Guid.NewGuid():N}.tmp");
            try
            {
                bmp.Save(tempIconPath, ImageFormat.Png);
                AtomicFileWriter.Replace(tempIconPath, destArtworkPath);
                return true;
            }
            finally
            {
                AtomicFileWriter.TryDelete(tempIconPath);
            }
        }
        catch
        {
            // Fallback to the generic image lookup.
            return false;
        }
#else
        _ = modDir;
        _ = windowsImagesPath;
        _ = sanitizedGameName;
        _ = destArtworkPath;
        return false;
#endif
    }

    /// <summary>
    ///     Converts the first available Steam library-cache JPG into a PNG artwork file.
    /// </summary>
    /// <returns>True when an image was converted and saved.</returns>
    public static bool TryConvertCachedArtwork(string steamPath, string appId, string sanitizedGameName,
        string destArtworkPath, ILogger logErrors)
    {
#if WINDOWS
        var cachePath = Path.Combine(steamPath, "appcache", "librarycache");
        if (!Directory.Exists(cachePath)) return false;

        string[] searchPatterns =
        [
            $"{appId}_library_600x900.jpg",
            $"{appId}_header.jpg",
            $"{appId}_library_hero.jpg"
        ];

        foreach (var pattern in searchPatterns)
        {
            var sourcePath = Path.Combine(cachePath, pattern);
            if (!File.Exists(sourcePath)) continue;

            try
            {
                // Convert JPG to PNG through a temp file: the destination can be held
                // open by antivirus or an overlapping scan (bugs 70960-70964).
                using var image = Image.FromFile(sourcePath);
                var destDirectory = Path.GetDirectoryName(destArtworkPath);
                if (string.IsNullOrEmpty(destDirectory)) destDirectory = Directory.GetCurrentDirectory();
                var tempArtworkPath = Path.Combine(destDirectory,
                    $".{sanitizedGameName}.{Guid.NewGuid():N}.tmp");
                try
                {
                    image.Save(tempArtworkPath, ImageFormat.Png);
                    AtomicFileWriter.Replace(tempArtworkPath, destArtworkPath);
                }
                finally
                {
                    AtomicFileWriter.TryDelete(tempArtworkPath);
                }

                return true;
            }
            catch (DirectoryNotFoundException ex)
            {
                // Expected condition: images directory doesn't exist (e.g. app in protected location).
                // Log at Information level so the bug report API does not pick it up.
                logErrors.Information(ex,
                    "Cannot save Steam artwork: images directory does not exist. Game: {SanitizedGameName}",
                    sanitizedGameName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
            {
                // Expected condition: GDI+ or the file system refused a locked/protected target.
                logErrors.Information(ex,
                    $"Cannot save Steam artwork for {sanitizedGameName} (Source: {sourcePath})");
            }
            catch (Exception ex)
            {
                logErrors.Error(ex,
                    $"Error converting Steam artwork from JPG to PNG for {sanitizedGameName} (Source: {sourcePath})");
            }
        }

        return false;
#else
        _ = steamPath;
        _ = appId;
        _ = sanitizedGameName;
        _ = destArtworkPath;
        _ = logErrors;
        return false;
#endif
    }
}
