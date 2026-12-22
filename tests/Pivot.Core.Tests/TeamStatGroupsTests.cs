using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class TeamStatGroupsTests
{
    private static TeamStatRow Row(string key) => new(key, key, "1.0", "1st");

    [Fact]
    public void Every_team_stat_lands_in_one_of_four_groups()
    {
        var rows = TeamStatText.Rows.Select(r => Row(r.Key)).ToList();
        var groups = TeamStatGroups.Group(rows);
        Assert.Equal(new[] { "Scoring", "Shooting", "Rebounds and passing", "Ratings" }, groups.Select(g => g.Title));
        Assert.Equal(new[] { "pts", "opp_pts", "pace" }, groups[0].Rows.Select(r => r.Key));
        Assert.Equal(rows.Count, groups.Sum(g => g.Rows.Count));
    }

    [Fact]
    public void A_place_reads_without_the_number_of_teams_and_fills_from_the_top()
    {
        var row = new TeamStatRow("reb", "Rebounds", "40.6", "T-29th of 30", 29, 30);
        Assert.Equal("T-29th", row.PlaceText);
        Assert.Equal(2 / 30.0, row.Standing, 9);
        Assert.Equal(1.0, (row with { Place = 1 }).Standing);
        Assert.Equal((0.0, "\u2014"), ((row with { Place = null, Rank = "\u2014" }).Standing, (row with { Rank = "\u2014" }).PlaceText));
    }

    [Fact]
    public void An_unknown_stat_is_kept_and_empty_groups_are_left_out()
    {
        Assert.Equal(new[] { "Ratings" }, TeamStatGroups.Group(new[] { Row("new_stat") }).Select(g => g.Title));
        Assert.Empty(TeamStatGroups.Group([]));
    }
}
