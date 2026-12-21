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
    public void An_unknown_stat_is_kept_and_empty_groups_are_left_out()
    {
        Assert.Equal(new[] { "Ratings" }, TeamStatGroups.Group(new[] { Row("new_stat") }).Select(g => g.Title));
        Assert.Empty(TeamStatGroups.Group([]));
    }
}
