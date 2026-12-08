using MessagePack;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the MessagePack data contracts used by the ROM history loader and the
///     RetroAchievements cache: the [Key] layout must round-trip a full object graph.
/// </summary>
public class MessagePackModelTests
{
    [Fact]
    public void HistoryData_FullGraph_RoundTrips()
    {
        var original = new HistoryData
        {
            Version = "2026.1",
            Date = "2026-12-08",
            Entries =
            [
                new EntryData
                {
                    Software = new SoftwareData
                    {
                        Items =
                        [
                            new ItemData
                            {
                                List = "redump",
                                Name = "Super Mario Bros. (World)",
                                Game = "mario"
                            }
                        ]
                    },
                    Systems = new SystemsData
                    {
                        SystemItems =
                        [
                            new SystemItemData { Name = "Nintendo NES", Game = "mario" }
                        ]
                    },
                    Text = "line one\nline two"
                }
            ]
        };

        var bytes = MessagePackSerializer.Serialize(original);
        var loaded = MessagePackSerializer.Deserialize<HistoryData>(bytes);

        Assert.Equal(original.Version, loaded.Version);
        Assert.Equal(original.Date, loaded.Date);
        var entry = Assert.Single(loaded.Entries!);
        var item = Assert.Single(entry.Software!.Items);
        Assert.Equal("redump", item.List);
        Assert.Equal("Super Mario Bros. (World)", item.Name);
        Assert.Equal("mario", item.Game);
        var system = Assert.Single(entry.Systems!.SystemItems);
        Assert.Equal("Nintendo NES", system.Name);
        Assert.Equal("mario", system.Game);
        Assert.Equal("line one\nline two", entry.Text);
    }

    [Fact]
    public void HistoryData_Defaults_AreEmpty()
    {
        var data = new HistoryData();

        Assert.Null(data.Version);
        Assert.Null(data.Date);
        Assert.NotNull(data.Entries);
        Assert.Empty(data.Entries);
    }

    [Fact]
    public void HistoryData_EmptyGraph_RoundTrips()
    {
        var loaded = MessagePackSerializer.Deserialize<HistoryData>(
            MessagePackSerializer.Serialize(new HistoryData()));

        Assert.NotNull(loaded.Entries);
        Assert.Empty(loaded.Entries);
    }

    [Fact]
    public void RaGameInfo_RoundTripsAllFields()
    {
        var original = new RaGameInfo
        {
            Id = 1234,
            Title = "Super Mario Bros.",
            ConsoleId = 7,
            ConsoleName = "Nintendo Entertainment System",
            ImageIcon = "/Images/000001.png",
            NumAchievements = 25,
            Points = 400,
            DateModified = "2026-12-01 10:00:00",
            Hashes = ["abc123", "def456"]
        };

        var loaded = MessagePackSerializer.Deserialize<RaGameInfo>(
            MessagePackSerializer.Serialize(original));

        Assert.Equal(original.Id, loaded.Id);
        Assert.Equal(original.Title, loaded.Title);
        Assert.Equal(original.ConsoleId, loaded.ConsoleId);
        Assert.Equal(original.ConsoleName, loaded.ConsoleName);
        Assert.Equal(original.ImageIcon, loaded.ImageIcon);
        Assert.Equal(original.NumAchievements, loaded.NumAchievements);
        Assert.Equal(original.Points, loaded.Points);
        Assert.Equal(original.DateModified, loaded.DateModified);
        Assert.Equal(original.Hashes, loaded.Hashes);
    }

    [Fact]
    public void RaGameInfo_Defaults_AreEmpty()
    {
        var info = new RaGameInfo();

        Assert.Equal(0, info.Id);
        Assert.Equal("", info.Title);
        Assert.Equal(0, info.ConsoleId);
        Assert.Equal("", info.ConsoleName);
        Assert.Equal("", info.ImageIcon);
        Assert.Equal(0, info.NumAchievements);
        Assert.Equal(0, info.Points);
        Assert.Equal("", info.DateModified);
        Assert.Empty(info.Hashes);
    }
}
