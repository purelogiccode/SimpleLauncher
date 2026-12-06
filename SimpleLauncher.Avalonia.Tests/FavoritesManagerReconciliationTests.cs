using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Favorites reconciled against the configured systems must keep legacy entries that
///     predate the per-system favorite format: an empty system name matches by file name
///     only and cannot be treated as belonging to a deleted system.
/// </summary>
[Collection(nameof(UsesDatabasePathOverride))]
public sealed class FavoritesManagerReconciliationTests : IDisposable
{
    private readonly string _tempRoot;

    public FavoritesManagerReconciliationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "sl-favorites-reconcile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        UnifiedTestDatabase.RedirectToTempDb(_tempRoot);
    }

    [Fact]
    public async Task RemoveFavoritesForMissingSystems_KeepsLegacyEntriesWithoutSystemName()
    {
        var manager = new FavoritesManager();
        manager.FavoriteList.Add(new Favorite { FileName = "legacy.zip", SystemName = "" });
        manager.FavoriteList.Add(new Favorite { FileName = "deleted.zip", SystemName = "Deleted System" });

        var removed = await manager.RemoveFavoritesForMissingSystemsAsync(["NES"]);

        Assert.Equal(1, removed);
        Assert.Contains(manager.FavoriteList,
            favorite => string.Equals(favorite.FileName, "legacy.zip", StringComparison.Ordinal));
        Assert.DoesNotContain(manager.FavoriteList,
            favorite => string.Equals(favorite.FileName, "deleted.zip", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BackfillMissingSystemNames_ResolvesLegacyFavoriteByFileName()
    {
        var roms = Path.Combine(_tempRoot, "roms", "NES");
        Directory.CreateDirectory(roms);
        File.WriteAllText(Path.Combine(roms, "legacy.zip"), "zip");

        var manager = new FavoritesManager();
        manager.FavoriteList.Add(new Favorite { FileName = "legacy.zip", SystemName = "" });

        var filled = await manager.BackfillMissingSystemNamesAsync(
        [
            new SystemManagerConfig { SystemName = "NES", SystemFolders = [roms] }
        ]);

        Assert.Equal(1, filled);
        Assert.Equal("NES", Assert.Single(manager.FavoriteList).SystemName);
    }

    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
