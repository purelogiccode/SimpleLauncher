using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="AvaloniaGameCacheService" /> and
///     <see cref="AvaloniaGameFileLoadingOrchestrator" /> (Phase 3) — per-system caching,
///     scan-once semantics, invalidation, and tolerant folder enumeration.
/// </summary>
public class AvaloniaGameCacheServiceTests
{
    private sealed class SelfCancellingFiles : IEnumerable<string>, IDisposable
    {
        private readonly CancellationTokenSource _cts = new();

        public CancellationToken Token => _cts.Token;

        public IEnumerator<string> GetEnumerator()
        {
            yield return "first.zip";
            _cts.Cancel();
            yield return "second.zip";
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public void Dispose() => _cts.Dispose();
    }

    private static SystemManagerConfig System(string name, params string[] folders)
    {
        return new SystemManagerConfig
        {
            SystemName = name,
            SystemFolders = [.. folders],
            FileFormatsToSearch = [".zip", ".iso"]
        };
    }

    private static SystemManagerConfig GroupedSystem(string name, params string[] folders)
    {
        return new SystemManagerConfig
        {
            SystemName = name,
            SystemFolders = [.. folders],
            FileFormatsToSearch = [".zip", ".iso"],
            GroupByFolder = true
        };
    }

    [Fact]
    public void GetCachedFiles_ReturnsNull_WhenNotCached()
    {
        var cache = new AvaloniaGameCacheService();

        Assert.Null(cache.GetCachedFiles("SNES"));
        Assert.False(cache.IsPopulated("SNES"));
    }

    [Fact]
    public void SetCachedFiles_ThenGet_ReturnsSnapshot()
    {
        var cache = new AvaloniaGameCacheService();
        cache.SetCachedFiles("SNES", ["a.zip", "b.zip"]);

        var snapshot = cache.GetCachedFiles("SNES");
        snapshot!.Add("c.zip");

        Assert.Equal(2, cache.GetCachedFiles("SNES")!.Count);
        Assert.True(cache.IsPopulated("snes")); // case-insensitive
    }

    [Fact]
    public void GetCachedOrScan_OnlyInvokesFactoryOnce()
    {
        var cache = new AvaloniaGameCacheService();
        var system = System("NES", @"C:\roms\nes");
        var scanCount = 0;

        var first = cache.GetCachedOrScan(system, _ =>
        {
            scanCount++;
            return ["mario.zip"];
        });
        var second = cache.GetCachedOrScan(system, _ =>
        {
            scanCount++;
            return ["mario.zip", "zelda.zip"];
        });

        Assert.Equal(1, scanCount);
        Assert.Single(first);
        Assert.Single(second);
        Assert.Equal(1, cache.CachedSystemCount);
    }

    [Fact]
    public void GetCachedOrScan_Rescans_WhenSystemFoldersChange()
    {
        // Regression: editing a system's folder keeps the same system name, so the
        // cached list keyed by name alone was served for the old folder forever.
        var cache = new AvaloniaGameCacheService();
        var scanCount = 0;

        var before = cache.GetCachedOrScan(System("NES", @"C:\roms\nes-old"), _ =>
        {
            scanCount++;
            return ["old.zip"];
        });
        var afterEdit = cache.GetCachedOrScan(System("NES", @"C:\roms\nes-new"), _ =>
        {
            scanCount++;
            return ["new.zip"];
        });
        var repeat = cache.GetCachedOrScan(System("NES", @"C:\roms\nes-new"), _ =>
        {
            scanCount++;
            return ["unexpected.zip"];
        });

        Assert.Equal(2, scanCount);
        Assert.Equal("old.zip", Assert.Single(before));
        Assert.Equal("new.zip", Assert.Single(afterEdit));
        Assert.Equal("new.zip", Assert.Single(repeat));
    }

    [Fact]
    public void GetCachedOrScan_Rescans_WhenFileFormatsChange()
    {
        var cache = new AvaloniaGameCacheService();
        var scanCount = 0;
        var system = System("NES", @"C:\roms\nes");

        cache.GetCachedOrScan(system, _ =>
        {
            scanCount++;
            return ["mario.zip"];
        });

        var changedFormats = new SystemManagerConfig
        {
            SystemName = "NES",
            SystemFolders = [@"C:\roms\nes"],
            FileFormatsToSearch = [".nes"]
        };
        var afterEdit = cache.GetCachedOrScan(changedFormats, _ =>
        {
            scanCount++;
            return ["mario.nes"];
        });

        Assert.Equal(2, scanCount);
        Assert.Equal("mario.nes", Assert.Single(afterEdit));
    }

    [Fact]
    public void GetCachedOrScan_IgnoresUnvalidatedSetCachedFilesEntry()
    {
        // SetCachedFiles stores no configuration signature: it must never satisfy a
        // GetCachedOrScan request for a real configuration.
        var cache = new AvaloniaGameCacheService();
        cache.SetCachedFiles("NES", ["seeded.zip"]);

        var scanned = cache.GetCachedOrScan(System("NES", @"C:\roms\nes"), _ => ["scanned.zip"]);

        Assert.Equal("scanned.zip", Assert.Single(scanned));
    }

