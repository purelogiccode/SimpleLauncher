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

    /// <summary>
    ///     Verifies that missing folders/databases, locked files and permission failures are
    ///     classified as expected import problems so the import window logs them as Information
    ///     instead of reporting them as application bugs.
    /// </summary>
    [Fact]
    public void IsUserInputError_ClassifiesMissingFoldersAndDatabasesAsUserErrors()
    {
        Assert.True(FrontendImportService.IsUserInputError(new DirectoryNotFoundException("missing folder")));
        Assert.True(FrontendImportService.IsUserInputError(new FileNotFoundException("missing database")));
        Assert.True(FrontendImportService.IsUserInputError(new IOException("Playnite's library is locked")));
        Assert.True(FrontendImportService.IsUserInputError(new UnauthorizedAccessException("denied")));
        Assert.False(FrontendImportService.IsUserInputError(new InvalidOperationException("unexpected")));
    }

    [Fact]
    public async Task PreviewAsync_MapsEsDeSystemIdentifiersToCanonicalSystems()
    {
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem { SystemName = "gb" },
                new FrontendImportSystem { SystemName = "megadrive" },
                new FrontendImportSystem { SystemName = "sfc" },
                new FrontendImportSystem { SystemName = "custom-system" }
            ]
        });

        var preview = await CreateService(reader).PreviewAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot
        });

        var names = preview.Systems.Select(static system => system.SystemName).ToList();
        Assert.Contains("Nintendo Game Boy", names, StringComparer.Ordinal);
        Assert.Contains("Sega Genesis", names, StringComparer.Ordinal);
        Assert.Contains("Nintendo SNES", names, StringComparer.Ordinal);
        Assert.Contains("custom-system", names, StringComparer.Ordinal);
    }

    [Fact]
    public async Task PreviewAsync_MapsPlaynitePlatformNamesToCanonicalSystems()
    {
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem { SystemName = "Super Nintendo Entertainment System" },
                new FrontendImportSystem { SystemName = "PC (Windows)" },
                new FrontendImportSystem { SystemName = "Sega CD" },
                new FrontendImportSystem { SystemName = "Nintendo Wii U" },
                // A renamed Playnite platform keeps its stable specification id.
                new FrontendImportSystem { SystemName = "My Renamed SNES", SourceSystemId = "nintendo_super_nes" }
            ]
        });

        var preview = await CreateService(reader).PreviewAsync(new FrontendImportOptions
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot
        });

        var names = preview.Systems.Select(static system => system.SystemName).ToList();
        Assert.Contains("Nintendo SNES", names, StringComparer.Ordinal);
        Assert.Contains("Microsoft Windows", names, StringComparer.Ordinal);
        Assert.Contains("Sega Genesis CD", names, StringComparer.Ordinal);
        Assert.Contains("Nintendo WiiU", names, StringComparer.Ordinal);
    }

    [Fact]
    public async Task ImportAsync_SanitizesDefaultImageFolderForPlatformNamesWithPathSeparators()
    {
        var rom = Path.Combine(_tempRoot, "roms", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "My/System",
                    FileExtensions = ["rom", "zip"],
                    Games = [new FrontendImportGame { Title = "Mario", FilePath = rom }]
                }
            ]
        });

        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        var systemManager = new SystemManagerService(config);
        var service = new FrontendImportService(
            [reader], systemManager,
            new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true),
            new FavoritesManager(), new PlayHistoryManager(), logger);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot,
            CopyCovers = false,
            ImportFavorites = false,
            ImportPlayHistory = false
        };

        var preview = await service.PreviewAsync(options);
        await service.ImportAsync(preview, options);

        var system = Assert.Single(systemManager.LoadSystems());
        Assert.Equal("%BASEFOLDER%/images/My_System", system.SystemImageFolder);
        Assert.Contains("rom", system.FileFormatsToSearch, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("zip", system.FileFormatsToSearch, StringComparer.OrdinalIgnoreCase);
    }

    private FrontendImportService CreateService(params IFrontendImportReader[] readers)
    {
        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        return new FrontendImportService(readers, new SystemManagerService(config),
            new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true),
            new FavoritesManager(), new PlayHistoryManager(), logger);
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
