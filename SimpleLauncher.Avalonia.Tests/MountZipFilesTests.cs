using System.IO.Compression;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the <see cref="MountZipFiles" /> class covering zip path traversal validation.
/// </summary>
public class MountZipFilesTests
{
    private static readonly ILogger Logger = Log.Logger;

    private static void InvokeValidateZipForPathTraversal(string zipPath)
    {
        var inspector = new ZipArchiveInspector(Logger, new SystemPlatformCapabilities());
        inspector.ValidateZipForPathTraversal(zipPath);
    }

    private static string CreateTestZip(string[] entryNames)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.zip");
        using var archive = ZipFile.Open(tempFile, ZipArchiveMode.Create);
        foreach (var entryName in entryNames)
        {
            var entry = archive.CreateEntry(entryName);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write("test content");
        }

        return tempFile;
    }

    /// <summary>
    ///     Verifies that a zip archive with valid relative paths does not throw during path traversal validation.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalValidZipDoesNotThrow()
    {
        var zipPath = CreateTestZip(["roms/game.bin", "roms/game.cue"]);
        try
        {
            var ex = Record.Exception(() => InvokeValidateZipForPathTraversal(zipPath));
            Assert.Null(ex);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that a zip entry containing a ".." directory traversal sequence throws an exception.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalDotDotEntryThrowsInvalidOperationException()
    {
        var zipPath = CreateTestZip(["roms/../evil.exe"]);
        try
        {
            Assert.Throws<InvalidOperationException>(() => InvokeValidateZipForPathTraversal(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that Windows-style parent-directory variants such as ".. " are rejected too.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalDotDotSpaceEntryThrowsInvalidOperationException()
    {
        var zipPath = CreateTestZip([".. /evil.exe"]);
        try
        {
            Assert.Throws<InvalidOperationException>(() => InvokeValidateZipForPathTraversal(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that a legitimate filename containing consecutive dots is still accepted.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalFilenameWithEmbeddedDotsDoesNotThrow()
    {
        var zipPath = CreateTestZip(["roms/game..iso"]);
        try
        {
            var ex = Record.Exception(() => InvokeValidateZipForPathTraversal(zipPath));
            Assert.Null(ex);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that a zip entry with a rooted absolute path throws an exception.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalRootedPathEntryThrowsInvalidOperationException()
    {
        var zipPath = CreateTestZip(["/Windows/System32/evil.exe"]);
        try
        {
            Assert.Throws<InvalidOperationException>(() => InvokeValidateZipForPathTraversal(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that a zip entry starting with a forward slash throws an exception.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalLeadingSlashEntryThrowsInvalidOperationException()
    {
        var zipPath = CreateTestZip(["/evil.exe"]);
        try
        {
            Assert.Throws<InvalidOperationException>(() => InvokeValidateZipForPathTraversal(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that a zip entry starting with a backslash throws an exception.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalLeadingBackslashEntryThrowsInvalidOperationException()
    {
        var zipPath = CreateTestZip(["\\evil.exe"]);
        try
        {
            Assert.Throws<InvalidOperationException>(() => InvokeValidateZipForPathTraversal(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that validating a non-existent zip file throws an exception.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalNonExistentFileThrowsFileNotFoundException()
    {
        var fakePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.zip");
        Assert.Throws<FileNotFoundException>(() => InvokeValidateZipForPathTraversal(fakePath));
    }

    /// <summary>
    ///     Verifies that an empty zip archive does not throw during path traversal validation.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalEmptyZipDoesNotThrow()
    {
        var zipPath = CreateTestZip([]);
        try
        {
            var ex = Record.Exception(() => InvokeValidateZipForPathTraversal(zipPath));
            Assert.Null(ex);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that deeply nested but valid relative paths do not throw during path traversal validation.
    /// </summary>
    [Fact]
    public void ValidateZipForPathTraversalDeepNestedValidPathsDoesNotThrow()
    {
        var zipPath = CreateTestZip([
            "level1/level2/level3/game.bin",
            "level1/level2/level3/game.cue"
        ]);
        try
        {
            var ex = Record.Exception(() => InvokeValidateZipForPathTraversal(zipPath));
            Assert.Null(ex);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>
    ///     Verifies that the nested-ISO fallback finds a disc image wrapped in a title folder.
    /// </summary>
    [Fact]
    public void FindIsoInMountedTreeFindsWrappedIso()
    {
        var root = Path.Combine(Path.GetTempPath(), "sl-iso-search-" + Guid.NewGuid().ToString("N"));
        var iso = Path.Combine(root, "Game Title", "game.iso");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(iso)!);
            File.WriteAllText(iso, "iso");
            Assert.Equal(iso, new ZipArchiveInspector(Logger, new SystemPlatformCapabilities()).FindIsoInMountedTree(root));
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch
            {
                // best effort
            }
        }
    }
}