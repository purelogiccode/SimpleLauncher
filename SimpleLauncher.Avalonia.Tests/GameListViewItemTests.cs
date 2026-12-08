using System.ComponentModel;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the bindable row model used by the game list: default values, change
///     notification and the ordinal string comparison that prevents redundant UI updates.
/// </summary>
public class GameListViewItemTests
{
    [Fact]
    public void NewItem_HasEmptyTextAndZeroCounts()
    {
        var item = new GameListViewItem();

        Assert.Equal("", item.FilePath);
        Assert.Equal("", item.FolderPath);
        Assert.Equal("", item.SystemName);
        Assert.Equal("", item.FileName);
        Assert.Equal("", item.MachineDescription);
        Assert.Equal("0", item.TimesPlayed);
        Assert.Equal("0m 0s", item.PlayTime);
        Assert.False(item.IsFavorite);
        Assert.False(item.HasAchievements);
        Assert.Equal(0, item.AchievementsEarned);
        Assert.Equal(0, item.AchievementsTotal);
    }

    [Fact]
    public void InitProperties_AreStored()
    {
        var item = new GameListViewItem
        {
            FilePath = @"C:\roms\nes\mario.nes",
            FolderPath = @"C:\roms\nes",
            SystemName = "Nintendo NES",
            FileName = "mario.nes"
        };

        Assert.Equal(@"C:\roms\nes\mario.nes", item.FilePath);
        Assert.Equal(@"C:\roms\nes", item.FolderPath);
        Assert.Equal("Nintendo NES", item.SystemName);
        Assert.Equal("mario.nes", item.FileName);
    }

    [Fact]
    public void IsFavorite_RaisesPropertyChangedOncePerRealChange()
    {
        var item = new GameListViewItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.IsFavorite = true;
        item.IsFavorite = true;
        item.IsFavorite = false;

        Assert.Equal(["IsFavorite", "IsFavorite", "IsFavorite"], changed);
    }

    [Fact]
    public void MachineDescription_UsesOrdinalComparison()
    {
        var item = new GameListViewItem { MachineDescription = "Pac-Man" };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.MachineDescription = "Pac-Man";
        Assert.Empty(changed);

        // Different casing is a different ordinal value and must refresh the binding.
        item.MachineDescription = "PAC-MAN";
        Assert.Single(changed);
        Assert.Equal("PAC-MAN", item.MachineDescription);
    }

    [Fact]
    public void TimesPlayed_UsesOrdinalComparison()
    {
        var item = new GameListViewItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.TimesPlayed = "1";
        item.TimesPlayed = "1";
        item.TimesPlayed = "2";

        Assert.Equal(["TimesPlayed", "TimesPlayed"], changed);
    }

    [Fact]
    public void PlayTime_UsesOrdinalComparison()
    {
        var item = new GameListViewItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.PlayTime = "1h 2m";
        item.PlayTime = "1h 2m";
        item.PlayTime = "1h 3m";

        Assert.Equal(["PlayTime", "PlayTime"], changed);
    }

    [Fact]
    public void BooleanAndIntegerProperties_NotifyOnlyOnChange()
    {
        var item = new GameListViewItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.HasAchievements = true;
        item.HasAchievements = true;
        item.AchievementsEarned = 1;
        item.AchievementsEarned = 1;
        item.AchievementsTotal = 10;
        item.AchievementsTotal = 10;

        Assert.Equal(["HasAchievements", "AchievementsEarned", "AchievementsTotal"], changed);
    }

    [Fact]
    public void NoSubscribers_DoesNotThrow()
    {
        var item = new GameListViewItem();

        item.IsFavorite = true;
        item.MachineDescription = "Game";
        item.TimesPlayed = "3";
        item.PlayTime = "5m";
        item.HasAchievements = true;
        item.AchievementsEarned = 2;
        item.AchievementsTotal = 4;

        Assert.True(item.IsFavorite);
    }

    [Fact]
    public void PropertyChanged_IsDeclaredOnTheType()
    {
        var item = new GameListViewItem();
        Assert.NotNull(typeof(INotifyPropertyChanged)
            .GetEvent(nameof(INotifyPropertyChanged.PropertyChanged)));
        Assert.IsAssignableFrom<INotifyPropertyChanged>(item);
    }
}
