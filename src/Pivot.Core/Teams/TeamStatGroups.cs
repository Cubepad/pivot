using Pivot.Core.ViewModels;

namespace Pivot.Core.Teams;

/// <summary>A titled card of team stats.</summary>
public sealed record TeamStatGroup(string Title, IReadOnlyList<TeamStatRow> Rows);

/// <summary>Splits the team stats into the cards of the Team page's overview.</summary>
public static class TeamStatGroups
{
    private static readonly (string Title, string[] Keys)[] Groups =
    [
        ("Scoring", ["pts", "opp_pts", "pace"]),
        ("Shooting", ["fg_pct", "fg3_pct", "ft_pct", "efg_pct"]),
        ("Rebounds and passing", ["reb", "ast", "tov"]),
        ("Ratings", ["ortg", "drtg", "net"]),
    ];

    /// <summary>Rows keep their order within a group. A stat no group names goes in the last one; empty groups are left out.</summary>
    public static IReadOnlyList<TeamStatGroup> Group(IReadOnlyList<TeamStatRow> rows)
    {
        string TitleOf(TeamStatRow r)
        {
            foreach (var (title, keys) in Groups)
                if (keys.Contains(r.Key)) return title;
            return Groups[^1].Title;
        }
        var byTitle = rows.ToLookup(TitleOf);
        return Groups.Where(g => byTitle[g.Title].Any()).Select(g => new TeamStatGroup(g.Title, byTitle[g.Title].ToList())).ToList();
    }
}
