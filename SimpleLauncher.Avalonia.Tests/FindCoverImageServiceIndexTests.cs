using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.FindCoverImage;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Behaviour tests for the cover-folder index: exact/stripped/fuzzy matching must keep working,
///     and changes made on disk (the user drops new games/covers into the folder) must be picked up
///     without restarting the app.
/// </summary>
public sealed class FindCoverImageServiceIndexTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(),
        "sl_findcover_" + Guid.NewGuid().ToString("N"));

    public FindCoverImageServiceIndexTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void ExactMatch_PrefersConfiguredExtensionOrder()
    {
        File.WriteAllText(Path.Combine(_folder, "Game.jpg"), "x");
        File.WriteAllText(Path.Combine(_folder, "Game.png"), "x");

        var service = CreateService([".png", ".jpg"]);
        Assert.Equal(Path.Combine(_folder, "Game.png"), service.FindCoverImagePath("Game", "Test", _folder));

        var jpgFirst = CreateService([".jpg", ".png"]);
        Assert.Equal(Path.Combine(_folder, "Game.jpg"), jpgFirst.FindCoverImagePath("Game", "Test", _folder));
    }

    [Fact]
    public void AnnotationStrippedMatch_FindsAnnotatedCover()
    {
        File.WriteAllText(Path.Combine(_folder, "Game (USA) (En).png"), "x");

        var service = CreateService();
        Assert.Equal(Path.Combine(_folder, "Game (USA) (En).png"),
            service.FindCoverImagePath("Game (Europe)", "Test", _folder));
    }

    [Fact]
    public void AnnotatedCover_MatchesUnannotatedRomName()
    {
        File.WriteAllText(Path.Combine(_folder, "Game (USA) (En).png"), "x");

        var service = CreateService();
        Assert.Equal(Path.Combine(_folder, "Game (USA) (En).png"),
            service.FindCoverImagePath("Game", "Test", _folder));
    }

    [Fact]
    public void FuzzyMatch_FindsMisspelledCover()
    {
        File.WriteAllText(Path.Combine(_folder, "Super Mario Bros.png"), "x");

        var settings = CreateSettings(enableFuzzyMatching: true);
        var service = new FindCoverImageService(CreateConfiguration(null), settings);

        Assert.Equal(Path.Combine(_folder, "Super Mario Bros.png"),
            service.FindCoverImagePath("Super Mario Bro", "Test", _folder));
    }

    [Fact]
    public void NewCoverAddedAfterFirstLookup_IsFoundWithoutRestart()
    {
        var service = CreateService();

        // First lookup indexes the empty folder.
        Assert.NotEqual(Path.Combine(_folder, "Late Game.png"),
            service.FindCoverImagePath("Late Game", "Test", _folder), StringComparer.Ordinal);

        File.WriteAllText(Path.Combine(_folder, "Late Game.png"), "x");

        // Force a distinguishable directory timestamp: some filesystems have coarse mtime
        // granularity, but the production code reacts to any timestamp change.
        Directory.SetLastWriteTimeUtc(_folder, DateTime.UtcNow.AddSeconds(5));

        Assert.Equal(Path.Combine(_folder, "Late Game.png"),
            service.FindCoverImagePath("Late Game", "Test", _folder));
    }

    [Fact]
    public void FuzzyMatch_WhenScopeDisallowsIt_FallsBackToDefault()
    {
        File.WriteAllText(Path.Combine(_folder, "Super Mario Bros.png"), "x");

        var settings = CreateSettings(enableFuzzyMatching: true);
        var service = new FindCoverImageService(CreateConfiguration(null), settings);

        var result = service.FindCoverImagePath("Super Mario Bro", "Test", _folder,
            allowFuzzyMatching: false);

        Assert.NotEqual(Path.Combine(_folder, "Super Mario Bros.png"), result, StringComparer.Ordinal);
    }

    [Fact]
    public void LargeFolder_FuzzyMatch_UsesLengthWindowAndFindsCover()
    {
        // Above the 2000-file threshold fuzzy matching selects candidates from the sorted
        // first-character bucket; exercise that path with a realistic folder size.
        for (var i = 0; i < 2001; i++)
            File.WriteAllText(Path.Combine(_folder, $"S{i:D4}.png"), "x");
        File.WriteAllText(Path.Combine(_folder, "Super Mario Bros.png"), "x");

        var settings = CreateSettings(enableFuzzyMatching: true);
        var service = new FindCoverImageService(CreateConfiguration(null), settings);

        Assert.Equal(Path.Combine(_folder, "Super Mario Bros.png"),
            service.FindCoverImagePath("Super Mario Bro", "Test", _folder));
    }

    [Fact]
    public void FuzzyMatch_CachedResultStillHonorsCurrentThreshold()
    {
        File.WriteAllText(Path.Combine(_folder, "Super Mario Bros.png"), "x");

        var settings = CreateSettings(enableFuzzyMatching: true);
        settings.FuzzyMatchingThreshold = 0.8;
        var service = new FindCoverImageService(CreateConfiguration(null), settings);

        var cover = Path.Combine(_folder, "Super Mario Bros.png");
        Assert.Equal(cover, service.FindCoverImagePath("Super Mario Bro", "Test", _folder));

        // The cached best match stores its similarity, so raising the threshold must
        // reject it without rebuilding the folder index.
        settings.FuzzyMatchingThreshold = 1.0;
        Assert.NotEqual(cover, service.FindCoverImagePath("Super Mario Bro", "Test", _folder),
            StringComparer.Ordinal);
    }

    [Fact]
    public void FuzzyMiss_IsRetriedAfterFolderChanges()
    {
        var settings = CreateSettings(enableFuzzyMatching: true);
        var service = new FindCoverImageService(CreateConfiguration(null), settings);

        // First lookup caches a failed fuzzy scan for this name.
        Assert.NotEqual(Path.Combine(_folder, "Super Mario Bros.png"),
            service.FindCoverImagePath("Super Mario Bro", "Test", _folder), StringComparer.Ordinal);

        File.WriteAllText(Path.Combine(_folder, "Super Mario Bros.png"), "x");
        Directory.SetLastWriteTimeUtc(_folder, DateTime.UtcNow.AddSeconds(5));

        Assert.Equal(Path.Combine(_folder, "Super Mario Bros.png"),
            service.FindCoverImagePath("Super Mario Bro", "Test", _folder));
    }

    [Fact]
    public void InvalidateCache_DropsIndexedFolder()
    {
        File.WriteAllText(Path.Combine(_folder, "Game.png"), "x");
        var service = CreateService();
        Assert.Equal(Path.Combine(_folder, "Game.png"), service.FindCoverImagePath("Game", "Test", _folder));

        File.Delete(Path.Combine(_folder, "Game.png"));
        service.InvalidateCache();

        // No cover and no default.png: falls back to the global default image path.
        var result = service.FindCoverImagePath("Game", "Test", _folder);
        Assert.Equal(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", "default.png"), result);
    }

    [Fact]
    public void MissingCover_UsesSystemDefaultImage()
    {
        File.WriteAllText(Path.Combine(_folder, "default.png"), "x");
        var service = CreateService();

        Assert.Equal(Path.Combine(_folder, "default.png"),
            service.FindCoverImagePath("No Such Game", "Test", _folder));
    }

    private FindCoverImageService CreateService(string[]? extensions = null)
    {
        var configuration = CreateConfiguration(extensions);
        var settings = CreateSettings(enableFuzzyMatching: false);
        return new FindCoverImageService(configuration, settings);
    }

    private SettingsManagerService CreateSettings(bool enableFuzzyMatching)
    {
        var settings = new SettingsManagerService(CreateConfiguration(null),
            new Mock<ILogger>().Object, new Mock<ICredentialProtector>().Object)
        {
            EnableFuzzyMatching = enableFuzzyMatching,
            EnableAnnotationStripping = true
        };
        return settings;
    }

    private static IConfiguration CreateConfiguration(string[]? extensions)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (extensions is not null)
        {
            for (var index = 0; index < extensions.Length; index++)
                values[$"ImageExtensions:{index}"] = extensions[index];
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}