using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class CardGridMathTests
{
    [Theory]
    [InlineData(360, 9, 1)]
    [InlineData(300, 9, 1)] // narrower than a card: it shrinks
    [InlineData(731, 9, 1)] // two columns need 732
    [InlineData(732, 9, 2)]
    [InlineData(1160, 9, 3)]
    [InlineData(1960, 9, 5)]
    [InlineData(1960, 4, 4)] // fewer cards than columns: they widen
    [InlineData(1960, 1, 3)] // but never past about twice the minimum
    [InlineData(1960, 0, 5)]
    public void Fit_fills_the_width(double available, int count, int columns)
    {
        var grid = CardGridMath.Fit(available, count);

        Assert.Equal(columns, grid.Columns);
        Assert.Equal(available, grid.Columns * grid.CardWidth + 12 * (grid.Columns - 1), 1e-6);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-5)]
    public void No_usable_width_gives_one_minimum_card(double available) =>
        Assert.Equal(new CardGrid(1, 360), CardGridMath.Fit(available, 5));
}

public class ContentScaleTests
{
    [Theory]
    [InlineData(1599.9, 1)]
    [InlineData(1600, 1.15)]
    [InlineData(2500, 1.15)]
    [InlineData(0, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(double.NaN, 1)]
    public void Pages_step_up_from_1600(double width, double scale) => Assert.Equal(scale, ContentScale.For(width));
}
