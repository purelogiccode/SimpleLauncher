using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager.EmulatorSettings;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the JSON blobs persisted in the unified EmulatorSettings table: round-trip of
///     every emulator settings class, case-insensitive property matching and corrupt-data
///     handling.
/// </summary>
public class EmulatorSettingsJsonTests
{
    private static readonly Type[] SettingsTypes = typeof(IEmulatorSettings).Assembly.GetTypes()
        .Where(static type => type is { IsClass: true, IsAbstract: false } &&
                              typeof(IEmulatorSettings).IsAssignableFrom(type))
        .OrderBy(static type => type.Name, StringComparer.Ordinal)
        .ToArray();

    [Fact]
    public void AllSettingsTypes_RoundTripThroughJson()
    {
        foreach (var type in SettingsTypes)
        {
            var original = (IEmulatorSettings)Activator.CreateInstance(type)!;
            foreach (var property in WritableProperties(type))
                property.SetValue(original, CreateTestValue(property));

            var json = Serialize(type, original);
            var loaded = Deserialize(type, json);

            Assert.NotNull(loaded);
            foreach (var property in WritableProperties(type))
            {
                Assert.True(Equals(property.GetValue(original), property.GetValue(loaded)),
                    $"{type.Name}.{property.Name} did not survive the JSON round-trip");
            }
        }
    }

    [Fact]
    public void Deserialize_IsCaseInsensitive()
    {
        var json = """{"renderer":7,"startfullscreen":true}""";

        var settings = EmulatorSettingsJson.Deserialize<Pcsx2Settings>(json);

        Assert.NotNull(settings);
        Assert.Equal(7, settings.Renderer);
        Assert.True(settings.StartFullscreen);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("\"a string\"")]
    [InlineData("null")]
    public void Deserialize_CorruptOrWrongShapeJson_ReturnsNull(string json)
    {
        Assert.Null(EmulatorSettingsJson.Deserialize<Pcsx2Settings>(json));
    }

    [Fact]
    public void Deserialize_UnknownProperties_AreIgnored()
    {
        var json = """{"Renderer":7,"PropertyThatDoesNotExist":42}""";

        var settings = EmulatorSettingsJson.Deserialize<Pcsx2Settings>(json);

        Assert.NotNull(settings);
        Assert.Equal(7, settings.Renderer);
    }

    [Fact]
    public void Serialize_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => EmulatorSettingsJson.Serialize<Pcsx2Settings>(null!));
    }

    [Fact]
    public void Serialize_ProducesCompactJson()
    {
        var json = EmulatorSettingsJson.Serialize(new Pcsx2Settings());

        Assert.DoesNotContain("\n", json);
        Assert.DoesNotContain("\n  ", json);
        Assert.StartsWith("{", json, StringComparison.Ordinal);
        Assert.EndsWith("}", json, StringComparison.Ordinal);
    }

    private static string Serialize(Type type, object value)
    {
        var method = typeof(EmulatorSettingsJson)
            .GetMethods()
            .Single(candidate => string.Equals(candidate.Name,
                                     nameof(EmulatorSettingsJson.Serialize), StringComparison.Ordinal) &&
                                 candidate.IsGenericMethodDefinition);
        return (string)method.MakeGenericMethod(type).Invoke(null, [value])!;
    }

    private static object? Deserialize(Type type, string json)
    {
        var method = typeof(EmulatorSettingsJson)
            .GetMethods()
            .Single(candidate => string.Equals(candidate.Name,
                                     nameof(EmulatorSettingsJson.Deserialize), StringComparison.Ordinal) &&
                                 candidate.IsGenericMethodDefinition);
        return method.MakeGenericMethod(type).Invoke(null, [json, null]);
    }

    private static IEnumerable<System.Reflection.PropertyInfo> WritableProperties(Type type)
    {
        return type.GetProperties()
            .Where(static property => property.CanRead && property.CanWrite &&
                                     property.GetIndexParameters().Length == 0)
            .Where(static property => property.PropertyType == typeof(bool) ||
                                     property.PropertyType == typeof(int) ||
                                     property.PropertyType == typeof(string) ||
                                     property.PropertyType == typeof(double));
    }

    private static object CreateTestValue(System.Reflection.PropertyInfo property)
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
