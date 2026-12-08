using System.Reflection;
using System.Xml.Linq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager.EmulatorSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Reflection-driven coverage for every emulator settings class: XML round-trip of all
///     writable properties, CopyFrom completeness, ResetDefaults completeness, the section
///     name convention and the shared "show settings before launch" default.
/// </summary>
public class EmulatorSettingsReflectionTests
{
    private static readonly Type[] SettingsTypes = typeof(IEmulatorSettings).Assembly.GetTypes()
        .Where(static type => type is { IsClass: true, IsAbstract: false } &&
                              typeof(IEmulatorSettings).IsAssignableFrom(type))
        .OrderBy(static type => type.Name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>Properties with constrained values that reject the generic test string.</summary>
    private static readonly Dictionary<string, object> TestValueOverrides = new(StringComparer.Ordinal)
    {
        ["SupermodelSettings.InputSystem"] = "dinput"
    };

    [Fact]
    public void SettingsTypes_AreDiscovered()
    {
        Assert.Equal(21, SettingsTypes.Length);
        Assert.All(SettingsTypes, type => Assert.Contains(typeof(IEmulatorSettings), type.GetInterfaces()));
    }

    [Fact]
    public void SettingsTypes_HaveADefaultConstructor()
    {
        Assert.All(SettingsTypes, type => Assert.NotNull(type.GetConstructor(Type.EmptyTypes)));
    }

    [Fact]
    public void AllSettingsTypes_RoundTripEveryWritableProperty()
    {
        foreach (var type in SettingsTypes)
        {
            var original = (IEmulatorSettings)Activator.CreateInstance(type)!;
            var expected = new Dictionary<PropertyInfo, object>();
            foreach (var property in WritableProperties(type))
            {
                var value = CreateTestValue(property);
                property.SetValue(original, value);
                expected[property] = value;
            }

            var loaded = (IEmulatorSettings)Activator.CreateInstance(type)!;
            loaded.LoadFromXml(new XElement("Settings", original.ToXElement()));

            foreach (var (property, value) in expected)
            {
                Assert.True(Equals(value, property.GetValue(loaded)),
                    $"{type.Name}.{property.Name}: expected {value}, got {property.GetValue(loaded)}");
            }
        }
    }

    [Fact]
    public void AllSettingsTypes_CopyFromCopiesEveryProperty()
    {
        foreach (var type in SettingsTypes)
        {
            var original = (IEmulatorSettings)Activator.CreateInstance(type)!;
            foreach (var property in WritableProperties(type))
                property.SetValue(original, CreateTestValue(property));

            var copy = (IEmulatorSettings)Activator.CreateInstance(type)!;
            copy.CopyFrom(original);

            foreach (var property in WritableProperties(type))
            {
                Assert.True(Equals(property.GetValue(original), property.GetValue(copy)),
                    $"{type.Name}.{property.Name} was not copied");
            }
        }
    }

    [Fact]
    public void AllSettingsTypes_ResetDefaultsRestoresEveryProperty()
    {
        foreach (var type in SettingsTypes)
        {
            var pristine = (IEmulatorSettings)Activator.CreateInstance(type)!;
            var mutated = (IEmulatorSettings)Activator.CreateInstance(type)!;
            foreach (var property in WritableProperties(type))
                property.SetValue(mutated, CreateTestValue(property));

            mutated.ResetDefaults();

            foreach (var property in WritableProperties(type))
            {
                Assert.True(Equals(property.GetValue(pristine), property.GetValue(mutated)),
                    $"{type.Name}.{property.Name} was not reset");
            }
        }
    }

    [Fact]
    public void AllSettingsTypes_ShowSettingsBeforeLaunchDefaultsToFalse()
    {
        foreach (var type in SettingsTypes)
        {
            var property = type.GetProperty("ShowSettingsBeforeLaunch");
            Assert.NotNull(property);
            var instance = Activator.CreateInstance(type)!;
            Assert.False((bool)property!.GetValue(instance)!);
        }
    }

    [Fact]
    public void AllSettingsTypes_ToXElementUsesTheSectionName()
    {
        foreach (var type in SettingsTypes)
        {
            var sectionField = type.GetField("SectionName",
                BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            var sectionName = sectionField?.GetRawConstantValue() as string;
            Assert.False(string.IsNullOrWhiteSpace(sectionName), $"{type.Name} has no SectionName constant");

            var instance = (IEmulatorSettings)Activator.CreateInstance(type)!;
            Assert.Equal(sectionName, instance.ToXElement().Name.LocalName);
        }
    }

    [Fact]
    public void AllSettingsTypes_LoadFromXmlWithEmptySectionUsesDefaults()
    {
        foreach (var type in SettingsTypes)
        {
            var pristine = (IEmulatorSettings)Activator.CreateInstance(type)!;
            var loaded = (IEmulatorSettings)Activator.CreateInstance(type)!;

            loaded.LoadFromXml(new XElement("Settings",
                new XElement((string)type.GetField("SectionName",
                    BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!)));

            foreach (var property in WritableProperties(type))
            {
                Assert.True(Equals(property.GetValue(pristine), property.GetValue(loaded)),
                    $"{type.Name}.{property.Name} did not fall back to its default");
            }
        }
    }

    [Fact]
    public void SupermodelInputSystem_ValidatesValues()
    {
        foreach (var valid in new[] { "xinput", "dinput", "rawinput", "DINPUT" })
        {
            var settings = new SupermodelSettings();
            settings.LoadFromXml(new XElement("Settings",
                new XElement("Supermodel", new XElement("InputSystem", valid))));
            Assert.Equal(valid.ToLowerInvariant(), settings.InputSystem);
        }

        foreach (var invalid in new[] { "", "   ", "keyboard", "x-input" })
        {
            var settings = new SupermodelSettings();
            settings.LoadFromXml(new XElement("Settings",
                new XElement("Supermodel", new XElement("InputSystem", invalid))));
            Assert.Equal("xinput", settings.InputSystem);
        }
    }

    private static IEnumerable<PropertyInfo> WritableProperties(Type type)
    {
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static property => property.CanRead && property.CanWrite &&
                                     property.GetIndexParameters().Length == 0)
            .Where(static property => property.PropertyType == typeof(bool) ||
                                     property.PropertyType == typeof(int) ||
                                     property.PropertyType == typeof(string) ||
                                     property.PropertyType == typeof(double))
            .OrderBy(static property => property.Name, StringComparer.Ordinal);
    }

    private static object CreateTestValue(PropertyInfo property)
    {
        var key = property.DeclaringType!.Name + "." + property.Name;
        if (TestValueOverrides.TryGetValue(key, out var overrideValue)) return overrideValue;

        var current = property.GetValue(Activator.CreateInstance(property.DeclaringType!)!);
        if (property.PropertyType == typeof(bool)) return !(bool)current!;
        if (property.PropertyType == typeof(int)) return (int)current! + 3;
        if (property.PropertyType == typeof(double)) return (double)current! + 0.25;
        return "test-value";
    }
}
