using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Tests;

public class StatsTests
{
    private static PlayerGameRow Row(double min, int pts = 0, int fga = 0, int fta = 0, int tov = 0, int ast = 0, int reb = 0) =>
        new(new PlayerGameLine("g", 1, 10, min, pts, reb, 0, 0, ast, 0, 0, tov, 0, 0, fga, 0, 0, 0, fta, 0),
            "2025-26", "Regular Season", new DateOnly(2026, 1, 1), 20, true, true, 90, 25, 12, 240);

    [Fact]
    public void Per_game_divides_by_games_played_excluding_dnps()
    {
        var t = StatTotals.From([Row(30, pts: 20), Row(20, pts: 10), Row(0)]);
        Assert.Equal(2, t.Games);
        Assert.Equal(15.0, t.Value("PTS", StatView.PerGame));
        Assert.Equal(30.0, t.Value("PTS", StatView.Totals));
        Assert.Equal(25.0, t.Value("MIN", StatView.PerGame));
        // The game not played is left out of the team's numbers too: 113 team possessions and 240 minutes in each of the others.
        Assert.Equal(100 * 20.0 * 96 / (50 * 226), StatTotals.From([Row(30, fga: 10), Row(20, fga: 10), Row(0)]).UsgPct!.Value, 6);
    }

    [Fact]
    public void Per_36_uses_minutes()
    {
        var t = StatTotals.From([Row(720, pts: 400)]);
        Assert.Equal(20.0, t.Value("PTS", StatView.Per36));
        Assert.Throws<ArgumentException>(() => t.Value("NOPE", StatView.Totals));
    }

    [Fact]
    public void Ts_efg_usg_ast_to_match_formulas()
    {
        var t = StatTotals.From([new PlayerGameRow(new PlayerGameLine("g", 1, 10, 300, 200, 0, 0, 0, 60, 0, 0, 30, 0, 80, 160, 20, 0, 0, 50, 0),
            "2025-26", "Regular Season", new DateOnly(2026, 1, 1), 20, true, true, 800, 200, 100, 2400)]);
        Assert.Equal(0.549, t.TsPct!.Value, 3);     // 200 / (2*(160+22))
        Assert.Equal(0.5625, t.EfgPct!.Value, 3);   // (80+10)/160
        Assert.Equal(34.332, t.UsgPct!.Value, 3);   // 100*212*480/(300*988)
        Assert.Equal(2.0, t.AstTo!.Value, 3);
        Assert.Equal(0.5, t.FgPct!.Value, 3);
    }

    [Fact]
    public void Zero_denominators_are_null()
    {
        var t = StatTotals.From([Row(0), Row(0)]);
        Assert.Null(t.Value("PTS", StatView.PerGame));
        Assert.Null(t.Value("PTS", StatView.Per36));
        Assert.Null(t.TsPct);
        Assert.Null(t.EfgPct);
        Assert.Null(t.UsgPct);
        Assert.Null(t.AstTo);
        Assert.Null(t.FgPct);
        Assert.Null(t.Fg3Pct);
        Assert.Null(t.FtPct);
        var played = StatTotals.From([Row(30, pts: 5, ast: 3)]);
        Assert.Null(played.AstTo);
        Assert.Null(played.TsPct);
    }

    [Fact]
    public void Age_is_taken_on_february_first()
    {
        Assert.Equal(21, Ages.AgeInSeason(new DateOnly(1984, 12, 30), "2005-06"));
        Assert.Equal(20, Ages.AgeInSeason(new DateOnly(1985, 2, 2), "2005-06"));
        Assert.Null(Ages.AgeInSeason(null, "2005-06"));
    }

    [Fact]
    public void Stat_keys_all_accepted_by_value()
    {
        var t = StatTotals.From([Row(30, pts: 20)]);
        foreach (var k in StatKeys.Basic) Assert.NotNull(t.Value(k, StatView.PerGame));
        Assert.True(StatKeys.LowerIsBetter("TOV"));
        Assert.False(StatKeys.LowerIsBetter("PTS"));
        Assert.Equal(["SCORE", "TS%", "rTS%", "EFG%", "USG%", "AST/TO"], StatKeys.Advanced);
    }
}
