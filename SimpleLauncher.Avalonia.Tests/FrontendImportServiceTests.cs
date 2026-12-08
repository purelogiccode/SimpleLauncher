using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.FrontendImport;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Models;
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

    [Fact]
    public async Task ImportAsync_PreservesExistingSystemConfigurationAndMergesNewValues()
    {
        var existingFolder = Path.Combine(_tempRoot, "existing-roms");
        var newFolder = Path.Combine(_tempRoot, "new-roms");
        Directory.CreateDirectory(existingFolder);
        Directory.CreateDirectory(newFolder);
        var rom = Path.Combine(newFolder, "Mario.nes");
        File.WriteAllText(rom, "rom");
        var imageFolder = Path.Combine(_tempRoot, "custom-images");
        Directory.CreateDirectory(imageFolder);

        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        var systemManager = new SystemManagerService(config);
        var writer = new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true);
        var emulator = new Emulator
        {
            EmulatorName = "Mesen",
            EmulatorLocation = "/emulators/mesen",
            EmulatorParameters = "%ROM%"
        };
        await writer.SaveSystemAsync(new SystemManagerConfig
        {
            SystemName = "Nintendo NES",
            SystemFolders = [existingFolder],
            SystemImageFolder = imageFolder,
            FileFormatsToSearch = ["nes"],
            FileFormatsToLaunch = ["nes"],
            GroupByFolder = true,
            DisableRecursiveSearch = true,
            Emulators = [emulator]
        });

        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    FileExtensions = ["zip"],
                    Games = [new FrontendImportGame { Title = "Mario", FilePath = rom }]
                }
            ]
        });
        var service = new FrontendImportService([reader], systemManager, writer,
            new FavoritesManager(), new PlayHistoryManager(), logger);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            CopyCovers = false,
            ImportFavorites = false,
            ImportPlayHistory = false
        };

        var preview = await service.PreviewAsync(options);
        var result = await service.ImportAsync(preview, options);

        Assert.Equal(0, result.SystemsCreated);
        Assert.Equal(1, result.SystemsUpdated);
        var system = Assert.Single(systemManager.LoadSystems());
        Assert.Equal(imageFolder, system.SystemImageFolder);
        Assert.True(system.GroupByFolder);
        Assert.True(system.DisableRecursiveSearch);
        Assert.Equal("Mesen", Assert.Single(system.Emulators).EmulatorName);
        Assert.Contains(existingFolder, system.SystemFolders, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(newFolder, system.SystemFolders, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("nes", system.FileFormatsToSearch, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("zip", system.FileFormatsToSearch, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportAsync_RespectsDisabledImportSwitches()
    {
        var rom = Path.Combine(_tempRoot, "roms", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var cover = Path.Combine(_tempRoot, "covers", "Mario.png");
        Directory.CreateDirectory(Path.GetDirectoryName(cover)!);
        File.WriteAllText(cover, "cover");

        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "Nintendo NES",
                    Games =
                    [
                        new FrontendImportGame
                        {
                            Title = "Mario",
                            FilePath = rom,
                            CoverPath = cover,
                            IsFavorite = true,
                            PlayCount = 5,
                            PlayTimeSeconds = 300,
                            LastPlayed = DateTime.Now
                        }
                    ]
                }
            ]
        });
        var favorites = new FavoritesManager();
        var history = new PlayHistoryManager();
        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        var systemManager = new SystemManagerService(config);
        var writer = new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true);
        var service = new FrontendImportService([reader], systemManager, writer, favorites, history, logger);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.Playnite,
            DataPath = _tempRoot,
            CopyCovers = false,
            ImportFavorites = false,
            ImportPlayHistory = false
        };

        var preview = await service.PreviewAsync(options);
        var result = await service.ImportAsync(preview, options);

        Assert.Equal(0, result.FavoritesImported);
        Assert.Equal(0, result.HistoryImported);
        Assert.Equal(0, result.CoversCopied);
        Assert.Empty(favorites.FavoriteList);
        Assert.Empty(history.PlayHistoryList);
        var imageFolder = Path.Combine(_tempRoot,
            "images", "Nintendo NES");
        Assert.False(Directory.Exists(imageFolder));
    }

    [Fact]
    public async Task ImportAsync_KeepsHigherExistingPlayCountAndTime()
    {
        var rom = Path.Combine(_tempRoot, "roms", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    Games =
                    [
                        new FrontendImportGame
                        {
                            Title = "Mario",
                            FilePath = rom,
                            PlayCount = 3,
                            PlayTimeSeconds = 1000,
                            LastPlayed = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Local)
                        }
                    ]
                }
            ]
        });
        var history = new PlayHistoryManager();
        history.PlayHistoryList.Add(new PlayHistoryItem
        {
            FileName = rom,
            SystemName = "Nintendo NES",
            TimesPlayed = 10,
            TotalPlayTime = 5000,
            LastPlayDate = "2026-06-01",
            LastPlayTime = "10:00:00"
        });
        var service = CreateServiceWithHistory(reader, history);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            CopyCovers = false,
            ImportFavorites = false,
            ImportPlayHistory = true
        };

        var preview = await service.PreviewAsync(options);
        await service.ImportAsync(preview, options);

        var entry = Assert.Single(history.PlayHistoryList);
        Assert.Equal(10, entry.TimesPlayed);
        Assert.Equal(5000, entry.TotalPlayTime);
        Assert.Equal("2026-06-01", entry.LastPlayDate);
        Assert.Equal("10:00:00", entry.LastPlayTime);
    }

    [Fact]
    public async Task ImportAsync_WarnsWhenNewSystemHasNoEmulator()
    {
        var rom = Path.Combine(_tempRoot, "roms", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    Games = [new FrontendImportGame { Title = "Mario", FilePath = rom }]
                }
            ]
        });
        var service = CreateService(reader);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            CopyCovers = false,
            ImportFavorites = false,
            ImportPlayHistory = false
        };

        var preview = await service.PreviewAsync(options);
        var result = await service.ImportAsync(preview, options);

        Assert.Equal(1, result.SystemsCreated);
        Assert.Contains(result.Warnings,
            warning => warning.Contains("no emulator configured", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ImportAsync_CopiesCoversIntoTheExistingSystemImageFolder()
    {
        var rom = Path.Combine(_tempRoot, "roms", "Mario.nes");
        Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
        File.WriteAllText(rom, "rom");
        var cover = Path.Combine(_tempRoot, "covers", "box.png");
        Directory.CreateDirectory(Path.GetDirectoryName(cover)!);
        File.WriteAllText(cover, "cover-bytes");
        var imageFolder = Path.Combine(_tempRoot, "system-images");
        Directory.CreateDirectory(imageFolder);

        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        var systemManager = new SystemManagerService(config);
        var writer = new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true);
        await writer.SaveSystemAsync(new SystemManagerConfig
        {
            SystemName = "Nintendo NES",
            SystemFolders = [Path.GetDirectoryName(rom)!],
            SystemImageFolder = imageFolder,
            FileFormatsToSearch = ["nes"],
            FileFormatsToLaunch = ["nes"],
            Emulators = [new Emulator
            {
                EmulatorName = "Mesen",
                EmulatorLocation = "/emulators/mesen",
                EmulatorParameters = "%ROM%"
            }]
        });

        var reader = new FakeReader(new FrontendImportPreview
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            Systems =
            [
                new FrontendImportSystem
                {
                    SystemName = "nes",
                    Games = [new FrontendImportGame { Title = "Mario", FilePath = rom, CoverPath = cover }]
                }
            ]
        });
        var service = new FrontendImportService([reader], systemManager, writer,
            new FavoritesManager(), new PlayHistoryManager(), logger);
        var options = new FrontendImportOptions
        {
            Source = FrontendImportSource.EsDe,
            DataPath = _tempRoot,
            CopyCovers = true,
            ImportFavorites = false,
            ImportPlayHistory = false
        };

        var preview = await service.PreviewAsync(options);
        var result = await service.ImportAsync(preview, options);

        Assert.Equal(1, result.CoversCopied);
        var copied = Path.Combine(imageFolder, "Mario.png");
        Assert.True(File.Exists(copied));
        Assert.Equal("cover-bytes", await File.ReadAllTextAsync(copied));
    }

    private FrontendImportService CreateServiceWithHistory(IFrontendImportReader reader,
        PlayHistoryManager history)
    {
        var config = new ConfigurationBuilder().Build();
        var logger = TestDependencies.Logger().Object;
        return new FrontendImportService([reader], new SystemManagerService(config),
            new SystemConfigurationWriterService(config, logger, useUnifiedDatabase: true),
            new FavoritesManager(), history, logger);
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
