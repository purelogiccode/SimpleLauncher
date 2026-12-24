using SimpleLauncher.Core.Services.FileSystem;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="AtomicFileWriter" /> - the temp-file + move writer that keeps store
///     shortcuts and extracted icons intact while antivirus, cloud sync or overlapping scans
///     briefly hold the target open (bugs 70960-70964).
/// </summary>
public class AtomicFileWriterTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-atomic-writer-" + Guid.NewGuid().ToString("N"));

    public AtomicFileWriterTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     Verifies that a second write replaces the file completely and leaves no temp files.
    /// </summary>
    [Fact]
    public async Task WriteAllTextAsync_OverwritesAndLeavesNoTemporaryFiles()
    {
        var path = Path.Combine(_tempRoot, "Game.url");

        await AtomicFileWriter.WriteAllTextAsync(path, "first content");
        await AtomicFileWriter.WriteAllTextAsync(path, "second");

        Assert.Equal("second", await File.ReadAllTextAsync(path));
        Assert.Equal([path], Directory.GetFiles(_tempRoot));
    }

    /// <summary>
    ///     Verifies that the writer retries while the destination is held open and succeeds once
    ///     the other handle is released.
    /// </summary>
    [Fact]
    public async Task WriteAllTextAsync_RetriesWhileDestinationIsLocked()
    {
        var path = Path.Combine(_tempRoot, "Locked.url");
        await File.WriteAllTextAsync(path, "old");

        var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var write = Task.Run(() => AtomicFileWriter.WriteAllTextAsync(path, "new"));
        await Task.Delay(120);
        handle.Dispose();

        await write.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("new", await File.ReadAllTextAsync(path));
        Assert.Equal([path], Directory.GetFiles(_tempRoot));
    }

    [Fact]
    public void WriteAllLines_OverwritesAtomicallyAndLeavesNoTemporaryFiles()
    {
        var path = Path.Combine(_tempRoot, "mame.ini");

        AtomicFileWriter.WriteAllLines(path, ["first", "line"]);
        AtomicFileWriter.WriteAllLines(path, ["replacement"]);

        var text = File.ReadAllText(path);
        Assert.Contains("replacement", text, StringComparison.Ordinal);
        Assert.DoesNotContain("first", text, StringComparison.Ordinal);
        Assert.Equal([path], Directory.GetFiles(_tempRoot));
    }

    [Fact]
    public void WriteAllBytes_OverwritesAtomicallyAndLeavesNoTemporaryFiles()
    {
        var path = Path.Combine(_tempRoot, "system.xml");
        byte[] oldBytes = [1, 2, 3];
        byte[] newBytes = [4, 5, 6, 7];

        AtomicFileWriter.WriteAllBytes(path, oldBytes);
        AtomicFileWriter.WriteAllBytes(path, newBytes);

        Assert.Equal(newBytes, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_tempRoot));
    }
}
