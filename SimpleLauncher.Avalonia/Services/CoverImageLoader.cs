using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Loads local cover images as <see cref="Bitmap" /> on background threads with a bounded,
///     byte-budgeted LRU cache and an in-flight de-duplication table.
///     The UI thread only ever performs cache lookups and assigns the finished bitmap.
/// </summary>
internal static class CoverImageLoader
{
    /// <summary>The width covers are decoded to. Covers are displayed between 50 and 800 px wide.</summary>
    internal const int DecodeWidth = 320;

    private const long MaxCacheBytes = 128L * 1024 * 1024;
    private const int MaxCacheEntries = 400;
    private const int WeakCachePruneThreshold = 4096;
    private const int MaxParallelDecodes = 3;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    // Allows an image evicted from the strong LRU to be reused while a live view still holds it.
    private static readonly ConcurrentDictionary<string, WeakReference<Bitmap>> WeakCache =
        new(PathComparer);

    // One decode per path, shared by every control that requests it simultaneously (scrolling and
    // page changes can bind the same cover more than once).
    private static readonly ConcurrentDictionary<string, Lazy<Task<Bitmap?>>> InFlight =
        new(PathComparer);

    private static readonly LinkedList<CacheEntry> LruList = new();

    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> LruIndex =
        new(PathComparer);

    private static readonly Lock LruLock = new();
    private static readonly SemaphoreSlim DecodeGate = new(MaxParallelDecodes, MaxParallelDecodes);
    private static long _cachedBytes;

    // Invalidated whenever the caches are cleared. A decode that started against an older
    // generation must not repopulate the cache after a cover was replaced on disk.
    private static readonly OperationGeneration CacheGeneration = new();

    /// <summary>
    ///     Gets a cached cover without touching the disk. Returns null when the cover has not
    ///     been decoded yet (or was evicted and collected).
    /// </summary>
    /// <param name="path">The cover file path.</param>
    /// <returns>The cached bitmap, or null.</returns>
    public static Bitmap? GetCached(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        // Weak-cache lookup/promotion happens inside LruLock so ClearCache (which clears
        // both tiers under the same lock) cannot interleave and let an old-generation
        // bitmap re-enter the strong cache after a cover was replaced.
        lock (LruLock)
        {
            if (LruIndex.TryGetValue(path, out var node))
            {
                // Touch on every hit (the old converter only touched on strong-cache misses,
                // which made its LRU behave like FIFO).
                LruList.Remove(node);
                LruList.AddFirst(node);
                return node.Value.Bitmap;
            }

            if (!WeakCache.TryGetValue(path, out var weak) || !weak.TryGetTarget(out var bitmap))
                return null;

            // Still alive (a live view holds it): promote it back into the bounded strong cache.
            AddToLruLocked(path, bitmap, EstimateBytes(bitmap));
            return bitmap;
        }
    }

    /// <summary>
    ///     Loads a cover asynchronously, sharing one decode between concurrent callers.
    ///     Cancellation only abandons the wait: the decode may still finish and populate the cache.
    /// </summary>
    /// <param name="path">The cover file path.</param>
    /// <param name="cancellationToken">Token used to stop waiting for the result.</param>
    /// <returns>The decoded bitmap, or null when the file is missing/unreadable or the wait was cancelled.</returns>
    public static async Task<Bitmap?> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (cancellationToken.IsCancellationRequested) return null;

        var cached = GetCached(path);
        if (cached is not null) return cached;

        Lazy<Task<Bitmap?>> lazy;
        while (true)
        {
            var generation = CacheGeneration.Current;
            lazy = InFlight.GetOrAdd(path,
                p => new Lazy<Task<Bitmap?>>(
                    () => Task.Run(() => DecodeAsync(p, generation)),
                    LazyThreadSafetyMode.ExecutionAndPublication));

            // A cache clear between the read and the registration invalidates this lazy;
            // forget it and register against the new generation.
            if (CacheGeneration.IsCurrent(generation)) break;
            InFlight.TryRemove(new KeyValuePair<string, Lazy<Task<Bitmap?>>>(path, lazy));
        }

