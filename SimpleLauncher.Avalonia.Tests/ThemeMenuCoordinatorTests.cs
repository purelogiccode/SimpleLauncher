using Avalonia.Controls;
using SimpleLauncher.Avalonia.Services.Theme;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="ThemeMenuCoordinator" />: accent submenu population and saved
///     check-mark selection.
/// </summary>
public sealed class ThemeMenuCoordinatorTests
{
    [Fact]
    public void Initialize_PopulatesAccentsAndChecksSavedSelections()
    {
        HeadlessAvalonia.EnsureInitialized();
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var settings = TestDependencies.Settings();
            settings.BaseTheme = "Light";
            settings.AccentColor = "Green";

            var lightItem = new MenuItem { Tag = "Light" };
            var darkItem = new MenuItem { Tag = "Dark" };
            var baseThemeMenu = new MenuItem();
            baseThemeMenu.Items.Add(lightItem);
            baseThemeMenu.Items.Add(darkItem);
            var accentColorMenu = new MenuItem();

            var coordinator = new ThemeMenuCoordinator(settings, baseThemeMenu, accentColorMenu,
                TestDependencies.Logger().Object);
            coordinator.Initialize();

            Assert.Equal(AvaloniaThemeService.AccentColorNames.Count, accentColorMenu.Items.Count);
            var green = accentColorMenu.Items.OfType<MenuItem>()
                .Single(item => string.Equals(item.Tag?.ToString(), "Green", StringComparison.Ordinal));
            Assert.True(green.IsChecked);
            Assert.Single(accentColorMenu.Items.OfType<MenuItem>(), item => item.IsChecked);
            Assert.True(lightItem.IsChecked);
            Assert.False(darkItem.IsChecked);
        });
    }

    [Fact]
    public void Initialize_WithoutMenus_IsNoOp()
    {
        var coordinator = new ThemeMenuCoordinator(TestDependencies.Settings(), null, null,
            TestDependencies.Logger().Object);

        var ex = Record.Exception(coordinator.Initialize);

        Assert.Null(ex);
    }
}
