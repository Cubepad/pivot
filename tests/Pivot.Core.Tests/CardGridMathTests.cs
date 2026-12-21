using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class CardGridMathTests
{
    [Theory]
    [InlineData(320, 1, 320)]
    [InlineData(651, 1, 440)] // two columns need 652
    [InlineData(652, 2, 320)]
    [InlineData(1000, 3, (1000 - 24) / 3.0)]
    [InlineData(2000, 6, (2000 - 60) / 6.0)] // columns come from the 320 minimum, so cards stay near it
    [InlineData(0, 1, 320)]
    public void Fit_gives_columns_and_card_width(double available, int columns, double cardWidth)
    {
        var grid = CardGridMath.Fit(available);

        Assert.Equal(columns, grid.Columns);
        Assert.Equal(cardWidth, grid.CardWidth, 1e-9);
    }

    [Fact]
    public void NaN_width_gives_one_minimum_card()
    {
        Assert.Equal(new CardGrid(1, 320), CardGridMath.Fit(double.NaN));
    }
}