        // Remove the shared entry once the decode completes, so a failed decode is not cached
        // forever and a later request retries it. Remove only THIS lazy instance: a newer
        // request may already have registered a replacement, which must not be evicted by
        // the older task's continuation.
        var inFlightKey = new KeyValuePair<string, Lazy<Task<Bitmap?>>>(path, lazy);
        _ = lazy.Value.ContinueWith(completedTask =>
            {
                _ = completedTask;
                InFlight.TryRemove(inFlightKey);
            }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        try
        {
            return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // A faulted Lazy would otherwise poison this path for the rest of the process
            // and surface as an unobserved task exception.
            Log.Debug(ex, "Cover image load failed for {Path}", path);
            InFlight.TryRemove(inFlightKey);
            return null;
        }
    }

    /// <summary>
    ///     Clears both cache tiers. Live views keep their bitmaps until the GC collects them
    ///     (disposing them here would crash controls that still render them).
    /// </summary>
    public static void ClearCache()
    {
        lock (LruLock)
        {
            CacheGeneration.Invalidate();
            LruList.Clear();
            LruIndex.Clear();
            _cachedBytes = 0;
            // Clear the weak tier under the same lock: GetCached promotes from it inside
            // this lock, so a stale bitmap can never be re-inserted after the clear.
            WeakCache.Clear();
        }

        // Forget in-flight decodes too: they belong to the old generation and must not be
        // handed to controls that are about to bind the replaced cover.
        InFlight.Clear();
    }

    private static async Task<Bitmap?> DecodeAsync(string path, long generation)
    {
        await DecodeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(path)) return null;

            // Share read/write/delete so a file being replaced by the catalog downloader does
            // not fail with a sharing violation and does not block the writer.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);

            var bitmap = Bitmap.DecodeToWidth(stream, DecodeWidth, BitmapInterpolationMode.MediumQuality);

            // The cover may have been replaced while this decode was running. The generation
            // check is repeated inside AddToLru under the cache lock; returning null keeps
            // the stale bitmap out of both the cache and the refreshed view.
            if (!CacheGeneration.IsCurrent(generation)) return null;
            if (!AddToLru(path, bitmap, generation)) return null;

            return bitmap;
        }
        catch (Exception ex)
        {
            // A corrupt/missing cover is an expected user condition, not a bug report.
            Log.Debug(ex, "Failed to decode cover image {Path}", path);
            return null;
        }
        finally
        {
            DecodeGate.Release();
        }
    }

    private static bool AddToLru(string path, Bitmap bitmap, long generation)
    {
        var bytes = EstimateBytes(bitmap);
        lock (LruLock)
        {
            // Validate the generation inside the lock so a concurrent ClearCache cannot
            // interleave between the check and the insert.
            if (!CacheGeneration.IsCurrent(generation)) return false;

            AddToLruLocked(path, bitmap, bytes);
            WeakCache[path] = new WeakReference<Bitmap>(bitmap);
        }

        PruneWeakCacheIfNeeded();
        return true;
    }

    private static void AddToLruLocked(string path, Bitmap bitmap, long bytes)
    {
        if (LruIndex.TryGetValue(path, out var existing))
        {
            if (ReferenceEquals(existing.Value.Bitmap, bitmap))
            {
                LruList.Remove(existing);
                LruList.AddFirst(existing);
                return;
            }

            RemoveNodeLocked(existing);
        }

        var node = LruList.AddFirst(new CacheEntry(path, bitmap, bytes));
        LruIndex[path] = node;
        _cachedBytes += bytes;

        while ((_cachedBytes > MaxCacheBytes || LruList.Count > MaxCacheEntries) && LruList.Count > 0)
            RemoveNodeLocked(LruList.Last!);
    }

    private static void RemoveNodeLocked(LinkedListNode<CacheEntry> node)
    {
        LruList.Remove(node);
        LruIndex.Remove(node.Value.Path);
        _cachedBytes -= node.Value.Bytes;
        if (_cachedBytes < 0) _cachedBytes = 0;

        // The bitmap is intentionally not disposed: it may still be the Source of a live
        // view. The weak cache entry keeps it reusable until the GC reclaims it.
    }

    private static long EstimateBytes(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        return Math.Max(1L, (long)size.Width * size.Height * 4L);
    }

    private static void PruneWeakCacheIfNeeded()
    {
        if (WeakCache.Count < WeakCachePruneThreshold) return;

        foreach (var entry in WeakCache)
        {
            if (!entry.Value.TryGetTarget(out _))
                WeakCache.TryRemove(entry.Key, out _);
        }
    }

    private sealed record CacheEntry(string Path, Bitmap Bitmap, long Bytes);
}
