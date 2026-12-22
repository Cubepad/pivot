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

    /// <summary>The group a stat belongs to; one no group names goes in the last.</summary>
    public static string TitleOf(string key) => (Groups.FirstOrDefault(g => g.Keys.Contains(key)) is { Title: { } title } ? title : null) ?? Groups[^1].Title;

    /// <summary>Rows keep their order within a group. A stat no group names goes in the last one; empty groups are left out.</summary>
    public static IReadOnlyList<TeamStatGroup> Group(IReadOnlyList<TeamStatRow> rows)
    {
        var byTitle = rows.ToLookup(r => TitleOf(r.Key));
        return Groups.Where(g => byTitle[g.Title].Any()).Select(g => new TeamStatGroup(g.Title, byTitle[g.Title].ToList())).ToList();
    }
}
