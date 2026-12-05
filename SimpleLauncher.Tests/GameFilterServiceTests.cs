using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Services.GameFilter;
using SimpleLauncher.Services.SystemManager;
using SimpleLauncher.Tests.TestHelpers;
using Xunit;

namespace SimpleLauncher.Tests;

/// <summary>
///     Tests for the <see cref="GameFilterService" /> class.
/// </summary>
public class GameFilterServiceTests
{
    private static GameFilterService CreateService(string showGames = "ShowAll", bool enableFuzzy = false)
    {
        var configuration = new ConfigurationBuilder().Build();
        var findCoverImage = new FindCoverImageNoOp();
        var settings = new SettingsManagerService(configuration, new NoOpLogger(), new NoOpCredentialProtector())
        {
            ShowGames = showGames,
            EnableFuzzyMatching = enableFuzzy
        };
        return new GameFilterService(findCoverImage, settings);
    }

    /// <summary>
    ///     Verifies that FilterByShowGamesSettingAsync with ShowAll returns all files.
    /// </summary>
    [Fact]
    public async Task FilterByShowGamesSettingAsyncShowAllReturnsAllFiles()
    {
        var service = CreateService();
        var files = new List<string> { "game1.zip", "game2.nes", "game3.smc" };
        var config = new SystemManagerService { SystemName = "NES" };

        var result = await service.FilterByShowGamesSettingAsync(files, "NES", config);
        Assert.Equal(3, result.Count);
    }

    /// <summary>
    ///     Verifies that FilterByShowGamesSettingAsync with an empty input returns empty.
    /// </summary>
    [Fact]
    public async Task FilterByShowGamesSettingAsyncEmptyListReturnsEmpty()
    {
        var service = CreateService("ShowWithCover");
        var config = new SystemManagerService { SystemName = "NES" };

        var result = await service.FilterByShowGamesSettingAsync([], "NES", config);
        Assert.Empty(result);
    }

    /// <summary>
    ///     Verifies that FilterByLetterAsync with null letter returns all files.
    /// </summary>
    [Fact]
    public async Task FilterByLetterAsyncNullLetterReturnsAllFiles()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\game1.zip", @"C:\roms\game2.nes" };

