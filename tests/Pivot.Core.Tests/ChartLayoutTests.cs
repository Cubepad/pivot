using Pivot.Core.Charts;

namespace Pivot.Core.Tests;

public class ChartLayoutTests
{
    [Fact]
    public void Nice_axis_rounds_out_to_steps()
    {
        var (min, max, ticks) = ChartLayout.NiceAxis(0.3, 17.2, 5);
        Assert.Equal(0, min);
        Assert.Equal(20, max);
        Assert.Equal(new double[] { 0, 5, 10, 15, 20 }, ticks);
    }

    [Fact]
    public void Flat_series_gets_a_range()
    {
        var (min, max, ticks) = ChartLayout.NiceAxis(7, 7, 5);
        Assert.True(min <= 6);
        Assert.True(max >= 8);
        Assert.Contains(7.0, ticks);
        Assert.True(ticks.Count <= 6);
    }

    [Fact]
    public void Nice_axis_swaps_reversed_input_and_rejects_non_finite()
    {
        var (min, max, _) = ChartLayout.NiceAxis(10, 0, 5);
        Assert.Equal(0, min);
        Assert.Equal(10, max);
        Assert.Throws<ArgumentException>(() => ChartLayout.NiceAxis(double.NaN, 1, 5));
        Assert.Throws<ArgumentException>(() => ChartLayout.NiceAxis(0, double.PositiveInfinity, 5));
    }

    [Fact]
    public void Nice_axis_avoids_float_artefacts_and_honours_min_step()
    {
        var (_, _, ticks) = ChartLayout.NiceAxis(0, 0.9, 9);
        Assert.Contains(0.3, ticks);
        var (_, _, whole) = ChartLayout.NiceAxis(1, 3, 10, minStep: 1);
        Assert.Equal(new double[] { 1, 2, 3 }, whole);
    }

    [Fact]
    public void Pixels_flip_y_and_fill_the_box()
    {
        var pts = new List<(double X, double Y)> { (0, 0), (10, 20), (5, 10) };
        var px = ChartLayout.ToPixels(pts, 0, 10, 0, 20, 200, 100);
        Assert.Equal((0.0, 100.0), px[0]);
        Assert.Equal((200.0, 0.0), px[1]);
        Assert.Equal((100.0, 50.0), px[2]);
    }

    [Fact]
    public void Pixels_centre_a_zero_width_range()
    {
        var px = ChartLayout.ToPixels(new List<(double X, double Y)> { (3, 4) }, 3, 3, 4, 4, 200, 100);
        Assert.Equal((100.0, 50.0), px[0]);
    }

    [Fact]
    public void Negative_range_straddles_zero()
    {
        var (min, max, ticks) = ChartLayout.NiceAxis(-5, 5, 5);
        Assert.Equal(-5, min);
        Assert.Equal(5, max);
        Assert.Equal(new double[] { -5, 0, 5 }, ticks);
    }

    [Fact]
    public void Tiny_tick_budget_terminates()
    {
        var (min, max, ticks) = ChartLayout.NiceAxis(-5, 5, 1);
        Assert.True(double.IsFinite(min) && double.IsFinite(max));
        Assert.All(ticks, t => Assert.True(double.IsFinite(t)));
        Assert.Equal(new double[] { -5, 0, 5 }, ticks);
    }
}
