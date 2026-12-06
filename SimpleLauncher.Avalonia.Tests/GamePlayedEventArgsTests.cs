using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="GamePlayedEventArgs" />.
/// </summary>
public class GamePlayedEventArgsTests
{
    [Fact]
    public void Constructor_StoresFileNameAndSystemName()
    {
        var args = new GamePlayedEventArgs("game.zip", "NES");

        Assert.Equal("game.zip", args.FileName);
        Assert.Equal("NES", args.SystemName);
    }

    [Fact]
    public void Constructor_ExtendsEventArgs()
    {
        var args = new GamePlayedEventArgs("game.zip", "NES");

        Assert.IsType<EventArgs>(args, exactMatch: false);
    }
}