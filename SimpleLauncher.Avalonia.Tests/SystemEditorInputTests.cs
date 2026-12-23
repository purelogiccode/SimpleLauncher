using SimpleLauncher.Avalonia.Services.SystemEditor;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Unit tests for the pure Edit System input/validation rules extracted from the window
///     code-behind (<see cref="SystemEditorInput" />).
/// </summary>
public class SystemEditorInputTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "SimpleLauncherSystemEditorTests", Guid.NewGuid().ToString("N"));

    public SystemEditorInputTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Temp cleanup best-effort.
        }
    }

    [Fact]
    public void ParseListSplitsOnCommaPipeSemicolonAndTrimsBlankEntries()
    {
        var result = SystemEditorInput.ParseList(" zip , 7z|rar; bin ; ;cue ");

        Assert.Equal(["zip", "7z", "rar", "bin", "cue"], result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" , | ; ")]
    public void ParseListReturnsEmptyForBlankInput(string? text)
    {
        Assert.Empty(SystemEditorInput.ParseList(text));
    }

    [Fact]
    public void MaybeAddBaseFolderPrefixRewritesRelativePathsAndKeepsRootedOrPrefixedPaths()
    {
        var relative = Path.Combine(".", "roms", "NES");
        var prefixed = Path.Combine("%BASEFOLDER%", "roms", "NES");
        var rooted = Path.Combine(Path.GetTempPath(), "roms", "NES");

        Assert.Equal(prefixed, SystemEditorInput.MaybeAddBaseFolderPrefix(relative));
        Assert.Equal(prefixed, SystemEditorInput.MaybeAddBaseFolderPrefix(prefixed));
        Assert.Equal(rooted, SystemEditorInput.MaybeAddBaseFolderPrefix(rooted));
    }

    [Fact]
    public void MaybeAddBaseFolderPrefixLeavesBlankUnchanged()
    {
        Assert.Equal("", SystemEditorInput.MaybeAddBaseFolderPrefix(""));
        Assert.Equal("   ", SystemEditorInput.MaybeAddBaseFolderPrefix("   "));
    }

    [Fact]
    public void NormalizeDefaultFolderConvertsBlankAndDefaultPatternsToPrefixedDefault()
    {
        var expected = Path.Combine("%BASEFOLDER%", "roms", "NES");
        var dottedDefault = Path.Combine(".", "roms", "nes");

        Assert.Equal(expected, SystemEditorInput.NormalizeDefaultFolder("", "roms", "NES"));
        Assert.Equal(expected, SystemEditorInput.NormalizeDefaultFolder(dottedDefault, "roms", "NES"));
        Assert.Equal(expected, SystemEditorInput.NormalizeDefaultFolder(expected.ToLowerInvariant(), "roms", "NES"));
    }

    [Fact]
    public void NormalizeDefaultFolderKeepsCustomFolder()
    {
        var custom = Path.Combine("%BASEFOLDER%", "my-roms", "NES");

        Assert.Equal(custom, SystemEditorInput.NormalizeDefaultFolder(custom, "roms", "NES"));
    }

    [Fact]
    public void ValidatePathsTreatsBlankFieldsAsValid()
    {
        var validation = SystemEditorInput.ValidatePaths("", "", "", "", "", "", "");

        Assert.True(validation.AllValid);
    }

    [Fact]
    public void ValidatePathsDetectsExistingAndMissingFoldersAndEmulatorFiles()
    {
        var existingFolder = Path.Combine(_tempRoot, "roms");
        Directory.CreateDirectory(existingFolder);
        var emulatorPath = Path.Combine(_tempRoot, "emulator.exe");
        File.WriteAllText(emulatorPath, "");
        var missingFolder = Path.Combine(_tempRoot, "missing");
        var missingEmulator = Path.Combine(_tempRoot, "missing.exe");

        var valid = SystemEditorInput.ValidatePaths(existingFolder, existingFolder, emulatorPath,
            emulatorPath, emulatorPath, emulatorPath, emulatorPath);
        Assert.True(valid.AllValid);

        var invalid = SystemEditorInput.ValidatePaths(missingFolder, missingFolder, missingEmulator,
            missingEmulator, missingEmulator, missingEmulator, missingEmulator);
        Assert.False(invalid.IsSystemFolderValid);
        Assert.False(invalid.IsSystemImageFolderValid);
        Assert.False(invalid.IsEmulator1LocationValid);
        Assert.False(invalid.IsEmulator2LocationValid);
        Assert.False(invalid.IsEmulator3LocationValid);
        Assert.False(invalid.IsEmulator4LocationValid);
        Assert.False(invalid.IsEmulator5LocationValid);
        Assert.False(invalid.AllValid);
    }

    [Fact]
    public void RequiresEmulatorPathIsFalseForDirectlyLaunchableFormats()
    {
        Assert.False(SystemEditorInput.RequiresEmulatorPath(["exe"]));
        Assert.False(SystemEditorInput.RequiresEmulatorPath(["bat", "lnk", "url"]));
        Assert.False(SystemEditorInput.RequiresEmulatorPath(["ZIP", "EXE"]));
    }

    [Theory]
    [InlineData("zip", "bin")]
    [InlineData("iso")]
    public void RequiresEmulatorPathIsTrueForRomFormats(params string[] formats)
    {
        Assert.True(SystemEditorInput.RequiresEmulatorPath(formats));
    }

    [Fact]
    public void RequiresEmulatorPathIsTrueWhenNoSearchFormatsAreConfigured()
    {
        Assert.True(SystemEditorInput.RequiresEmulatorPath([]));
    }

    [Fact]
    public void ValidateFormatsToSearchRequiresFormatsAndCompressedArchivesWhenExtracting()
    {
        var required = SystemEditorInput.ValidateFormatsToSearch(" , ", false);
        Assert.Equal(FormatValidationFailure.Required, required.Failure);

        var compressed = SystemEditorInput.ValidateFormatsToSearch("zip, 7Z, rar", true);
        Assert.Equal(FormatValidationFailure.None, compressed.Failure);
        Assert.Equal(["zip", "7Z", "rar"], compressed.Formats);

        var uncompressed = SystemEditorInput.ValidateFormatsToSearch("zip, iso", true);
        Assert.Equal(FormatValidationFailure.MustBeCompressed, uncompressed.Failure);

        var archiveWithoutExtraction = SystemEditorInput.ValidateFormatsToSearch("iso, bin", false);
        Assert.Equal(FormatValidationFailure.None, archiveWithoutExtraction.Failure);
    }

    [Fact]
    public void ValidateFormatsToLaunchRequiresFormatsOnlyWhenExtracting()
    {
        var required = SystemEditorInput.ValidateFormatsToLaunch(" ", true);
        Assert.Equal(FormatValidationFailure.Required, required.Failure);
        Assert.Empty(required.Formats);

        var notExtracting = SystemEditorInput.ValidateFormatsToLaunch("", false);
        Assert.Equal(FormatValidationFailure.None, notExtracting.Failure);

        var launchFormats = SystemEditorInput.ValidateFormatsToLaunch("bin;cue", true);
        Assert.Equal(FormatValidationFailure.None, launchFormats.Failure);
        Assert.Equal(["bin", "cue"], launchFormats.Formats);
    }

    [Fact]
    public void HasMameOrDosBoxEmulatorChecksNameAndExecutableLocation()
    {
        Assert.True(SystemEditorInput.HasMameOrDosBoxEmulator(
        [
            new EmulatorInput("RetroArch", "/usr/bin/retroarch", "", true),
            new EmulatorInput("MAME", "/usr/bin/mame", "", true)
        ]));
        Assert.True(SystemEditorInput.HasMameOrDosBoxEmulator(
        [
            new EmulatorInput("Arcade", @"C:\emus\mame64.exe", "", true)
        ]));
        Assert.True(SystemEditorInput.HasMameOrDosBoxEmulator(
        [
            new EmulatorInput("PC", @"C:\dosbox\dosbox.exe", "", true)
        ]));
        Assert.False(SystemEditorInput.HasMameOrDosBoxEmulator(
        [
            new EmulatorInput("RetroArch", "/usr/bin/retroarch", "", true),
            // Behavior preserved: an unnamed row does not count even if its path mentions MAME.
            new EmulatorInput("", "/usr/bin/mame", "", true)
        ]));
    }

    [Fact]
    public void BuildEmulatorsSkipsBlankRowsAndPreservesOrderAndNotifications()
    {
        var result = SystemEditorInput.BuildEmulators(
        [
            new EmulatorInput("RetroArch", "/usr/bin/retroarch", "-f", true),
            new EmulatorInput("", "", "", false),
            new EmulatorInput("MAME", "/usr/bin/mame", "", false)
        ]);

        Assert.Equal(EmulatorBuildFailure.None, result.Failure);
        Assert.Collection(result.Emulators,
            first =>
            {
                Assert.Equal("RetroArch", first.EmulatorName);
                Assert.Equal("-f", first.EmulatorParameters);
                Assert.True(first.ReceiveANotificationOnEmulatorError);
            },
            second =>
            {
                Assert.Equal("MAME", second.EmulatorName);
                Assert.False(second.ReceiveANotificationOnEmulatorError);
            });
    }

    [Fact]
    public void BuildEmulatorsReportsMissingRequiredNameForLaterRow()
    {
        var result = SystemEditorInput.BuildEmulators(
        [
            new EmulatorInput("RetroArch", "/usr/bin/retroarch", "", true),
            new EmulatorInput("", "/usr/bin/other", "", true)
        ]);

        Assert.Equal(EmulatorBuildFailure.NameRequired, result.Failure);
        Assert.Equal(2, result.FailureEmulatorNumber);
        Assert.Empty(result.Emulators);
    }

    [Fact]
    public void BuildEmulatorsReportsDuplicateNames()
    {
        var result = SystemEditorInput.BuildEmulators(
        [
            new EmulatorInput("RetroArch", "/usr/bin/retroarch", "", true),
            new EmulatorInput("RetroArch", "/usr/bin/retroarch2", "", true)
        ]);

        Assert.Equal(EmulatorBuildFailure.DuplicateName, result.Failure);
        Assert.Equal(2, result.FailureEmulatorNumber);
        Assert.Equal("RetroArch", result.FailureEmulatorName);
    }

    [Fact]
    public void TryResolveSystemImagePathRejectsTraversalOutsideImagesDirectory()
    {
        var imagesDir = Path.Combine(_tempRoot, "images", "systems");
        Directory.CreateDirectory(imagesDir);

        var valid = SystemEditorInput.TryResolveSystemImagePath(imagesDir, "nes", ".png");
        Assert.Equal(Path.Combine(imagesDir, "nes.png"), valid);

        var escaped = SystemEditorInput.TryResolveSystemImagePath(imagesDir, "../evil", ".png");
        Assert.Null(escaped);
    }
}
