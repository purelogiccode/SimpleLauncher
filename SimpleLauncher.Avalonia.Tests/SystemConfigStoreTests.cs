using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the JSON persistence model used for system configurations in the unified
///     settings database: full round-trip, fallback names, corrupt blobs and defaults.
/// </summary>
public class SystemConfigStoreTests
{
    [Fact]
    public void Serialize_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SystemConfigStore.Serialize(null!));
    }

    [Fact]
    public void RoundTrip_PreservesEveryField()
    {
        var original = new SystemManagerConfig
        {
            SystemName = "Nintendo NES",
            SystemFolders = [@"C:\roms\nes", @"D:\backup\nes"],
            SystemImageFolder = @"C:\images\nes",
            FileFormatsToSearch = ["nes", "zip"],
            FileFormatsToLaunch = ["nes"],
            ExtractFileBeforeLaunch = true,
            GroupByFolder = true,
            DisableRecursiveSearch = true,
            Emulators =
            [
                new Emulator
                {
                    EmulatorName = "Mesen",
                    EmulatorLocation = @"C:\emulators\mesen\mesen.exe",
                    EmulatorParameters = "\"%ROM%\"",
                    ReceiveANotificationOnEmulatorError = false,
                    ImagePackDownloadLink = "https://example.com/1.zip",
                    ImagePackDownloadLink2 = "https://example.com/2.zip",
                    ImagePackDownloadLink3 = "https://example.com/3.zip",
                    ImagePackDownloadLink4 = "https://example.com/4.zip",
                    ImagePackDownloadLink5 = "https://example.com/5.zip",
                    ImagePackDownloadExtractPath = @"C:\images\packs"
                }
            ]
        };

        var json = SystemConfigStore.Serialize(original);
        var loaded = SystemConfigStore.Deserialize("ignored", json);

        Assert.NotNull(loaded);
        Assert.Equal(original.SystemName, loaded.SystemName);
        Assert.Equal(original.SystemFolders, loaded.SystemFolders);
        Assert.Equal(original.SystemImageFolder, loaded.SystemImageFolder);
        Assert.Equal(original.FileFormatsToSearch, loaded.FileFormatsToSearch);
        Assert.Equal(original.FileFormatsToLaunch, loaded.FileFormatsToLaunch);
        Assert.Equal(original.ExtractFileBeforeLaunch, loaded.ExtractFileBeforeLaunch);
        Assert.Equal(original.GroupByFolder, loaded.GroupByFolder);
        Assert.Equal(original.DisableRecursiveSearch, loaded.DisableRecursiveSearch);
        var emulator = Assert.Single(loaded.Emulators);
        var originalEmulator = Assert.Single(original.Emulators);
        Assert.Equal(originalEmulator.EmulatorName, emulator.EmulatorName);
        Assert.Equal(originalEmulator.EmulatorLocation, emulator.EmulatorLocation);
        Assert.Equal(originalEmulator.EmulatorParameters, emulator.EmulatorParameters);
        Assert.Equal(originalEmulator.ReceiveANotificationOnEmulatorError,
            emulator.ReceiveANotificationOnEmulatorError);
        Assert.Equal(originalEmulator.ImagePackDownloadLink, emulator.ImagePackDownloadLink);
        Assert.Equal(originalEmulator.ImagePackDownloadLink2, emulator.ImagePackDownloadLink2);
        Assert.Equal(originalEmulator.ImagePackDownloadLink3, emulator.ImagePackDownloadLink3);
        Assert.Equal(originalEmulator.ImagePackDownloadLink4, emulator.ImagePackDownloadLink4);
        Assert.Equal(originalEmulator.ImagePackDownloadLink5, emulator.ImagePackDownloadLink5);
        Assert.Equal(originalEmulator.ImagePackDownloadExtractPath, emulator.ImagePackDownloadExtractPath);
    }

    [Fact]
    public void Deserialize_UsesTheDatabaseKeyWhenTheBlobHasNoName()
    {
        var json = """{"SystemFolders":["/roms"]}""";

        var loaded = SystemConfigStore.Deserialize("Nintendo SNES", json);

        Assert.NotNull(loaded);
        Assert.Equal("Nintendo SNES", loaded.SystemName);
        Assert.Equal(new[] { "/roms" }, loaded.SystemFolders);
    }

    [Fact]
    public void Deserialize_PrefersTheNameStoredInTheBlob()
    {
        var json = """{"SystemName":"Renamed System"}""";

        var loaded = SystemConfigStore.Deserialize("Database Key", json);

        Assert.NotNull(loaded);
        Assert.Equal("Renamed System", loaded.SystemName);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("\"string\"")]
    public void Deserialize_CorruptJson_ReturnsNull(string json)
    {
        Assert.Null(SystemConfigStore.Deserialize("NES", json));
    }

    [Fact]
    public void Deserialize_NoUsableName_ReturnsNull()
    {
        Assert.Null(SystemConfigStore.Deserialize("", """{"SystemFolders":["/roms"]}"""));
        Assert.Null(SystemConfigStore.Deserialize("   ", """{"SystemFolders":["/roms"]}"""));
    }

    [Fact]
    public void Deserialize_MissingOptionalFields_UsesSafeDefaults()
    {
        var loaded = SystemConfigStore.Deserialize("NES", """{"SystemName":"NES"}""");

        Assert.NotNull(loaded);
        Assert.Empty(loaded.SystemFolders);
        Assert.Empty(loaded.FileFormatsToSearch);
        Assert.Empty(loaded.FileFormatsToLaunch);
        Assert.Empty(loaded.Emulators);
        Assert.Equal("", loaded.SystemImageFolder);
        Assert.False(loaded.ExtractFileBeforeLaunch);
        Assert.False(loaded.GroupByFolder);
        Assert.False(loaded.DisableRecursiveSearch);
    }

    [Fact]
    public void Deserialize_UnknownProperties_AreIgnored()
    {
        var json = """{"SystemName":"NES","UnknownProperty":{"nested":true}}""";

        var loaded = SystemConfigStore.Deserialize("ignored", json);

        Assert.NotNull(loaded);
        Assert.Equal("NES", loaded.SystemName);
    }

    [Fact]
    public void Deserialize_IsCaseInsensitive()
    {
        var json = """{"systemname":"NES","systemfolders":["/roms"]}""";

        var loaded = SystemConfigStore.Deserialize("ignored", json);

        Assert.NotNull(loaded);
        Assert.Equal("NES", loaded.SystemName);
        Assert.Equal(new[] { "/roms" }, loaded.SystemFolders);
    }

    [Fact]
    public void Deserialize_EmulatorDefaultsNotificationToTrue()
    {
        var json = """{"SystemName":"NES","Emulators":[{"EmulatorName":"Mesen"}]}""";

        var loaded = SystemConfigStore.Deserialize("ignored", json);

        Assert.NotNull(loaded);
        var emulator = Assert.Single(loaded.Emulators);
        Assert.True(emulator.ReceiveANotificationOnEmulatorError);
        Assert.Equal("Mesen", emulator.EmulatorName);
    }

    [Fact]
    public void Serialize_ProducesCompactJson()
    {
        var json = SystemConfigStore.Serialize(new SystemManagerConfig { SystemName = "NES" });

        Assert.DoesNotContain("\n", json);
        Assert.StartsWith("{", json, StringComparison.Ordinal);
        Assert.EndsWith("}", json, StringComparison.Ordinal);
    }
}
