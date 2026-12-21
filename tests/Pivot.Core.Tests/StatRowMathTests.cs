using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class StatRowMathTests
{
    [Theory]
    [InlineData(300, 7)]
    [InlineData(472, 7)]
    [InlineData(700, 7)]
    [InlineData(700, 12)]
    [InlineData(1900, 12)]
    [InlineData(0, 7)]
    public void The_row_is_always_filled_and_never_negative(double width, int cells)
    {
        var (name, cell) = StatRowMath.Fit(width, cells);
        Assert.Equal(width, name + cells * cell, 1e-6);
        Assert.True(name >= 0 && cell >= 0);
    }

    [Fact]
    public void A_row_at_its_minimum_width_gets_the_minimum_sizes()
    {
        var (name, cell) = StatRowMath.Fit(StatRowMath.MinWidth(12), 12);
        Assert.Equal((StatRowMath.MinName, StatRowMath.MinCell), (name, cell));
    }

    [Fact]
    public void Cells_grow_with_the_row_up_to_a_limit()
    {
        Assert.Equal(700 * 0.68 / 7, StatRowMath.Fit(700, 7).Cell, 1e-6);
        Assert.Equal(StatRowMath.MaxCell, StatRowMath.Fit(3000, 7).Cell);
    }
}
