using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.SystemSelection;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the system selection grid builder: card accessibility/context-menu wiring
///     and the icon cache key used by background icon decoding.
/// </summary>
public class SystemSelectionGridBuilderTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(), "SimpleLauncherSystemGridTests", Guid.NewGuid().ToString("N"));

    public SystemSelectionGridBuilderTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Temp cleanup best-effort.
        }
    }

    [Fact]
    public void PopulateCreatesAccessibleSystemCardsAndWiresCallbacks()
    {
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var builder = new SystemSelectionGridBuilder(
                new LocalizationService(), TestDependencies.Logger().Object);
            var container = new WrapPanel();
            var systems = new List<SidebarSystemItem>
            {
                new() { SystemName = "Nintendo NES", IconPath = null },
                new() { SystemName = "Super Nintendo", IconPath = null }
            };
            string? cardClicked = null;
            string? menuSelected = null;
            string? edited = null;
            string? deleted = null;

            builder.Populate(
                container,
                systems,
                systemImageSize: 64,
                selectSystemCard: name => cardClicked = name,
                selectSystemFromMenu: name => menuSelected = name,
                editSystem: name => edited = name,
                deleteSystem: name => deleted = name);

            Assert.Equal(2, container.Children.Count);
            var first = Assert.IsType<Button>(container.Children[0]);
            var second = Assert.IsType<Button>(container.Children[1]);
            Assert.Equal("Nintendo NES", AutomationProperties.GetName(first));
            Assert.Equal("Super Nintendo", AutomationProperties.GetName(second));
            Assert.Contains("Nintendo NES", AutomationProperties.GetHelpText(first), StringComparison.Ordinal);

            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Nintendo NES", cardClicked);

            var menu = Assert.IsType<ContextMenu>(first.ContextMenu);
            Assert.Equal(3, menu.Items.Count);
            Assert.IsType<MenuItem>(menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.IsType<MenuItem>(menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.IsType<MenuItem>(menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal("Nintendo NES", menuSelected);
            Assert.Equal("Nintendo NES", edited);
            Assert.Equal("Nintendo NES", deleted);
        });
    }

    [Fact]
    public void PopulateRendersEmptyContainerForNoSystems()
    {
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            var builder = new SystemSelectionGridBuilder(
                new LocalizationService(), TestDependencies.Logger().Object);
            var container = new WrapPanel();

            builder.Populate(container, [], 64, _ => { }, _ => { }, _ => { }, _ => { });

            Assert.Empty(container.Children);
        });
    }

    [Fact]
    public void GetSystemIconCacheKeyIncludesPathWidthAndLastWriteTicks()
    {
        var iconPath = Path.Combine(_tempRoot, "nes.png");
        File.WriteAllText(iconPath, "not-a-real-png");
        var missingPath = Path.Combine(_tempRoot, "missing.png");

        var key64 = SystemSelectionGridBuilder.GetSystemIconCacheKey(iconPath, 64);
        var key128 = SystemSelectionGridBuilder.GetSystemIconCacheKey(iconPath, 128);
        var missingKey = SystemSelectionGridBuilder.GetSystemIconCacheKey(missingPath, 64);

        Assert.StartsWith($"{iconPath}|64|", key64, StringComparison.Ordinal);
        Assert.StartsWith($"{iconPath}|128|", key128, StringComparison.Ordinal);
        Assert.False(string.Equals(key64, key128, StringComparison.Ordinal));
        Assert.StartsWith($"{missingPath}|64|", missingKey, StringComparison.Ordinal);
        Assert.Equal(2, key64.Count(static c => c == '|'));
    }
}
