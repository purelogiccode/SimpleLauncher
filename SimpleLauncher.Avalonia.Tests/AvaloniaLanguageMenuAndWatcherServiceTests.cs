using System.Diagnostics;
using Avalonia.Controls;
using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameFileWatcher;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the Phase 3 menu services (<see cref="AvaloniaLanguageMenuService" />,
///     <see cref="AvaloniaMenuCheckMarkService" />) and the game file watcher wrapper
///     (<see cref="AvaloniaGameFileWatcherService" />, real FileSystemWatcher on temp folders).
/// </summary>
public class AvaloniaLanguageMenuAndWatcherServiceTests
{
    // ── AvaloniaLanguageMenuService ──

    [Fact]
    public void NameToCode_MatchesTheCanonicalLanguageSet()
    {
        var menuCodes = AvaloniaLanguageMenuService.NameToCode.Values
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();
        var canonical = LocalizationService.AvailableLanguages.Keys
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(canonical, menuCodes);
        Assert.Equal(18, menuCodes.Count);
    }

    [Fact]
    public void GetLanguageCodeFromMenuItemName_ReturnsCode()
    {
        Assert.Equal("pt-BR", AvaloniaLanguageMenuService.GetLanguageCodeFromMenuItemName("LanguagePortugueseBr"));
        Assert.Equal("zh-Hans",
            AvaloniaLanguageMenuService.GetLanguageCodeFromMenuItemName("LanguageChineseSimplified"));
        Assert.Null(AvaloniaLanguageMenuService.GetLanguageCodeFromMenuItemName("NotALanguageItem"));
        Assert.Null(AvaloniaLanguageMenuService.GetLanguageCodeFromMenuItemName(null));
    }

    [Fact]
    public void GetMenuItemNameForLanguageCode_IsCaseInsensitive()
    {
        Assert.Equal("LanguagePortugueseBr", AvaloniaLanguageMenuService.GetMenuItemNameForLanguageCode("pt-BR"));
        Assert.Equal("LanguagePortugueseBr",
            AvaloniaLanguageMenuService.GetMenuItemNameForLanguageCode("pt-br")); // WPF-style code
        Assert.Equal("LanguageChineseSimplified",
            AvaloniaLanguageMenuService.GetMenuItemNameForLanguageCode("zh-hans"));
        Assert.Null(AvaloniaLanguageMenuService.GetMenuItemNameForLanguageCode("xx"));
    }

    [Fact]
    public void IsLanguageMenuItem_DetectsLanguageItemsOnly()
    {
        Assert.True(AvaloniaLanguageMenuService.IsLanguageMenuItem("LanguageEnglish"));
        Assert.True(AvaloniaLanguageMenuService.IsLanguageMenuItem("LanguageUrdu"));
        Assert.False(AvaloniaLanguageMenuService.IsLanguageMenuItem("LanguageGroup")); // group name, not an item
        Assert.False(AvaloniaLanguageMenuService.IsLanguageMenuItem(null));
    }

    // ── AvaloniaMenuCheckMarkService ──

    [Fact]
    public void UpdateCheckedByTag_ChecksExactlyTheMatchingItem()
    {
        // Avalonia controls must be created on the dispatcher thread: constructing a
        // MenuItem concurrently with another UI test races the property registry.
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var items = new[]
            {
                new MenuItem { Tag = "100" },
                new MenuItem { Tag = "200" },
                new MenuItem { Tag = "300" }
            };
            AvaloniaMenuCheckMarkService.UpdateCheckedByTag(items, 200);

            Assert.False(items[0].IsChecked);
            Assert.True(items[1].IsChecked);
            Assert.False(items[2].IsChecked);
        });
    }

    [Fact]
    public void UpdateCheckedByTag_NonNumericTagsAreNeverChecked()
    {
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var items = new[] { new MenuItem { Tag = "abc" }, new MenuItem { Tag = null } };
            AvaloniaMenuCheckMarkService.UpdateCheckedByTag(items, 100);

            Assert.All(items, i => Assert.False(i.IsChecked));
        });
    }

    [Fact]
    public void UpdateCheckedByName_ChecksExactlyTheMatchingItem()
    {
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var items = new[]
            {
                new MenuItem { Name = "Square" },
                new MenuItem { Name = "Wider" },
                new MenuItem { Name = "Taller" }
            };
            AvaloniaMenuCheckMarkService.UpdateCheckedByName(items, "Taller");

            Assert.False(items[0].IsChecked);
            Assert.False(items[1].IsChecked);
            Assert.True(items[2].IsChecked);
        });
    }

    // ── AvaloniaGameFileWatcherService ──

    [Fact]
    public async Task StartWatching_RaisesGameFilesChanged_WhenAFileAppears()
    {
        HeadlessAvalonia.EnsureInitialized();
        using var tempDir = new TempDirectory();
        var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        using var watcher = new AvaloniaGameFileWatcherService(coreWatcher, new Mock<ILogger>().Object);
        watcher.DebounceDelay = TimeSpan.FromMilliseconds(50);

        var changed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.GameFilesChanged += (_, e) => changed.TrySetResult(e.Value);

        watcher.StartWatchingForSystems(
        [
            new SystemManagerConfig
            {
                SystemName = "Arcade",
                SystemFolders = [tempDir.Path],
                FileFormatsToSearch = [".zip"]
            }
        ]);

        File.WriteAllText(Path.Combine(tempDir.Path, "new.zip"), "x");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(10000));
        Assert.True(completed == changed.Task, "GameFilesChanged was not raised within 10 seconds.");
        Assert.Equal("Arcade", await changed.Task);
    }

    [Fact]
    public async Task StartWatching_RaisesGameFilesChanged_WhenACoverAppears()
    {
        HeadlessAvalonia.EnsureInitialized();
        using var romDir = new TempDirectory();
        using var imageDir = new TempDirectory();
        var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        using var watcher = new AvaloniaGameFileWatcherService(coreWatcher, new Mock<ILogger>().Object);
        watcher.DebounceDelay = TimeSpan.FromMilliseconds(50);

        var changed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.GameFilesChanged += (_, e) => changed.TrySetResult(e.Value);

        watcher.StartWatchingForSystems(
        [
            new SystemManagerConfig
            {
                SystemName = "NES",
                SystemFolders = [romDir.Path],
                SystemImageFolder = imageDir.Path,
                FileFormatsToSearch = [".nes"]
            }
        ]);

        File.WriteAllBytes(Path.Combine(imageDir.Path, "cover.png"), [1]);

        var completed = await Task.WhenAny(changed.Task, Task.Delay(10000));
        Assert.True(completed == changed.Task, "GameFilesChanged was not raised for a cover file.");
        Assert.Equal("NES", await changed.Task);
    }

    [Fact]
    public async Task StartWatching_CoalescedChangesInDifferentSystems_RaisesEachSystem()
    {
        HeadlessAvalonia.EnsureInitialized();
        using var dirA = new TempDirectory();
        using var dirB = new TempDirectory();
        var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        using var watcher = new AvaloniaGameFileWatcherService(coreWatcher, new Mock<ILogger>().Object);
        watcher.DebounceDelay = TimeSpan.FromMilliseconds(100);

        var changedSystems = new System.Collections.Concurrent.ConcurrentBag<string>();
        watcher.GameFilesChanged += (_, e) => changedSystems.Add(e.Value);

        watcher.StartWatchingForSystems(
        [
            new SystemManagerConfig
            {
                SystemName = "System A",
                SystemFolders = [dirA.Path],
                FileFormatsToSearch = [".zip"]
            },
            new SystemManagerConfig
            {
                SystemName = "System B",
                SystemFolders = [dirB.Path],
                FileFormatsToSearch = [".zip"]
            }
        ]);

        // Both changes land inside the same debounce window. The old single-name debounce
        // refreshed only the last system.
        File.WriteAllText(Path.Combine(dirA.Path, "a.zip"), "x");
        File.WriteAllText(Path.Combine(dirB.Path, "b.zip"), "x");

        await WaitForAsync(() => changedSystems.Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2);

        Assert.Contains(changedSystems, system => string.Equals(system, "System A", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(changedSystems, system => string.Equals(system, "System B", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WatcherError_SchedulesRescanForTheAffectedSystem()
    {
        HeadlessAvalonia.EnsureInitialized();
        using var dir = new TempDirectory();
        using var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        coreWatcher.DebounceDelay = TimeSpan.FromMilliseconds(50);

        var changed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        coreWatcher.GameFilesChanged += (_, e) => changed.TrySetResult(e.Value);
        coreWatcher.StartWatching([dir.Path], "System A", [".zip"]);

        var watchersField = typeof(GameFileWatcherService).GetField("_watchers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(watchersField);
        var watchers = (System.Collections.IDictionary)watchersField.GetValue(coreWatcher)!;
        var fileSystemWatcher = Assert.IsType<FileSystemWatcher>(watchers.Keys.Cast<object>().First());

        // A buffer overflow is reported through the Error event; notifications after it
        // are lost, so the watcher must schedule a rescan of the affected system.
        var onError = typeof(GameFileWatcherService).GetMethod("OnWatcherError",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(onError);
        onError.Invoke(coreWatcher, [fileSystemWatcher, new ErrorEventArgs(new InternalBufferOverflowException())]);

        var system = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("System A", system, ignoreCase: true);
    }

    [Fact]
    public async Task StopWatching_SuppressesFurtherEvents()
    {
        HeadlessAvalonia.EnsureInitialized();
        using var tempDir = new TempDirectory();
        var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        using var watcher = new AvaloniaGameFileWatcherService(coreWatcher, new Mock<ILogger>().Object);
        watcher.DebounceDelay = TimeSpan.FromMilliseconds(30);

        var eventCount = 0;
        watcher.GameFilesChanged += (_, _) => Interlocked.Increment(ref eventCount);

        watcher.StartWatchingForSystems(
        [
            new SystemManagerConfig
            {
                SystemName = "Arcade",
                SystemFolders = [tempDir.Path],
                FileFormatsToSearch = [".zip"]
            }
        ]);

        File.WriteAllText(Path.Combine(tempDir.Path, "one.zip"), "x");
        await WaitForAsync(() => eventCount == 1);

        watcher.StopWatching();
        var countAfterStop = eventCount;

        File.WriteAllText(Path.Combine(tempDir.Path, "two.zip"), "x");
        await Task.Delay(400);
        Assert.Equal(countAfterStop, eventCount);
    }

    [Fact]
    public void StartWatching_WithNoValidFolders_DoesNotThrow()
    {
        HeadlessAvalonia.EnsureInitialized();
        var coreWatcher = new GameFileWatcherService(new Mock<ILogger>().Object);
        using var watcher = new AvaloniaGameFileWatcherService(coreWatcher, new Mock<ILogger>().Object);

        watcher.StartWatchingForSystems(
        [
            new SystemManagerConfig
            {
                SystemName = "Arcade",
                SystemFolders = [@"C:\does\not\exist"],
                FileFormatsToSearch = [".zip"]
            }
        ]);

        watcher.StopWatching();
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("Condition not met within the timeout.");

            await Task.Delay(5);
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "sl_av_watcher_" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }
}