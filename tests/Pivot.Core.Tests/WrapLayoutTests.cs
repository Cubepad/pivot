using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class WrapLayoutTests
{
    private static ItemSize S(double w, double h) => new(w, h);

    [Fact]
    public void Items_that_fit_share_one_line()
    {
        var flow = WrapLayout.Place([S(100, 40), S(100, 40), S(100, 40)], 400, 8, 8);

        Assert.Equal([new ItemPosition(0, 0), new(108, 0), new(216, 0)], flow.Positions);
        Assert.Equal(316, flow.Width, 1e-9);
        Assert.Equal(40, flow.Height, 1e-9);
    }

    [Fact]
    public void Item_past_the_edge_starts_a_new_line()
    {
        // Two chips end at 688 <= 700; a third would end at 1036, so it wraps.
        var flow = WrapLayout.Place([S(340, 48), S(340, 48), S(340, 48)], 700, 8, 12);

        Assert.Equal([new ItemPosition(0, 0), new(348, 0), new(0, 60)], flow.Positions);
        Assert.Equal(688, flow.Width, 1e-9);
        Assert.Equal(108, flow.Height, 1e-9);
    }

    [Fact]
    public void Exact_fit_stays_on_the_line()
    {
        var flow = WrapLayout.Place([S(100, 10), S(100, 10)], 208, 8, 8);

        Assert.Equal(new ItemPosition(108, 0), flow.Positions[1]);
        Assert.Equal(10, flow.Height, 1e-9);
    }

    [Fact]
    public void Line_height_is_its_tallest_item()
    {
        var flow = WrapLayout.Place([S(100, 30), S(100, 50), S(100, 20)], 210, 10, 5);

        Assert.Equal(new ItemPosition(0, 55), flow.Positions[2]);
        Assert.Equal(75, flow.Height, 1e-9);
    }

    [Fact]
    public void Item_wider_than_the_width_gets_its_own_line()
    {
        var flow = WrapLayout.Place([S(50, 10), S(500, 10), S(50, 10)], 300, 8, 4);

        Assert.Equal([new ItemPosition(0, 0), new(0, 14), new(0, 28)], flow.Positions);
        Assert.Equal(500, flow.Width, 1e-9);
    }

    [Fact]
    public void Unbounded_width_keeps_everything_on_one_line()
    {
        var flow = WrapLayout.Place([S(340, 48), S(340, 48), S(340, 48), S(340, 48)], double.PositiveInfinity, 8, 8);

        Assert.All(flow.Positions, p => Assert.Equal(0, p.Y));
        Assert.Equal(1384, flow.Width, 1e-9);
    }

    [Fact]
    public void No_items_take_no_space()
    {
        var flow = WrapLayout.Place([], 400, 8, 8);

        Assert.Empty(flow.Positions);
        Assert.Equal(0, flow.Width);
        Assert.Equal(0, flow.Height);
    }
}