    [Fact]
    public void Invalidate_ForcesRescan()
    {
        var cache = new AvaloniaGameCacheService();
        var system = System("NES", @"C:\roms\nes");
        var scanCount = 0;

        cache.GetCachedOrScan(system, _ =>
        {
            scanCount++;
            return ["a.zip"];
        });
        cache.Invalidate("NES");
        var after = cache.GetCachedOrScan(system, _ =>
        {
            scanCount++;
            return ["a.zip", "b.zip"];
        });

        Assert.Equal(2, scanCount);
        Assert.Equal(2, after.Count);
        Assert.True(cache.IsPopulated("NES")); // re-populated by the rescan
    }

    [Fact]
    public void Clear_EmptiesAllSystems()
    {
        var cache = new AvaloniaGameCacheService();
        cache.SetCachedFiles("NES", ["a.zip"]);
        cache.SetCachedFiles("SNES", ["b.zip"]);

        cache.Clear();

        Assert.Equal(0, cache.CachedSystemCount);
        Assert.Null(cache.GetCachedFiles("NES"));
    }

    [Fact]
    public void GetCachedOrScan_CancelledScanThrowsWithoutCachingPartialList()
    {
        var cache = new AvaloniaGameCacheService();
        var system = System("NES", @"C:\roms\nes");
        var files = new SelfCancellingFiles();

        Assert.Throws<OperationCanceledException>(() =>
            cache.GetCachedOrScan(system, _ => files, files.Token));
        Assert.False(cache.IsPopulated("NES"));
        Assert.Equal(0, cache.CachedSystemCount);
    }

    [Fact]
    public void GetGameFiles_WithPreCancelledToken_DoesNotEnumerateOrCache()
    {
        var cache = new AvaloniaGameCacheService();
        var orchestrator = new AvaloniaGameFileLoadingOrchestrator(cache, TestDependencies.Logger().Object);
        var system = System("NES", @"C:\roms\nes");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => orchestrator.GetGameFiles(system, cts.Token));
        Assert.False(cache.IsPopulated("NES"));
    }

    [Fact]
    public async Task GetCachedOrScan_DoesNotBlockReadersDuringScan()
    {
        // AV-19: disk enumeration must run outside the cache lock — a reader
        // probing an unrelated system must return while a scan is in flight.
        var cache = new AvaloniaGameCacheService();
        // TaskCompletionSources instead of reset events: they are not IDisposable, so
        // the scan lambda can never observe a synchronization primitive disposed by
        // the outer scope when a wait times out or an assertion fails early.
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var system = System("NES", @"C:\roms\nes");

        var scanTask = Task.Run(() => cache.GetCachedOrScan(system, _ =>
        {
            scanStarted.SetResult();
            releaseScan.Task.Wait(TimeSpan.FromSeconds(30));
            return ["mario.zip"];
        }));

        Assert.True(await Task.Run(() => scanStarted.Task.Wait(TimeSpan.FromSeconds(30))));

        // Unrelated readers must not be blocked by the in-flight scan.
        await Task.Run(() =>
        {
            Assert.Null(cache.GetCachedFiles("SNES"));
            Assert.False(cache.IsPopulated("SNES"));
            Assert.Equal(0, cache.CachedSystemCount);
        }).WaitAsync(TimeSpan.FromSeconds(10));

        releaseScan.SetResult();
        var result = await scanTask.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(result);
    }

    [Fact]
    public async Task GetCachedOrScan_InvalidatedDuringScan_DoesNotCacheStaleList()
    {
        var cache = new AvaloniaGameCacheService();
        var system = System("NES", @"C:\roms\nes");
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var scanTask = Task.Run(() => cache.GetCachedOrScan(system, _ =>
        {
            scanStarted.SetResult();
            releaseScan.Task.Wait(TimeSpan.FromSeconds(30));
            return ["stale.zip"];
        }));

        Assert.True(await Task.Run(() => scanStarted.Task.Wait(TimeSpan.FromSeconds(30))));

        // The system changes (or the library refreshes) while the scan is still running:
        // the completed scan must not repopulate the cache with its pre-change list.
        cache.Invalidate("NES");

        releaseScan.SetResult();
        var result = await scanTask.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Single(result);
        Assert.False(cache.IsPopulated("NES"));

        // The next call rescans and caches the fresh list.
        var fresh = cache.GetCachedOrScan(system, _ => ["fresh.zip"]);
        Assert.Equal("fresh.zip", Assert.Single(fresh));
        Assert.True(cache.IsPopulated("NES"));
    }

    // ── Orchestrator ──

    [Fact]
    public void GetGameFiles_ScansFolderWithExtensionFilter()
    {
        using var tempDir = CreateTempDir();
        File.WriteAllText(Path.Combine(tempDir, "game.zip"), "x");
        File.WriteAllText(Path.Combine(tempDir, "disc.iso"), "x");
        File.WriteAllText(Path.Combine(tempDir, "notes.txt"), "x");

        var system = System("Arcade", tempDir);
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        var files = orchestrator.GetGameFiles(system);

        Assert.Equal(2, files.Count);
        Assert.Contains(files, f => f.EndsWith("game.zip", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("disc.iso", StringComparison.Ordinal));
    }

    [Fact]
    public void GetGameFiles_RecursesIntoSubfolders()
    {
        using var tempDir = CreateTempDir();
        var sub = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "nested.zip"), "x");

