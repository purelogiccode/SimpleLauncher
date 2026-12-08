using SimpleLauncher.Avalonia.Services.TakeScreenshot;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     BUG-70990 regression tests: screenshots used to be written with
///     <c>Image.Save(path)</c>, which reported filesystem failures (read-only install folder,
///     ACLs, full disk) as the opaque GDI+ "A generic error occurred" exception. The writer
///     writes the encoded bytes with <c>File.WriteAllBytes</c> and reports the real
///     error instead.
/// </summary>
public sealed class ScreenshotFileWriterTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-screenshot-" + Guid.NewGuid().ToString("N"));

    /// <summary>Creates the per-test temporary folder.</summary>
    public ScreenshotFileWriterTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    /// <summary>Removes the per-test temporary folder.</summary>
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
    }

    /// <summary>
    ///     Verifies that a missing screenshot folder is created and the PNG bytes are written.
    /// </summary>
    [Fact]
    public void TryWrite_CreatesDirectoryAndWritesBytes()
    {
        var directory = Path.Combine(_tempRoot, "nested", "screenshot");
        byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47];

        var written = ScreenshotFileWriter.TryWrite(pngBytes, directory, "shot.png", out var error);

        Assert.True(written);
        Assert.Null(error);
        Assert.Equal(pngBytes, File.ReadAllBytes(Path.Combine(directory, "shot.png")));
    }

    /// <summary>
    ///     Verifies that an unwritable target reports the real exception instead of throwing.
    /// </summary>
    [Fact]
    public void TryWrite_WhenTargetPathIsAFile_ReturnsFalseWithError()
    {
        // A file where the directory should be makes both CreateDirectory and the write fail.
        var blockedDirectory = Path.Combine(_tempRoot, "blocked");
        File.WriteAllText(blockedDirectory, "not a directory");

        var written = ScreenshotFileWriter.TryWrite([1, 2, 3], blockedDirectory, "shot.png", out var error);

        Assert.False(written);
        Assert.NotNull(error);
    }
}
