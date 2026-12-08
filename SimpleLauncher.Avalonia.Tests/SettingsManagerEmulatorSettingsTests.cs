using System.Reflection;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.SettingsManager.EmulatorSettings;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the emulator-settings surface of the settings manager: exposure of every
///     settings type, the JSON export/import pipeline used by the unified database and
///     corrupt/missing blob handling.
/// </summary>
public class SettingsManagerEmulatorSettingsTests
{
    private static readonly PropertyInfo[] EmulatorSettingsProperties =
        typeof(SettingsManagerService).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static property => typeof(IEmulatorSettings).IsAssignableFrom(property.PropertyType))
            .OrderBy(static property => property.Name, StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void SettingsManager_ExposesEveryEmulatorSettingsType()
    {
        var settingsTypes = typeof(IEmulatorSettings).Assembly.GetTypes()
            .Where(static type => type is { IsClass: true, IsAbstract: false } &&
                                  typeof(IEmulatorSettings).IsAssignableFrom(type))
            .ToList();

        Assert.Equal(21, EmulatorSettingsProperties.Length);
        Assert.Equal(settingsTypes.Count, EmulatorSettingsProperties.Length);
        foreach (var type in settingsTypes)
            Assert.Contains(EmulatorSettingsProperties, property => property.PropertyType == type);
    }

    [Fact]
    public void SettingsManager_EmulatorSettingsStartAtTheirDefaults()
    {
        var settings = CreateSettings();

        foreach (var property in EmulatorSettingsProperties)
        {
            var exposed = (IEmulatorSettings)property.GetValue(settings)!;
            var pristine = (IEmulatorSettings)Activator.CreateInstance(property.PropertyType)!;
            foreach (var valueProperty in WritableProperties(property.PropertyType))
            {
                Assert.True(Equals(valueProperty.GetValue(pristine), valueProperty.GetValue(exposed)),
                    $"{property.Name}.{valueProperty.Name} is not at its default");
            }
        }
    }

    [Fact]
    public void ExportEmulatorSettings_ReturnsOneBlobPerType()
    {
        var settings = CreateSettings();

        var blobs = settings.ExportEmulatorSettings();

        Assert.Equal(EmulatorSettingsProperties.Length, blobs.Count);
        foreach (var property in EmulatorSettingsProperties)
        {
            Assert.True(blobs.TryGetValue(property.Name, out var json), $"Missing blob for {property.Name}");
            Assert.StartsWith("{", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ExportImport_RoundTripsEveryEmulatorSettingsType()
    {
        var source = CreateSettings();
        foreach (var serviceProperty in EmulatorSettingsProperties)
        {
            var instance = (IEmulatorSettings)serviceProperty.GetValue(source)!;
            foreach (var property in WritableProperties(serviceProperty.PropertyType))
                property.SetValue(instance, CreateTestValue(property));
        }

        var target = CreateSettings();
        target.ImportEmulatorSettings(source.ExportEmulatorSettings());

        foreach (var serviceProperty in EmulatorSettingsProperties)
        {
            var expected = (IEmulatorSettings)serviceProperty.GetValue(source)!;
            var actual = (IEmulatorSettings)serviceProperty.GetValue(target)!;
            foreach (var property in WritableProperties(serviceProperty.PropertyType))
            {
                Assert.True(Equals(property.GetValue(expected), property.GetValue(actual)),
                    $"{serviceProperty.Name}.{property.Name} did not survive export/import");
            }
        }
    }

    [Fact]
    public void ImportEmulatorSettings_MissingKeys_KeepTheCurrentValues()
    {
        var settings = CreateSettings();
        settings.Dolphin.GfxBackend = "CustomBackend";
        var before = settings.Dolphin.GfxBackend;

        settings.ImportEmulatorSettings(new Dictionary<string, string>(StringComparer.Ordinal));

        Assert.Equal(before, settings.Dolphin.GfxBackend);
    }

    [Fact]
    public void ImportEmulatorSettings_CorruptBlob_KeepsTheDefaults()
    {
        var settings = CreateSettings();
        var before = settings.Pcsx2.Renderer;

        settings.ImportEmulatorSettings(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Pcsx2"] = "this is not json"
        });

        Assert.Equal(before, settings.Pcsx2.Renderer);
    }

    [Fact]
    public void ImportEmulatorSettings_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CreateSettings().ImportEmulatorSettings(null!));
    }

    [Fact]
    public void ImportEmulatorSettings_OnlyAppliesPresentBlobs()
    {
        var source = CreateSettings();
        source.Dolphin.GfxBackend = "D3D12";
        source.Flycast.Fullscreen = true;
        var blobs = source.ExportEmulatorSettings();

        var target = CreateSettings();
        target.ImportEmulatorSettings(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Dolphin"] = blobs["Dolphin"]
        });

        Assert.Equal("D3D12", target.Dolphin.GfxBackend);
        Assert.False(target.Flycast.Fullscreen);
    }

    private static SettingsManagerService CreateSettings()
    {
        TestEnvironment.EnsurePortableSettings();
        var configuration = new ConfigurationBuilder().Build();
        return new SettingsManagerService(configuration, TestDependencies.Logger().Object,
            TestDependencies.IdentityCredentialProtector());
    }

    private static IEnumerable<PropertyInfo> WritableProperties(Type type)
    {
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static property => property.CanRead && property.CanWrite &&
                                     property.GetIndexParameters().Length == 0)
            .Where(static property => property.PropertyType == typeof(bool) ||
                                     property.PropertyType == typeof(int) ||
                                     property.PropertyType == typeof(string) ||
                                     property.PropertyType == typeof(double));
    }

    private static object CreateTestValue(PropertyInfo property)
    {
        var current = property.GetValue(Activator.CreateInstance(property.DeclaringType!)!);
        if (property.PropertyType == typeof(bool)) return !(bool)current!;
        if (property.PropertyType == typeof(int)) return (int)current! + 3;
        if (property.PropertyType == typeof(double)) return (double)current! + 0.25;
        return string.Equals(property.Name, "InputSystem", StringComparison.Ordinal)
            ? "dinput"
            : "test-value";
    }
}
