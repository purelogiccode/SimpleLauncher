using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.FrontendImport;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Services.FrontendImport;
using SimpleLauncher.Core.Services.SystemConfiguration;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the import coordinator: canonical system mapping, folder/format merge,
///     favorites, play history and idempotent re-imports.
/// </summary>
[Collection(nameof(UsesDatabasePathOverride))]
public sealed class FrontendImportServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-import-service-" + Guid.NewGuid().ToString("N"));

    public FrontendImportServiceTests()
    {
        Directory.CreateDirectory(_tempRoot);
        UnifiedTestDatabase.RedirectToTempDb(_tempRoot);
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
            // best effort
        }
    }

    [Fact]
    public async Task ImportAsync_CreatesSystemAndImportsFavoritesAndHistoryIdempotently()
    {
        var rom = Path.Combine(_tempRoot, "roms", "nes", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var cover = Path.Combine(_tempRoot, "cover.png");
        File.WriteAllText(cover, "cover");
        var importedCover = Path.Combine(AppContext.BaseDirectory, "images", "Nintendo NES", "Mario.png");
        if (File.Exists(importedCover)) File.Delete(importedCover);

        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        var systemManager = new SystemManagerService(config);
        var writer = new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true);
        var favorites = new FavoritesManager();
        var history = new PlayHistoryManager();
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    RomFolders = [Path.GetDirectoryName(rom)!],
                    Games =
                    [
                        new FrontendImportGame
                        {
                            Title = "Super Mario Bros.",
                            FilePath = rom,
                            CoverPath = cover,
                            IsFavorite = true,
                            PlayCount = 3,
                            PlayTimeSeconds = 120,
                            LastPlayed = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Local)
                        }
                    ]
                }
            ]
        });
        var service = new FrontendImportService([reader], systemManager, writer, favorites, history, logger);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot
        };

        var preview = await service.PreviewAsync(options);
        var result = await service.ImportAsync(preview, options);

        Assert.Equal(1, result.SystemsCreated);
        Assert.Equal(1, result.GamesSeen);
        Assert.Equal(1, result.CoversCopied);
        Assert.Equal(1, result.FavoritesImported);
        Assert.Equal(1, result.HistoryImported);
        Assert.True(File.Exists(importedCover));
        var system = Assert.Single(systemManager.LoadSystems());
        Assert.Equal("Nintendo NES", system.SystemName);
        Assert.Contains(Path.GetDirectoryName(rom)!, system.SystemFolders, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("nes", system.FileFormatsToSearch, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(favorites.FavoriteList,
            favorite => string.Equals(favorite.FileName, "Mario.nes", StringComparison.Ordinal));
        var historyItem = Assert.Single(history.PlayHistoryList);
        Assert.Equal(rom, historyItem.FileName);
        Assert.Equal(3, historyItem.TimesPlayed);
        Assert.Equal(120, historyItem.TotalPlayTime);

        // Re-import must not duplicate the system, favorite or history entry.
        var secondPreview = await service.PreviewAsync(options);
        var second = await service.ImportAsync(secondPreview, options);
        Assert.Equal(1, second.SystemsUpdated);
        Assert.Equal(0, second.FavoritesImported);
        Assert.Equal(0, second.HistoryImported);
        Assert.Single(systemManager.LoadSystems());
        Assert.Single(history.PlayHistoryList);
    }

    private sealed class FakeReader(FrontendImportPreview preview) : IFrontendImportReader
    {
        public FrontendImportSource Source => preview.Source;

        public Task<FrontendImportPreview> ReadAsync(FrontendImportOptions options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(preview);
        }
    }
}