        var system = System("Arcade", tempDir);
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        var files = orchestrator.GetGameFiles(system);

        Assert.Single(files);
        Assert.Contains(files, f => f.EndsWith("nested.zip", StringComparison.Ordinal));
    }

    [Fact]
    public void GetGameFiles_GroupsSubfoldersWhenEnabled()
    {
        using var tempDir = CreateTempDir();
        File.WriteAllText(Path.Combine(tempDir, "root.zip"), "x");
        var sub1 = Path.Combine(tempDir, "Game A");
        var sub2 = Path.Combine(tempDir, "Game B");
        Directory.CreateDirectory(sub1);
        Directory.CreateDirectory(sub2);
        File.WriteAllText(Path.Combine(sub1, "a.zip"), "x");
        File.WriteAllText(Path.Combine(sub1, "b.zip"), "x");
        File.WriteAllText(Path.Combine(sub2, "c.zip"), "x");

        var system = GroupedSystem("DOS", tempDir);
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        var files = orchestrator.GetGameFiles(system);

        // Root files stay individual; each subfolder collapses to one entry.
        Assert.Equal(3, files.Count);
        Assert.Contains(files, f => f.EndsWith("root.zip", StringComparison.Ordinal));
        Assert.Contains(files, f => string.Equals(f, sub1, StringComparison.Ordinal));
        Assert.Contains(files, f => string.Equals(f, sub2, StringComparison.Ordinal));
    }

    [Fact]
    public void GetGameFiles_DeduplicatesOverlappingFolders()
    {
        using var tempDir = CreateTempDir();
        var sub = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "nested.zip"), "x");

        var system = System("Arcade", tempDir, sub);
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        var files = orchestrator.GetGameFiles(system);

        Assert.Single(files);
    }

    [Fact]
    public void GetGameFiles_SkipsMissingAndInaccessibleFolders()
    {
        var system = System("Arcade", @"C:\does\not\exist", @"Z:\also\missing");
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        var files = orchestrator.GetGameFiles(system);

        Assert.Empty(files); // no exception, no files
    }

    [Fact]
    public void GetSearchExtensions_NormalizesConfiguredFormats()
    {
        var system = new SystemManagerConfig
        {
            SystemName = "Test",
            FileFormatsToSearch = ["zip", ".ISO"]
        };

        var extensions = AvaloniaGameFileLoadingOrchestrator.GetSearchExtensions(system);

        Assert.Equal(2, extensions.Count);
        Assert.Contains(".zip", extensions);
        Assert.Contains(".iso", extensions);
    }

    [Fact]
    public void GetSearchExtensions_UsesDefaultsWhenNoFormatsAreConfigured()
    {
        var system = new SystemManagerConfig { SystemName = "Test", FileFormatsToSearch = [] };

        var extensions = AvaloniaGameFileLoadingOrchestrator.GetSearchExtensions(system);

        Assert.Contains(".zip", extensions);
        Assert.Contains(".chd", extensions);
        Assert.Contains(".bat", extensions);
    }

    [Fact]
    public void InvalidateSystem_RefreshesCachedFiles()
    {
        using var tempDir = CreateTempDir();
        File.WriteAllText(Path.Combine(tempDir, "one.zip"), "x");

        var system = System("Arcade", tempDir);
        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);

        Assert.Single(orchestrator.GetGameFiles(system));

        // New file appears on disk; the cache is stale until invalidated
        File.WriteAllText(Path.Combine(tempDir, "two.zip"), "x");
        Assert.Single(orchestrator.GetGameFiles(system));

        orchestrator.InvalidateSystem(system.SystemName);
        Assert.Equal(2, orchestrator.GetGameFiles(system).Count);
    }

    [Fact]
    public void ComputeSystemCounts_ReturnsCountsPerSystem()
    {
        using var tempDir = CreateTempDir();
        File.WriteAllText(Path.Combine(tempDir, "a.zip"), "x");
        File.WriteAllText(Path.Combine(tempDir, "b.zip"), "x");

        var orchestrator =
            new AvaloniaGameFileLoadingOrchestrator(new AvaloniaGameCacheService(), new Mock<ILogger>().Object);
        var counts = orchestrator.ComputeSystemCounts([System("Arcade", tempDir), System("Empty", "C:\\missing")]);

        Assert.Equal(2, counts["Arcade"]);
        Assert.Equal(0, counts["Empty"]);
    }

    private static TempDirectory CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sl_av_phase3_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return new TempDirectory(dir);
    }

    private sealed class TempDirectory : IDisposable
    {
        private readonly string _path;

        public TempDirectory(string path)
        {
            _path = path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_path, true);
            }
            catch
            {
                // best-effort cleanup
            }
        }

        public static implicit operator string(TempDirectory dir)
        {
            return dir._path;
        }
    }
}
