using SimpleLauncher.Avalonia.Services.WindowBounds;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="WindowBoundsStore" />: atomic round-tripping, missing/corrupt
///     files returning null, and cleanup of temporary files.
/// </summary>
public sealed class WindowBoundsStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "sl-bounds-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void SaveThenLoad_RoundTripsWindowBounds()
    {
        var path = Path.Combine(_root, "nested", "window_bounds_avalonia.json");
        var store = new WindowBoundsStore(path, TestDependencies.Logger().Object);
        var saved = new WindowBoundsData
        {
            Left = 120,
            Top = 80,
            Width = 1280,
            Height = 720,
            State = "Maximized"
        };

        store.Save(saved);
        var loaded = store.Load();

        Assert.NotNull(loaded);
        Assert.Equal(120, loaded.Left);
        Assert.Equal(80, loaded.Top);
        Assert.Equal(1280, loaded.Width);
        Assert.Equal(720, loaded.Height);
        Assert.Equal("Maximized", loaded.State);
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsNull()
    {
        var store = new WindowBoundsStore(Path.Combine(_root, "missing.json"));

        Assert.Null(store.Load());
    }

    [Fact]
    public void Load_CorruptFile_ReturnsNullWithoutThrowing()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "window_bounds_avalonia.json");
        File.WriteAllText(path, "{not valid json");
        var store = new WindowBoundsStore(path, TestDependencies.Logger().Object);

        Assert.Null(store.Load());
    }

    [Fact]
    public void Save_OverwritesPreviousContentAtomically()
    {
        var path = Path.Combine(_root, "window_bounds_avalonia.json");
        var store = new WindowBoundsStore(path);
        store.Save(new WindowBoundsData { State = "Normal", Width = 800 });
        store.Save(new WindowBoundsData { State = "Normal", Width = 1024 });

        var loaded = store.Load();

        Assert.NotNull(loaded);
        Assert.Equal(1024, loaded.Width);
        Assert.Empty(Directory.EnumerateFiles(_root, "*.tmp"));
    }
}
