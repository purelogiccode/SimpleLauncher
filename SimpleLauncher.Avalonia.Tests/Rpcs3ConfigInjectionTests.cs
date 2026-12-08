using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.InjectEmulatorConfig;
using SimpleLauncher.Core.Services.SettingsManager;
using YamlDotNet.Serialization;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the RPCS3 YAML configuration injection: creation from the bundled sample,
///     overwriting existing values, adding missing sections and preserving unrelated keys.
/// </summary>
public sealed class Rpcs3ConfigInjectionTests : IDisposable
{
    private readonly IConfiguration _configuration = new ConfigurationBuilder().Build();
    private readonly ICredentialProtector _credentialProtector = TestDependencies.IdentityCredentialProtector();
    private readonly ILogger _logErrors = TestDependencies.Logger().Object;
    private readonly string _testDirectory = Path.Combine(Path.GetTempPath(),
        $"SL_Rpcs3Test_{Guid.NewGuid():N}");

    public Rpcs3ConfigInjectionTests()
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
    public void CreatesConfigFromSampleAndInjectsAllSettings()
    {
        var emuDir = CreateEmulator("RPCS3");
        var configPath = Path.Combine(emuDir, "config.yml");

        var settings = CreateSettings();
        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), settings, Log.Logger);

        Assert.True(File.Exists(configPath));
        var yaml = ReadYaml(configPath);
        AssertSectionValue(yaml, "Core", "PPU Decoder", "Interpreter (static)");
        AssertSectionValue(yaml, "Core", "SPU Decoder", "Recompiler (ASMJIT)");
        AssertSectionValue(yaml, "Video", "Renderer", "OpenGL");
        AssertSectionValue(yaml, "Video", "Resolution", "1920x1080");
        AssertSectionValue(yaml, "Video", "Aspect ratio", "4:3");
        AssertSectionValue(yaml, "Video", "VSync", "true");
        AssertSectionValue(yaml, "Video", "Resolution Scale", "150");
        AssertSectionValue(yaml, "Video", "Anisotropic Filter Override", "8");
        AssertSectionValue(yaml, "Audio", "Renderer", "FAudio");
        AssertSectionValue(yaml, "Audio", "Enable Buffering", "false");
        AssertSectionValue(yaml, "Miscellaneous", "Start games in fullscreen mode", "true");
    }

    [Fact]
    public void OverwritesExistingValuesAndPreservesOtherKeys()
    {
        var emuDir = CreateEmulator("RPCS3");
        var configPath = Path.Combine(emuDir, "config.yml");
        File.WriteAllText(configPath, """
            Core:
              PPU Decoder: Recompiler (LLVM)
              SPU Decoder: Recompiler (LLVM)
              Custom: keep-me
            Video:
              Renderer: Vulkan
            Other:
              Keep: me
            """);

        var settings = CreateSettings();
        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), settings, Log.Logger);

        var yaml = ReadYaml(configPath);
        AssertSectionValue(yaml, "Core", "PPU Decoder", "Interpreter (static)");
        AssertSectionValue(yaml, "Core", "Custom", "keep-me");
        AssertSectionValue(yaml, "Video", "Renderer", "OpenGL");
        AssertSectionValue(yaml, "Other", "Keep", "me");
    }

    [Fact]
    public void AddsMissingSections()
    {
        var emuDir = CreateEmulator("RPCS3");
        var configPath = Path.Combine(emuDir, "config.yml");
        File.WriteAllText(configPath, "Other:\n  Keep: me\n");

        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), CreateSettings(),
            Log.Logger);

        var yaml = ReadYaml(configPath);
        foreach (var section in new[] { "Core", "Video", "Audio", "Miscellaneous" })
            Assert.True(yaml.ContainsKey(section), $"Missing section {section}");
        AssertSectionValue(yaml, "Other", "Keep", "me");
    }

    [Fact]
    public void ReInjectionIsIdempotent()
    {
        var emuDir = CreateEmulator("RPCS3");
        var configPath = Path.Combine(emuDir, "config.yml");
        var settings = CreateSettings();

        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), settings, Log.Logger);
        var afterFirst = File.ReadAllText(configPath);
        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), settings, Log.Logger);

        Assert.Equal(afterFirst, File.ReadAllText(configPath));
    }

    [Fact]
    public void WritesUtf8WithoutBom()
    {
        var emuDir = CreateEmulator("RPCS3");
        var configPath = Path.Combine(emuDir, "config.yml");
        File.WriteAllText(configPath, "Other:\n  Keep: me\n");

        Rpcs3ConfigurationService.InjectSettings(Path.Combine(emuDir, "rpcs3.exe"), CreateSettings(),
            Log.Logger);

        var bytes = File.ReadAllBytes(configPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void InvalidEmulatorPath_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Rpcs3ConfigurationService.InjectSettings("rpcs3.exe", CreateSettings(), Log.Logger));
    }

    private string CreateEmulator(string name)
    {
        var emuDir = Path.Combine(_testDirectory, name);
        Directory.CreateDirectory(emuDir);
        return emuDir;
    }

    private SettingsManagerService CreateSettings()
    {
        var settings = new SettingsManagerService(_configuration, _logErrors, _credentialProtector);
        settings.Rpcs3.PpuDecoder = "Interpreter (static)";
        settings.Rpcs3.SpuDecoder = "Recompiler (ASMJIT)";
        settings.Rpcs3.Renderer = "OpenGL";
        settings.Rpcs3.Resolution = "1920x1080";
        settings.Rpcs3.AspectRatio = "4:3";
        settings.Rpcs3.Vsync = true;
        settings.Rpcs3.ResolutionScale = 150;
        settings.Rpcs3.AnisotropicFilter = 8;
        settings.Rpcs3.AudioRenderer = "FAudio";
        settings.Rpcs3.AudioBuffering = false;
        settings.Rpcs3.StartFullscreen = true;
        return settings;
    }

    private static Dictionary<object, object> ReadYaml(string path)
    {
        var deserializer = new DeserializerBuilder().Build();
        return deserializer.Deserialize<Dictionary<object, object>>(File.ReadAllText(path));
    }

    private static void AssertSectionValue(Dictionary<object, object> yaml, string section, string key,
        string expected)
    {
        Assert.True(yaml.TryGetValue(section, out var sectionObject), $"Missing section {section}");
        var values = Assert.IsAssignableFrom<Dictionary<object, object>>(sectionObject);
        Assert.True(values.TryGetValue(key, out var actual), $"Missing key {section}.{key}");
        Assert.Equal(expected,
            Convert.ToString(actual, System.Globalization.CultureInfo.InvariantCulture), ignoreCase: true);
    }
}
