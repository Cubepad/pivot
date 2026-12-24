using Pivot.Core.Stats;

namespace Pivot.Core.Tests;

public class StatFormatTests
{
    [Theory]
    [InlineData("FG%", 0.5432, "54.3%")]
    [InlineData("3P%", 0.4, "40.0%")]
    [InlineData("FT%", 0.9168, "91.7%")]
    [InlineData("TS%", 0.6123, "61.2%")]
    [InlineData("EFG%", 0.555, "55.5%")]
    public void Shooting_percentages_are_fractions_shown_times_100(string key, double value, string expected)
    {
        foreach (var view in Enum.GetValues<StatView>())
            Assert.Equal(expected, StatFormat.Format(key, value, view));
    }

    [Fact]
    public void Usage_is_already_times_100()
    {
        Assert.Equal("28.1%", StatFormat.Format("USG%", 28.14, StatView.Totals));
        Assert.Equal("28.1%", StatFormat.Format("USG%", 28.14, StatView.PerGame));
    }

    [Fact]
    public void Ast_to_has_one_decimal_in_every_view()
    {
        Assert.Equal("2.5", StatFormat.Format("AST/TO", 2.4567, StatView.Totals));
        Assert.Equal("2.0", StatFormat.Format("AST/TO", 2, StatView.PerGame));
    }

    [Fact]
    public void Per_game_and_per_36_have_one_decimal()
    {
        Assert.Equal("27.4", StatFormat.Format("PTS", 27.35, StatView.PerGame));
        Assert.Equal("31.0", StatFormat.Format("PTS", 31, StatView.Per36));
        Assert.Equal("-2.3", StatFormat.Format("PLUS_MINUS", -2.33, StatView.PerGame));
    }

    [Fact]
    public void Totals_of_counting_stats_are_integers()
    {
        Assert.Equal("1823", StatFormat.Format("PTS", 1823, StatView.Totals));
        Assert.Equal("-41", StatFormat.Format("PLUS_MINUS", -41, StatView.Totals));
        Assert.Equal("2412", StatFormat.Format("MIN", 2412, StatView.Totals));
        Assert.Equal("35.4", StatFormat.Format("MIN", 35.4, StatView.PerGame));
        Assert.Equal(("37", "0", "—"), (StatFormat.Minutes(37), StatFormat.Minutes(0), StatFormat.Minutes(null)));
    }

    [Fact]
    public void Null_is_a_dash()
    {
        Assert.Equal("—", StatFormat.Format("PTS", null, StatView.PerGame));
        Assert.Equal("—", StatFormat.Format("TS%", null, StatView.Totals));
    }

    [Fact]
    public void Formatting_ignores_the_current_culture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("54.3%", StatFormat.Format("FG%", 0.5432, StatView.PerGame));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData("PTS", "Points")]
    [InlineData("REB", "Rebounds")]
    [InlineData("AST", "Assists")]
    [InlineData("FG3M", "3PM")]
    [InlineData("FG3A", "3PA")]
    [InlineData("EFG%", "eFG%")]
    [InlineData("AST/TO", "AST/TO")]
    [InlineData("PLUS_MINUS", "+/−")]
    [InlineData("TS%", "TS%")]
    [InlineData("SOMETHING", "SOMETHING")]
    public void Labels_are_friendly(string key, string expected) => Assert.Equal(expected, StatFormat.Label(key));

    [Fact]
    public void Every_compared_row_key_has_an_explicit_label()
    {
        // Label() falls back to the key itself, so check the map: a new key without a label must fail here.
        foreach (var key in StatKeys.Basic.Concat(StatKeys.Advanced).Concat(["FG%", "3P%", "FT%"]))
        {
            Assert.True(StatFormat.KnownLabels.ContainsKey(key), $"No label for {key}");
            Assert.False(string.IsNullOrWhiteSpace(StatFormat.KnownLabels[key]));
        }
    }

    [Fact]
    public void Bars_scale_to_the_largest_absolute_value_in_the_row()
    {
        var f = StatFormat.BarFractions([30.0, 15.0, null, 0.0]);
        Assert.Equal([1.0, 0.5, 0.0, 0.0], f);
    }

    [Fact]
    public void Negative_values_get_no_bar_but_still_count_towards_the_max()
    {
        var f = StatFormat.BarFractions([3.0, -6.0]);
        Assert.Equal([0.5, 0.0], f);
    }

    [Fact]
    public void A_row_of_zeros_or_nulls_has_no_bars()
    {
        Assert.Equal([0.0, 0.0], StatFormat.BarFractions([0.0, null]));
        Assert.Empty(StatFormat.BarFractions([]));
    }

    [Fact]
    public void Signed_bar_fractions_span_minus_one_to_one()
    {
        Assert.True(StatFormat.IsSigned("rTS%"));
        Assert.True(StatFormat.IsSigned("PLUS_MINUS"));
        Assert.False(StatFormat.IsSigned("PTS"));

        Assert.Equal([0.5, -1.0, 0.0, 0.0], StatFormat.BarFractions("rTS%", [0.042, -0.084, null, 0.0]));
        Assert.Equal([1.0, -0.5], StatFormat.BarFractions("PLUS_MINUS", [10.0, -5.0]));
        Assert.Equal([0.0, 0.0], StatFormat.BarFractions("PLUS_MINUS", [0.0, null]));
        // Unsigned keys keep the old rule: negatives get no bar.
        Assert.Equal([0.5, 0.0], StatFormat.BarFractions("PTS", [3.0, -6.0]));
    }
}
