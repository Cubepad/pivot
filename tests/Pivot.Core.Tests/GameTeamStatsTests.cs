using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class GameTeamStatsTests
{
    private static TeamGameLine Line(int team, int? reb = 40, int? tov = 12, int fgm = 40, int? fga = 80, int? threes = 10, int? tried = 30, int ftm = 0, int? fta = 0) =>
        new("G", team, team == 1, true, 100, reb, 10, 30, 25, 7, 5, tov, 20, fgm, fga, threes, tried, ftm, fta, 0);

    [Fact]
    public void Compares_shares_and_counts_and_says_who_did_better()
    {
        var rows = GameTeamStats.Compare(Line(2, reb: 30, tov: 10), Line(1, fgm: 30));
        GameTeamStat Row(string label) => rows.Single(r => r.Label == label);
        Assert.Equal(["Field goals", "Three-pointers", "Free throws", "Rebounds", "Offensive rebounds", "Assists", "Steals", "Blocks", "Turnovers", "Fouls"], rows.Select(r => r.Label));
        Assert.Equal(new GameTeamStat("Field goals", "50.0%", "37.5%", "40 of 80", "30 of 80", 0.5, 0.375, GameSide.Away), Row("Field goals"));
        Assert.Equal(new GameTeamStat("Rebounds", "30", "40", "", "", 0.75, 1, GameSide.Home), Row("Rebounds"));
        Assert.Equal(GameSide.Away, Row("Turnovers").Better); // fewer
        Assert.Null(Row("Three-pointers").Better);
        Assert.Equal(("\u2014", null), (Row("Free throws").Away, Row("Free throws").Better)); // none tried
    }

    [Fact]
    public void Leaves_out_what_wasnt_recorded_for_both()
    {
        var rows = GameTeamStats.Compare(Line(2, reb: null, threes: null), Line(1, fta: null));
        Assert.Equal(["Field goals", "Offensive rebounds", "Assists", "Steals", "Blocks", "Turnovers", "Fouls"], rows.Select(r => r.Label));
    }

    [Fact]
    public void Adds_up_the_players_of_a_game_that_is_on()
    {
        static PlayerGameLine P(int id, int pts, int? reb) => new("G", id, 1, 20, pts, reb, 1, 2, 3, 1, 0, 2, 4, 5, 11, 1, 4, 2, 3, 6);
        var sum = GameTeamStats.Sum("G", 1, true, [P(1, 13, 6), P(2, 9, null)]);
        Assert.Equal((22, null, 6, 10, 22, 8), (sum.Pts, sum.Reb, sum.Ast, sum.Fgm, sum.Fga, sum.Fg3a));
        Assert.Empty(GameTeamStats.Compare(GameTeamStats.Sum("G", 2, false, []), GameTeamStats.Sum("G", 1, true, []))); // before the first shot
    }
}
