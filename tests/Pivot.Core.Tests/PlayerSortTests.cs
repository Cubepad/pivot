using Pivot.Core.Data;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class PlayerSortTests
{
    private static BoxRow Row(int id, double min, int pts, double? score, int fgm = 0, int fga = 0) =>
        new(id, $"P{id}", "", "", pts, 0, 0, 0, 0, 0, 0, "", "", "", "", score,
            new PlayerGameLine("G", id, 1, min, pts, 0, 0, 0, 0, 0, 0, 0, 0, fgm, fga, 0, 0, 0, 0, 0));

    private static readonly BoxRow[] Box = [Row(1, 36, 12, 6.8, 5, 12), Row(2, 30, 25, 8.4, 9, 20), Row(3, 6, 4, null, 2, 2), Row(4, 24, 12, 7.1, 5, 7)];

    [Fact]
    public void Players_are_sorted_by_score_first_and_those_without_one_come_last_either_way()
    {
        Assert.Equal([2, 4, 1, 3], PlayerSort.Default.Order(Box).Select(r => r.PlayerId));
        Assert.Equal([1, 4, 2, 3], PlayerSort.Default.By("SCORE").Order(Box).Select(r => r.PlayerId));
    }

    [Fact]
    public void Another_column_starts_highest_first_and_ties_go_to_the_most_minutes()
    {
        var points = PlayerSort.Default.By("PTS");
        Assert.Equal(new PlayerSort("PTS", true), points);
        Assert.Equal([2, 1, 4, 3], points.Order(Box).Select(r => r.PlayerId));
        Assert.Equal([3, 1, 4, 2], points.By("PTS").Order(Box).Select(r => r.PlayerId));
        Assert.Equal([1, 2, 4, 3], points.By("MIN").Order(Box).Select(r => r.PlayerId));
        Assert.Equal([2, 4, 1, 3], points.By("FG").Order(Box).Select(r => r.PlayerId)); // 5 of 7 before 5 of 12
        Assert.Equal(("PTS \u2193", "PTS \u2191", "MIN"), (points.Heading("PTS", "PTS"), points.By("PTS").Heading("PTS", "PTS"), points.Heading("MIN", "MIN")));
    }

    [Fact]
    public void True_shooting_sorts_by_its_share_and_players_without_a_shot_come_last()
    {
        BoxRow[] box = [Row(1, 36, 20, 7, 8, 20), Row(2, 30, 20, 7, 8, 10), Row(3, 6, 0, null)];
        Assert.Equal([2, 1, 3], PlayerSort.Default.By("TS%").Order(box).Select(r => r.PlayerId));
        Assert.Equal([1, 2, 3], PlayerSort.Default.By("TS%").By("TS%").Order(box).Select(r => r.PlayerId));
        Assert.Equal(27 / (2 * (17 + 0.44 * 6)), StatTotals.Ts(27, 17, 6)!.Value, 10);
        Assert.Null(StatTotals.Ts(0, 0, 0));
    }

    [Fact]
    public void A_roster_is_sorted_per_game()
    {
        static RosterRow Man(int id, int games, int pts, int fg3a) => new(id, $"P{id}", games, "", "", "", "", "", "", "", 7,
            new RosterLine(id, $"P{id}", games, 20 * games, pts, 0, 0, 0, 0, 0, 0, 0, fg3a / 2, fg3a, 0, 0, 0, 0));
        RosterRow[] roster = [Man(1, 20, 200, 0), Man(2, 5, 100, 10)];
        Assert.Equal([2, 1], PlayerSort.Default.By("PTS").Order(roster).Select(r => r.PlayerId));
        Assert.Equal([1, 2], PlayerSort.Default.By("GP").Order(roster).Select(r => r.PlayerId));
        Assert.Equal([2, 1], PlayerSort.Default.By("3P%").By("3P%").Order(roster).Select(r => r.PlayerId)); // no threes tried: last
    }
}
