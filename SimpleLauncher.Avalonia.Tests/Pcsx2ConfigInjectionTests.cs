using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.InjectEmulatorConfig;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the PCSX2 configuration injection service in portable mode (the only mode that
///     can be exercised without touching the user's Documents folder): section/key updates,
///     creation of missing sections, preservation of unrelated content, UTF-8 output and
///     idempotent re-injection.
/// </summary>
public sealed class Pcsx2ConfigInjectionTests : IDisposable
{
    private readonly IConfiguration _configuration = new ConfigurationBuilder().Build();
    private readonly ICredentialProtector _credentialProtector = TestDependencies.IdentityCredentialProtector();
    private readonly ILogger _logErrors = TestDependencies.Logger().Object;
    private readonly string _testDirectory = Path.Combine(Path.GetTempPath(),
        $"SL_Pcsx2Test_{Guid.NewGuid():N}");

    public Pcsx2ConfigInjectionTests()
    {
        TestEnvironment.EnsurePortableSettings();
        Directory.CreateDirectory(_testDirectory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testDirectory, true);
        }
        catch
        {
            // best effort
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void PortableMode_UpdatesAllSectionsAndPreservesUnrelatedContent()
    {
        var emuDir = CreatePortableEmulator("PCSX2");
        var configPath = Path.Combine(emuDir, "inis", "PCSX2.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        File.WriteAllText(configPath, """
            [UI]
            StartFullscreen = false
            Theme = dark

            [EmuCore/GS]
            Renderer = 3
            UpscaleMultiplier = 1

            [Other]
            Keep = me
            """);

        var settings = CreateSettings();
        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), settings, Log.Logger);

        var lines = File.ReadAllLines(configPath);
        Assert.Contains("StartFullscreen = true", lines, StringComparer.Ordinal);
        Assert.Contains("Theme = dark", lines, StringComparer.Ordinal);
        Assert.Contains("Renderer = 14", lines, StringComparer.Ordinal);
        Assert.Contains("upscale_multiplier = 4", lines, StringComparer.Ordinal);
        Assert.Contains("AspectRatio = 4:3", lines, StringComparer.Ordinal);
        Assert.Contains("VsyncEnable = true", lines, StringComparer.Ordinal);
        Assert.Contains("FinalVolume = 55", lines, StringComparer.Ordinal);
        Assert.Contains("Enabled = true", lines, StringComparer.Ordinal);
        Assert.Contains("Hardcore = false", lines, StringComparer.Ordinal);
        Assert.Contains("EnableCheats = true", lines, StringComparer.Ordinal);
        Assert.Contains("EnableWideScreenPatches = false", lines, StringComparer.Ordinal);
        Assert.Contains("Keep = me", lines, StringComparer.Ordinal);
    }

    [Fact]
    public void PortableMode_CreatesMissingSections()
    {
        var emuDir = CreatePortableEmulator("PCSX2");
        var configPath = Path.Combine(emuDir, "inis", "PCSX2.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        File.WriteAllText(configPath, "[Other]\nKeep = me\n");

        var settings = CreateSettings();
        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), settings, Log.Logger);

        var lines = File.ReadAllLines(configPath);
        foreach (var section in new[] { "[UI]", "[EmuCore]", "[EmuCore/GS]", "[SPU2/Mixing]", "[Achievements]" })
            Assert.Contains(section, lines, StringComparer.Ordinal);
    }

    [Fact]
    public void PortableMode_UsesASampleWhenTheConfigIsMissing()
    {
        var emuDir = CreatePortableEmulator("PCSX2");

        var settings = CreateSettings();
        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), settings, Log.Logger);

        var configPath = Path.Combine(emuDir, "inis", "PCSX2.ini");
        Assert.True(File.Exists(configPath));
        var lines = File.ReadAllLines(configPath);
        Assert.Contains("StartFullscreen = true", lines, StringComparer.Ordinal);
        Assert.Contains("Renderer = 14", lines, StringComparer.Ordinal);
    }

    [Fact]
    public void PortableMode_ReInjectionIsIdempotent()
    {
        var emuDir = CreatePortableEmulator("PCSX2");
        var configPath = Path.Combine(emuDir, "inis", "PCSX2.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        File.WriteAllText(configPath, "[UI]\nStartFullscreen = false\n");

        var settings = CreateSettings();
        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), settings, Log.Logger);
        var afterFirst = File.ReadAllText(configPath);

        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), settings, Log.Logger);

        Assert.Equal(afterFirst, File.ReadAllText(configPath));
        var lines = File.ReadAllLines(configPath);
        Assert.Equal(1, lines.Count(line => line.StartsWith("StartFullscreen", StringComparison.Ordinal)));
        Assert.Equal(1, lines.Count(line => line.Equals("[UI]", StringComparison.Ordinal)));
    }

    [Fact]
    public void PortableMode_WritesUtf8WithoutBom()
    {
        var emuDir = CreatePortableEmulator("PCSX2");
        var configPath = Path.Combine(emuDir, "inis", "PCSX2.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        File.WriteAllText(configPath, "[UI]\nStartFullscreen = false\n");

        Pcsx2ConfigurationService.InjectSettings(Path.Combine(emuDir, "pcsx2.exe"), CreateSettings(),
            Log.Logger);

        var bytes = File.ReadAllBytes(configPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void InvalidEmulatorPath_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Pcsx2ConfigurationService.InjectSettings("PCSX2.exe", CreateSettings(), Log.Logger));
    }

    private string CreatePortableEmulator(string name)
    {
        var emuDir = Path.Combine(_testDirectory, name);
        Directory.CreateDirectory(emuDir);
        File.WriteAllText(Path.Combine(emuDir, "portable.ini"), "");
        return emuDir;
    }

    private SettingsManagerService CreateSettings()
    {
        var settings = new SettingsManagerService(_configuration, _logErrors, _credentialProtector);
        settings.Pcsx2.StartFullscreen = true;
        settings.Pcsx2.EnableCheats = true;
        settings.Pcsx2.EnableWidescreenPatches = false;
        settings.Pcsx2.Renderer = 14;
        settings.Pcsx2.UpscaleMultiplier = 4;
        settings.Pcsx2.AspectRatio = "4:3";
        settings.Pcsx2.Vsync = true;
        settings.Pcsx2.Volume = 55;
        settings.Pcsx2.AchievementsEnabled = true;
        settings.Pcsx2.AchievementsHardcore = false;
        return settings;
    }
}
