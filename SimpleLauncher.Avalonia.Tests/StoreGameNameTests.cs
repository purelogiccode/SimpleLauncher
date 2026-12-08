using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the storefront name normalization used before a game name becomes a shortcut
///     file name or a visible title.
/// </summary>
public class StoreGameNameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RemoveTrademarks_BlankInput_ReturnsEmpty(string? name)
    {
        Assert.Equal("", StoreGameName.RemoveTrademarks(name));
    }

    [Fact]
    public void RemoveTrademarks_RemovesTrademarkRegisteredAndCopyrightSymbols()
    {
        Assert.Equal("Mario Kart 8 Deluxe",
            StoreGameName.RemoveTrademarks("Mario Kart 8 Deluxe™"));
        Assert.Equal("Windows 11", StoreGameName.RemoveTrademarks("Windows® 11"));
        Assert.Equal("Some Game", StoreGameName.RemoveTrademarks("© Some Game"));
        Assert.Equal("A B C", StoreGameName.RemoveTrademarks("A™ B® C©"));
    }

    [Fact]
    public void RemoveTrademarks_KeepsOtherUnicodeCharacters()
    {
        Assert.Equal("Pokémon Edition", StoreGameName.RemoveTrademarks("Pokémon™ Edition"));
    }

    [Fact]
    public void RemoveTrademarks_TrimsSurroundingWhitespace()
    {
        Assert.Equal("Pac-Man", StoreGameName.RemoveTrademarks("  Pac-Man  "));
    }

    [Fact]
    public void RemoveTrademarks_DoesNotAlterNamesWithoutSymbols()
    {
        Assert.Equal("Half-Life 2: Episode One", StoreGameName.RemoveTrademarks("Half-Life 2: Episode One"));
    }
}
