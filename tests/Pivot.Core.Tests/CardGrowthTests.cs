using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

/// <summary>A 300×120 card growing by the default 1.25×.</summary>
public class CardGrowthTests
{
    private const double W = 300, H = 120;

    [Fact]
    public void Middle_card_grows_from_its_centre()
    {
        Assert.Equal((0.5, 0.5), CardGrowth.Origin(312, 132, W, H, 936, 600));
    }

    [Fact]
    public void Left_column_grows_rightwards()
    {
        Assert.Equal(0, CardGrowth.Origin(0, 132, W, H, 936, 600).X);
    }

    [Fact]
    public void Right_column_grows_leftwards()
    {
        Assert.Equal(1, CardGrowth.Origin(636, 132, W, H, 936, 600).X);
    }

    [Fact]
    public void Near_left_edge_shifts_partly()
    {
        Assert.Equal(20 / (300 * 0.25), CardGrowth.Origin(20, 132, W, H, 936, 600).X, 1e-4);
    }

    [Fact]
    public void Bottom_row_grows_upwards()
    {
        Assert.Equal(1, CardGrowth.Origin(312, 480, W, H, 936, 600).Y);
    }

    [Fact]
    public void Top_row_may_grow_upwards_freely()
    {
        Assert.Equal(0.5, CardGrowth.Origin(312, 0, W, H, 936, 600).Y);
    }

    [Fact]
    public void Grid_narrower_than_grown_card_grows_from_centre()
    {
        Assert.Equal(0.5, CardGrowth.Origin(0, 132, W, H, 300, 600).X);
    }

    [Theory]
    [InlineData(0, 120)]
    [InlineData(300, 0)]
    [InlineData(-1, 120)]
    public void Empty_card_grows_from_centre(double width, double height)
    {
        Assert.Equal((0.5, 0.5), CardGrowth.Origin(0, 0, width, height, 936, 600));
    }
}
