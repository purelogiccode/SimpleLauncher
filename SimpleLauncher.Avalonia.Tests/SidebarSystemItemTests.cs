using System.ComponentModel;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the sidebar system entry: icon fallback, count badge text and the
///     notification that keeps the badge in sync.
/// </summary>
public class SidebarSystemItemTests
{
    [Fact]
    public void NewItem_HasNoIconEmptyBadgeAndEmptyName()
    {
        var item = new SidebarSystemItem();

        Assert.Equal("", item.SystemName);
        Assert.Null(item.IconPath);
        Assert.False(item.HasIcon);
        Assert.Equal(0, item.Count);
        Assert.Equal("", item.CountText);
    }

    [Fact]
    public void HasIcon_ReflectsWhetherAnIconPathWasResolved()
    {
        Assert.False(new SidebarSystemItem { IconPath = null }.HasIcon);
        Assert.True(new SidebarSystemItem { IconPath = "/tmp/nes.png" }.HasIcon);
    }

    [Fact]
    public void CountText_IsEmptyForZeroAndNegativeCounts()
    {
        Assert.Equal("", new SidebarSystemItem { Count = 0 }.CountText);
        Assert.Equal("", new SidebarSystemItem { Count = -5 }.CountText);
    }

    [Fact]
    public void CountText_IsIndentedForPositiveCounts()
    {
        Assert.Equal("  1", new SidebarSystemItem { Count = 1 }.CountText);
        Assert.Equal("  1234", new SidebarSystemItem { Count = 1234 }.CountText);
    }

    [Fact]
    public void ChangingCount_RaisesCountTextNotification()
    {
        var item = new SidebarSystemItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.Count = 7;

        Assert.Contains(nameof(SidebarSystemItem.Count), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(SidebarSystemItem.CountText), changed, StringComparer.Ordinal);
        Assert.Equal("  7", item.CountText);
    }

    [Fact]
    public void SettingTheSameCount_DoesNotRaiseCountTextAgain()
    {
        var item = new SidebarSystemItem { Count = 2 };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.Count = 2;

        Assert.DoesNotContain(nameof(SidebarSystemItem.CountText), changed, StringComparer.Ordinal);
    }

    [Fact]
    public void SystemNameAndIconPath_AreInitOnlyValues()
    {
        var item = new SidebarSystemItem
        {
            SystemName = "Nintendo NES",
            IconPath = "/icons/nes.png"
        };

        Assert.Equal("Nintendo NES", item.SystemName);
        Assert.Equal("/icons/nes.png", item.IconPath);
        Assert.True(item.HasIcon);
    }

    [Fact]
    public void Item_ImplementsChangeNotification()
    {
        Assert.IsAssignableFrom<INotifyPropertyChanged>(new SidebarSystemItem());
    }
}
