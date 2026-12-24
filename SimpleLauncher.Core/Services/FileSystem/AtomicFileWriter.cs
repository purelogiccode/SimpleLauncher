using System.Text;

namespace SimpleLauncher.Core.Services.FileSystem;

/// <summary>
///     Writes durable and launch files (shortcuts, scripts, emulator configuration injections,
///     extracted icons) atomically: the content goes to a unique temporary file next to the target
///     and is then moved over it with retries. Real-time antivirus, cloud sync, emulators and
///     overlapping scans can hold newly created or existing files open for a few milliseconds; a
///     direct <see cref="File.WriteAllText(string,string)" /> fails with "the file is being used by
///     another process" in that window (bugs 70960-70964).
/// </summary>
internal static class AtomicFileWriter
{
    private const int ReplaceAttempts = 5;

    /// <summary>
    ///     Writes <paramref name="content" /> to <paramref name="path" /> through a temporary file.
    /// </summary>
    /// <param name="path">The final file path.</param>
    /// <param name="content">The complete file content.</param>
    /// <param name="encoding">Optional text encoding; UTF-8 without BOM by default.</param>
    public static void WriteAllText(string path, string content, Encoding? encoding = null)
    {
        var tempPath = CreateTemporaryPath(path);
        try
        {
            File.WriteAllText(tempPath, content, encoding ?? new UTF8Encoding(false));
            Replace(tempPath, path);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    ///     Writes lines to <paramref name="path" /> through a temporary file.
    /// </summary>
    /// <param name="path">The final file path.</param>
    /// <param name="lines">The lines to write.</param>
    /// <param name="encoding">Optional text encoding; UTF-8 without BOM by default.</param>
    public static void WriteAllLines(string path, IEnumerable<string> lines, Encoding? encoding = null)
    {
        var tempPath = CreateTemporaryPath(path);
        try
        {
            File.WriteAllLines(tempPath, lines, encoding ?? new UTF8Encoding(false));
            Replace(tempPath, path);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    ///     Writes <paramref name="content" /> to <paramref name="path" /> through a temporary file.
    /// </summary>
    /// <param name="path">The final file path.</param>
    /// <param name="content">The complete file content.</param>
    public static async Task WriteAllTextAsync(string path, string content)
    {
        var tempPath = CreateTemporaryPath(path);
        try
        {
            await File.WriteAllTextAsync(tempPath, content).ConfigureAwait(false);
            Replace(tempPath, path);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static string CreateTemporaryPath(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory)) directory = Directory.GetCurrentDirectory();
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
    }

    /// <summary>
    ///     Writes binary content to <paramref name="path" /> through a temporary file.
    /// </summary>
    /// <param name="path">The final file path.</param>
    /// <param name="content">The complete file content.</param>
    public static void WriteAllBytes(string path, ReadOnlyMemory<byte> content)
    {
        var tempPath = CreateTemporaryPath(path);
        try
        {
            File.WriteAllBytes(tempPath, content.ToArray());
            Replace(tempPath, path);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    ///     Writes binary content to <paramref name="path" /> through a temporary file.
    /// </summary>
    /// <param name="path">The final file path.</param>
    /// <param name="content">The complete file content.</param>
    public static async Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> content)
    {
        var tempPath = CreateTemporaryPath(path);
        try
        {
            await File.WriteAllBytesAsync(tempPath, content).ConfigureAwait(false);
            Replace(tempPath, path);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    ///     Moves <paramref name="source" /> over <paramref name="destination" />, retrying while
    ///     another process still holds the destination open.
    /// </summary>
    /// <param name="source">The fully written temporary file.</param>
    /// <param name="destination">The final file path.</param>
    public static void Replace(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, true);
                return;
            }
            catch (Exception ex) when (attempt < ReplaceAttempts &&
                                       ex is IOException or UnauthorizedAccessException)
            {
                // Scanners indexing the new file, antivirus and the app's own folder watcher
                // hold it only briefly; exponential backoff keeps a real failure bounded.
                Thread.Sleep(50 * attempt);
            }
        }
    }

    /// <summary>Deletes a leftover temporary file, ignoring locks.</summary>
    /// <param name="path">The temporary file path.</param>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stray .tmp file is harmless; never fail the scan because of it.
        }
    }
}
