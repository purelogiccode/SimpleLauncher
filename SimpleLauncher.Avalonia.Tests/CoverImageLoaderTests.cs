using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the off-thread cover loader: missing files, cache identity, cancellation and
///     cache clearing must stay predictable for the virtualized grid.
/// </summary>
public sealed class CoverImageLoaderTests : IDisposable
{
    // 1x1 transparent PNG.
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private readonly string _folder = Path.Combine(Path.GetTempPath(),
        "sl_coverloader_" + Guid.NewGuid().ToString("N"));

    public CoverImageLoaderTests()
    {
        Directory.CreateDirectory(_folder);
        HeadlessAvalonia.EnsureInitialized();
    }

    public void Dispose()
    {
        CoverImageLoader.ClearCache();
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public async Task LoadAsync_MissingFile_ReturnsNull()
    {
        var result = await CoverImageLoader.LoadAsync(Path.Combine(_folder, "missing.png"));

        Assert.Null(result);
    }

    [Fact]
    public async Task LoadAsync_ExistingFile_ReturnsBitmapAndCachesIt()
    {
        var path = Path.Combine(_folder, "cover.png");
        await File.WriteAllBytesAsync(path, TinyPng);

        var first = await CoverImageLoader.LoadAsync(path);
        Assert.NotNull(first);

        var second = await CoverImageLoader.LoadAsync(path);
        Assert.Same(first, second);
        Assert.Same(first, CoverImageLoader.GetCached(path));
    }

    [Fact]
    public async Task LoadAsync_AlreadyCancelled_ReturnsNull()
    {
        var path = Path.Combine(_folder, "cover.png");
        await File.WriteAllBytesAsync(path, TinyPng);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await CoverImageLoader.LoadAsync(path, cts.Token);

        Assert.Null(result);
    }

    [Fact]
    public void GetCached_NullOrEmpty_ReturnsNull()
    {
        Assert.Null(CoverImageLoader.GetCached(null));
        Assert.Null(CoverImageLoader.GetCached(""));
    }

    [Fact]
    public void ClearCache_DoesNotThrow()
    {
        CoverImageLoader.ClearCache();
    }
}
