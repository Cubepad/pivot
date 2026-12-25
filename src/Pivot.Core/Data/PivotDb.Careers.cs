using Pivot.Core.StatSearch;

namespace Pivot.Core.Data;

/// <summary>A career so far in regular season games.</summary>
/// <param name="TeamId">The team of the latest game.</param>
/// <param name="Totals">By stat: the whole career, and this season's part of it. Games are one of them.</param>
public sealed record CareerSoFar(int PlayerId, string Name, int TeamId, int SeasonGames, IReadOnlyDictionary<string, (int Total, int Season)> Totals);

// Career totals.
public sealed partial class PivotDb
{
    private static readonly string[] CareerStats = ["PTS", "REB", "AST", "FG3M", "STL", "BLK"];

    /// <summary>
    /// The careers of everyone who played in the season on or after a day. A player with a season that isn't downloaded yet is
    /// left out: their total would be wrong.
    /// </summary>
    public IReadOnlyList<CareerSoFar> GetCareersOf(string season, DateOnly since)
    {
        var played = Query(
            "SELECT l.player_id, p.name, p.from_year, l.team_id, MAX(g.date) FROM games g JOIN player_game_lines l ON l.game_id = g.game_id JOIN players p ON p.player_id = l.player_id " +
            "WHERE g.season = $s AND g.season_type = $t AND g.home_pts IS NOT NULL AND l.min IS NOT 0 GROUP BY l.player_id HAVING MAX(g.date) >= $d",
            [("$s", season), ("$t", SeasonTypes.Regular), ("$d", FormatDate(since))], r => (Id: r.GetInt32(0), Name: r.GetString(1), From: r.GetInt32(2), Team: r.GetInt32(3)));
        var stored = Query("SELECT season FROM sync_state WHERE season_type = $t AND completed_at IS NOT NULL", [("$t", SeasonTypes.Regular)], r => Seasons.StartYear(r.GetString(0))).ToHashSet();
        var last = Seasons.StartYear(season);
        var whole = played.Where(p => p.From > 0 && Enumerable.Range(p.From, Math.Max(0, last - p.From)).All(stored.Contains)).ToDictionary(p => p.Id);
        if (whole.Count == 0) return [];

        var sums = string.Concat(CareerStats.Select(StatNames.Column).Select(c => $", SUM(l.{c}), SUM(CASE WHEN g.season = $s THEN l.{c} END)"));
        return Query(
            $"SELECT l.player_id, COUNT(*), SUM(g.season = $s){sums} FROM player_game_lines l CROSS JOIN games g ON g.game_id = l.game_id " +
            $"WHERE l.player_id IN ({string.Join(", ", whole.Keys)}) AND g.season_type = $t AND g.home_pts IS NOT NULL AND l.min IS NOT 0 GROUP BY l.player_id",
            [("$s", season), ("$t", SeasonTypes.Regular)], r =>
            {
                int At(int i) => r.IsDBNull(i) ? 0 : r.GetInt32(i);
                var p = whole[r.GetInt32(0)];
                var totals = CareerStats.Select((stat, i) => (stat, (At(3 + 2 * i), At(4 + 2 * i)))).ToDictionary(x => x.stat, x => x.Item2);
                totals[StatNames.Games] = (At(1), At(2));
                return new CareerSoFar(p.Id, p.Name, p.Team, At(2), totals);
            });
    }
}