        var result = await service.FilterByLetterAsync(files, null!);
        Assert.Equal(2, result.Count);
    }

    /// <summary>
    ///     Verifies that FilterByLetterAsync with empty letter returns all files.
    /// </summary>
    [Fact]
    public async Task FilterByLetterAsyncEmptyLetterReturnsAllFiles()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\game1.zip", @"C:\roms\game2.nes" };

        var result = await service.FilterByLetterAsync(files, "");
        Assert.Equal(2, result.Count);
    }

    /// <summary>
    ///     Verifies that FilterByLetterAsync with '#' returns only files starting with a digit.
    /// </summary>
    [Fact]
    public async Task FilterByLetterAsyncHashReturnsDigitFiles()
    {
        var service = CreateService();
        var files = new List<string>
        {
            @"C:\roms\1942.zip",
            @"C:\roms\mario.zip",
            @"C:\roms\2048.zip",
            @"C:\roms\zelda.zip"
        };

        var result = await service.FilterByLetterAsync(files, "#");
        Assert.Equal(2, result.Count);
        Assert.All(result, static f => Assert.True(char.IsDigit(Path.GetFileName(f)[0])));
    }

    /// <summary>
    ///     Verifies that FilterByLetterAsync returns files matching the given letter case-insensitively.
    /// </summary>
    [Fact]
    public async Task FilterByLetterAsyncLetterReturnsMatchingFiles()
    {
        var service = CreateService();
        var files = new List<string>
        {
            @"C:\roms\mario.zip",
            @"C:\roms\mega man.zip",
            @"C:\roms\zelda.zip",
            @"C:\roms\Metroid.zip"
        };

        var result = await service.FilterByLetterAsync(files, "M");
        Assert.Equal(3, result.Count); // mario, mega man, Metroid (case-insensitive)
    }

    /// <summary>
    ///     Verifies that FilterByLetterAsync returns empty when no files match the letter.
    /// </summary>
    [Fact]
    public async Task FilterByLetterAsyncNoMatchReturnsEmpty()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\mario.zip", @"C:\roms\zelda.zip" };

        var result = await service.FilterByLetterAsync(files, "X");
        Assert.Empty(result);
    }

    /// <summary>
    ///     Verifies that SortByMameDescription with MachineDescription sorts by MAME description.
    /// </summary>
    [Fact]
    public void SortByMameDescriptionMachineDescriptionSortsByDescription()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\game1.zip", @"C:\roms\game2.zip" };
        var mameLookup = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["game1"] = "Zelda",
            ["game2"] = "Mario"
        };

        var result = service.SortByMameDescription(files, AppConstants.MameSortOrderMachineDescription, mameLookup);
        Assert.Equal("game2.zip", Path.GetFileName(result[0]));
    }

    /// <summary>
    ///     Verifies that SortByMameDescription falls back to filename when MAME lookup has no match.
    /// </summary>
    [Fact]
    public void SortByMameDescriptionMachineDescriptionFallsBackToFileName()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\beta.zip", @"C:\roms\alpha.zip" };
        var mameLookup = new Dictionary<string, string>(StringComparer.Ordinal);

        var result = service.SortByMameDescription(files, AppConstants.MameSortOrderMachineDescription, mameLookup);
        Assert.Equal("alpha.zip", Path.GetFileName(result[0]));
    }

    /// <summary>
    ///     Verifies that SortByMameDescription with FileName sorts by filename.
    /// </summary>
    [Fact]
    public void SortByMameDescriptionFileNameSortsByFileName()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\zzz.zip", @"C:\roms\aaa.zip" };

        var result = service.SortByMameDescription(files, AppConstants.MameSortOrderFileName,
            new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.Equal("aaa.zip", Path.GetFileName(result[0]));
    }

    /// <summary>
    ///     Verifies that FilterBySearchQueryAsync matches against filenames.
    /// </summary>
    [Fact]
    public async Task FilterBySearchQueryAsyncMatchesFileName()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\super mario.zip", @"C:\roms\zelda.zip" };

        var result =
            await service.FilterBySearchQueryAsync(files, "mario",
                new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.Single(result);
        Assert.Contains("mario", Path.GetFileNameWithoutExtension(result[0]), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies that FilterBySearchQueryAsync matches against MAME descriptions.
    /// </summary>
    [Fact]
    public async Task FilterBySearchQueryAsyncMatchesMameDescription()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\game1.zip", @"C:\roms\game2.zip" };
        var mameLookup = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["game1"] = "Pac-Man",
            ["game2"] = "Donkey Kong"
        };

        var result = await service.FilterBySearchQueryAsync(files, "pac-man", mameLookup);
        Assert.Single(result);
    }

    /// <summary>
    ///     Verifies that FilterBySearchQueryAsync performs case-insensitive matching.
    /// </summary>
    [Fact]
    public async Task FilterBySearchQueryAsyncCaseInsensitive()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\Mario.zip" };

        var result =
            await service.FilterBySearchQueryAsync(files, "MARIO",
                new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.Single(result);
    }

    /// <summary>
    ///     Verifies that FilterBySearchQueryAsync returns empty when no match is found.
    /// </summary>
    [Fact]
    public async Task FilterBySearchQueryAsyncNoMatchReturnsEmpty()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\mario.zip" };

        var result =
            await service.FilterBySearchQueryAsync(files, "zelda",
                new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.Empty(result);
    }

    /// <summary>
    ///     Verifies that FilterBySearchQueryAsync handles null MAME lookup gracefully.
    /// </summary>
    [Fact]
    public async Task FilterBySearchQueryAsyncWithNullMameLookup()
    {
        var service = CreateService();
        var files = new List<string> { @"C:\roms\mario.zip" };

        var result = await service.FilterBySearchQueryAsync(files, "mario", null!);
        Assert.Single(result);
    }

    private class FindCoverImageNoOp : IFindCoverImageService
    {
        /// <summary>
        ///     Always returns the default cover image name, simulating a game that has no cover.
        /// </summary>
        /// <param name="fileNameWithoutExtension">The game file name without its extension.</param>
        /// <param name="systemName">The name of the system the game belongs to.</param>
        /// <param name="systemImageFolder">The folder configured to hold the system cover images.</param>
        /// <returns>The literal string <c>default.png</c>.</returns>
        public string FindCoverImagePath(string fileNameWithoutExtension, string systemName, string systemImageFolder)
        {
            return "default.png";
        }

        /// <summary>No-op: the test stub has no cache.</summary>
        public void InvalidateCache()
        {
        }
    }
}