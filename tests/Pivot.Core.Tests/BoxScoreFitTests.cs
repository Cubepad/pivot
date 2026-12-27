using Pivot.Core.Layout;
using Pivot.Core.Players;

namespace Pivot.Core.Tests;

public class BoxScoreFitTests
{
    [Theory]
    [InlineData(false, true, false)] // just finished or on
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void Two_teams_side_by_side_always_fit_what_they_show(bool more, bool fouls, bool saves)
    {
        var breakpoint = BoxScoreFit.Breakpoint(more, fouls, saves);
        foreach (var sort in new[] { "SCORE", "PM", "MIN", "3PT" })
            for (var width = breakpoint; width < 2600; width += 7)
            {
                var fit = BoxScoreFit.For(width, more, fouls, saves, sort);
                Assert.True((width - BoxScoreFit.Gap) / 2 - BoxScoreFit.Frame >= fit.MinWidth(more, fouls, saves) - 1e-6, $"{sort} {width}");
                if (more) Assert.Equal(BoxHidden.None, fit.Hidden);
            }
        Assert.True(BoxScoreFit.For(breakpoint, more, fouls, saves) is { Compact: true, ShortNames: true });
        Assert.Equal(default, BoxScoreFit.For(2600, more, fouls, saves));
        Assert.Equal(default, BoxScoreFit.For(breakpoint - 1, more, fouls, saves)); // under each other they have the whole width
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Columns_go_one_by_one_as_the_page_narrows(bool fouls, bool saves)
    {
        var hidden = new List<BoxHidden>();
        for (var width = 1400.0; width >= BoxScoreFit.Breakpoint(false, fouls, saves); width--)
            if (BoxScoreFit.For(width, false, fouls, saves).Hidden is var h && (hidden.Count == 0 || hidden[^1] != h)) hidden.Add(h);
        Assert.Equal([BoxHidden.None, BoxHidden.PlusMinus, BoxHidden.PlusMinus | BoxHidden.Minutes], hidden);
    }

    [Theory]
    [InlineData("PM", BoxHidden.PlusMinus)]
    [InlineData("MIN", BoxHidden.Minutes)]
    public void The_sorted_column_stays(string sort, BoxHidden column)
    {
        var width = BoxScoreFit.Breakpoint(false, false, true);
        Assert.True(BoxScoreFit.For(width, false, false, true).Hidden.HasFlag(column));
        Assert.False(BoxScoreFit.For(width, false, false, true, sort).Hidden.HasFlag(column));
    }

    [Fact]
    public void A_medium_window_has_two_teams_side_by_side() =>
        Assert.True(BoxScoreFit.Breakpoint(false, true, false) <= 1000 && BoxScoreFit.Breakpoint(false, false, true) <= 1000);

    [Fact]
    public void Columns_of_their_own_widths_fill_the_row()
    {
        foreach (var width in new[] { 200.0, 480, 520, 700, 1900 })
        {
            var (name, factor) = StatRowMath.Fit(width, 340.0, 120.0);
            Assert.Equal(width, name + 340 * factor, 1e-6);
        }
        Assert.Equal((120, 1), StatRowMath.Fit(460, 340.0, 120.0));
    }

    [Fact]
    public void Short_names_never_read_the_same()
    {
        var names = ShortNames.Of(["Devin Booker", "Jalen Williams", "Jaylin Williams", "Gary Trent Jr.", "Nene", "Karl-Anthony Towns"]);
        Assert.Equal(["D. Booker", "Jalen Williams", "Jaylin Williams", "G. Trent Jr.", "Nene", "K. Towns"], names.Values);
    }
}
