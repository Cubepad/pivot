using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class ColumnLayoutTests
{
    [Fact]
    public void Wide_splits_by_fraction_after_spacing()
    {
        var split = ColumnLayout.Split(1400, 1100, 0.4, 24);

        Assert.True(split.TwoColumns);
        Assert.Equal(550.4, split.LeftWidth, 1e-9);
        Assert.Equal(825.6, split.RightWidth, 1e-9);
    }

    [Fact]
    public void Exactly_at_breakpoint_gives_two_columns()
    {
        var split = ColumnLayout.Split(1100, 1100, 0.5, 24);

        Assert.True(split.TwoColumns);
        Assert.Equal(538, split.LeftWidth, 1e-9);
        Assert.Equal(538, split.RightWidth, 1e-9);
    }

    [Fact]
    public void Just_below_breakpoint_gives_one_full_width_column()
    {
        var split = ColumnLayout.Split(1099.9, 1100, 0.5, 24);

        Assert.False(split.TwoColumns);
        Assert.Equal(1099.9, split.LeftWidth, 1e-9);
        Assert.Equal(1099.9, split.RightWidth, 1e-9);
    }

    [Fact]
    public void Unbounded_width_gives_one_column()
    {
        var split = ColumnLayout.Split(double.PositiveInfinity, 1100, 0.5, 24);

        Assert.False(split.TwoColumns);
        Assert.Equal(double.PositiveInfinity, split.LeftWidth);
        Assert.Equal(double.PositiveInfinity, split.RightWidth);
    }

    [Fact]
    public void Left_fraction_is_clamped_to_80_percent()
    {
        var split = ColumnLayout.Split(1400, 1100, 0.95, 24);

        Assert.True(split.TwoColumns);
        Assert.Equal(1376 * 0.8, split.LeftWidth, 1e-9);
        Assert.Equal(1376 - 1376 * 0.8, split.RightWidth, 1e-9);
    }

    [Fact]
    public void Left_fraction_is_clamped_to_20_percent()
    {
        var split = ColumnLayout.Split(1400, 1100, 0.05, 24);

        Assert.Equal(1376 * 0.2, split.LeftWidth, 1e-9);
    }
}
