using System.Globalization;
using Avalonia.Media;
using SimpleLauncher.Avalonia.Converters;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Global Stats row background converter: green for matching ROM/cover
///     counts, red otherwise.
/// </summary>
public class StatsRowBrushConverterTests
{
    private static readonly Color EqualColor = Color.Parse("#332E7D32");
    private static readonly Color NotEqualColor = Color.Parse("#33C62828");

    [Fact]
    public void Convert_True_ReturnsTheMatchingCountBrush()
    {
        var brush = Assert.IsType<SolidColorBrush>(new StatsRowBrushConverter()
            .Convert(true, typeof(IBrush), null, CultureInfo.InvariantCulture));

        Assert.Equal(EqualColor, brush.Color);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData(1)]
    public void Convert_AnythingElse_ReturnsTheMismatchBrush(object? value)
    {
        var brush = Assert.IsType<SolidColorBrush>(new StatsRowBrushConverter()
            .Convert(value, typeof(IBrush), null, CultureInfo.InvariantCulture));

        Assert.Equal(NotEqualColor, brush.Color);
    }

    [Fact]
    public void ConvertBack_IsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() =>
            new StatsRowBrushConverter().ConvertBack(EqualColor, typeof(bool), null,
                CultureInfo.InvariantCulture));
    }
}
