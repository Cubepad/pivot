using System.Globalization;

namespace Pivot.Core.Data;

// Stats of quarters and overtimes.
public sealed partial class PivotDb
{
    /// <summary>The sync state's season type for a season's quarters: its time is when they were last asked for.</summary>
    public const string QuartersType = "Quarters";

    /// <summary>The columns of a quarter, each with the quarter's number after its name. Players also have the seconds, "sec".</summary>
    internal static readonly string[] QuarterStats = ["pts", "reb", "oreb", "dreb", "ast", "stl", "blk", "tov", "pf", "fgm", "fga", "fg3m", "fg3a", "ftm", "fta", "plus_minus"];

    /// <param name="periods">Quarters 1 to 4, then 5 for the overtimes. A game is always given whole.</param>
    public void SaveQuarters(IReadOnlyList<IReadOnlyList<PlayerGameLine>> periods, IReadOnlyList<IReadOnlyList<TeamGameLine>> teams) => Atomic(() =>
    {
        static int?[] Stats(params int?[] stats) => stats;
        SaveQuarters("player", periods.SelectMany((lines, i) => lines.Select(l => (l.GameId, l.PlayerId, l.TeamId, Period: i + 1, Stats: Stats((int)Math.Round((l.Min ?? 0) * 60),
            l.Pts, l.Reb, l.Oreb, l.Dreb, l.Ast, l.Stl, l.Blk, l.Tov, l.Pf, l.Fgm, l.Fga, l.Fg3m, l.Fg3a, l.Ftm, l.Fta, l.PlusMinus)))));
        SaveQuarters("team", teams.SelectMany((lines, i) => lines.Select(l => (l.GameId, l.TeamId, l.TeamId, Period: i + 1, Stats: Stats(
            l.Pts, l.Reb, l.Oreb, l.Dreb, l.Ast, l.Stl, l.Blk, l.Tov, l.Pf, l.Fgm, l.Fga, l.Fg3m, l.Fg3a, l.Ftm, l.Fta, l.PlusMinus)))));
    });

    private void SaveQuarters(string whose, IEnumerable<(string GameId, int Id, int TeamId, int Period, int?[] Stats)> lines)
    {
        var player = whose == "player";
        string[] stats = player ? ["sec", .. QuarterStats] : QuarterStats;
        var columns = Enumerable.Range(1, 5).SelectMany(q => stats.Select(s => $"{s}{q}")).ToList();
        // In the order of the key: that leaves no holes in the file.
        var rows = lines.GroupBy(l => (l.GameId, l.Id)).OrderBy(g => g.Key.GameId, StringComparer.Ordinal).ThenBy(g => g.Key.Id);
        Batch($"INSERT OR REPLACE INTO {whose}_quarters (game_id, {whose}_id, {(player ? "team_id, " : "")}{string.Join(", ", columns)}) " +
            $"VALUES ($game, $id, {(player ? "$team, " : "")}{string.Join(", ", columns.Select(c => "$" + c))})", rows, (c, row) =>
        {
            c.Set("$game", row.Key.GameId); c.Set("$id", row.Key.Id);
            if (player) c.Set("$team", row.First().TeamId);
            foreach (var column in columns) c.Set("$" + column, null);
            foreach (var line in row)
                for (var i = 0; i < stats.Length; i++) c.Set($"${stats[i]}{line.Period}", line.Stats[i] ?? 0);
        });
    }

    /// <summary>The season's finished games.</summary>
    public IReadOnlySet<string> GetFinishedGames(string season) =>
        Query("SELECT game_id FROM games WHERE season = $s AND home_pts IS NOT NULL AND away_pts IS NOT NULL", [("$s", season)], r => r.GetString(0)).ToHashSet();

    /// <summary>The day of the first finished game from <paramref name="since"/> on without its quarters, or null when none lacks them.</summary>
    public DateOnly? FirstGameWithoutQuarters(string season, DateOnly since) => Query(
        "SELECT MIN(g.date) FROM games g WHERE g.season = $s AND g.date >= $d AND g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL " +
        "AND NOT EXISTS (SELECT 1 FROM team_quarters l WHERE l.game_id = g.game_id)",
        [("$s", season), ("$d", since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))],
        r => r.IsDBNull(0) ? (DateOnly?)null : DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture))[0];

    /// <summary>The seasons with a finished game, newest first.</summary>
    public IReadOnlyList<string> GetPlayedSeasons() =>
        Query("SELECT DISTINCT season FROM games WHERE home_pts IS NOT NULL ORDER BY season DESC", [], r => r.GetString(0)).ToList();
}
