using System.Globalization;
using Microsoft.Data.Sqlite;
using Pivot.Core.Awards;

namespace Pivot.Core.Data;

// Awards and the draft.
public sealed partial class PivotDb
{
    /// <summary>What NBA.com said about a player, in place of what it said before, and when it was asked.</summary>
    public void ReplaceAwards(int playerId, IReadOnlyList<PlayerAward> awards, DateTimeOffset at) => Atomic(() =>
    {
        Batch("DELETE FROM player_awards WHERE player_id = $id", [playerId], (c, id) => c.Set("$id", id));
        Batch("INSERT INTO player_awards (player_id, award, season, end_year, team_no, team, times, dates) VALUES ($id, $award, $season, $year, $no, $team, $times, $dates)", awards, (c, a) =>
        {
            c.Set("$id", playerId); c.Set("$award", a.Award); c.Set("$season", a.Season); c.Set("$year", a.EndYear);
            c.Set("$no", a.TeamNo); c.Set("$team", a.Team); c.Set("$times", a.Times); c.Set("$dates", a.Dates);
        });
        Batch("INSERT INTO award_checks (player_id, fetched_at) VALUES ($id, $at) ON CONFLICT(player_id) DO UPDATE SET fetched_at = excluded.fetched_at",
            [playerId], (c, id) => { c.Set("$id", id); c.Set("$at", at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)); });
    });

    public IReadOnlyList<PlayerAward> GetAwards(int playerId) =>
        Query("SELECT player_id, award, season, team_no, team, times, dates FROM player_awards WHERE player_id = $id ORDER BY end_year", [("$id", playerId)], ReadAward);

    internal static PlayerAward ReadAward(SqliteDataReader r) =>
        new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3), r.GetString(4), r.GetInt32(5), r.GetString(6));

    /// <summary>When NBA.com was last asked about the player's awards; null when it never was.</summary>
    public DateTimeOffset? AwardsCheckedAt(int playerId) =>
        Query("SELECT fetched_at FROM award_checks WHERE player_id = $id", [("$id", playerId)], r => (DateTimeOffset?)ParseTime(r.GetString(0))).FirstOrDefault();

    /// <summary>
    /// The players to ask about, most career points first, so that nearly every award is in long before the last player is.
    /// Those active since <paramref name="activeYear"/> are due when last asked before <paramref name="activeBefore"/>, the others before <paramref name="retiredBefore"/>.
    /// </summary>
    public IReadOnlyList<int> GetPlayersDueAwards(int activeYear, DateTimeOffset activeBefore, DateTimeOffset retiredBefore) => Query(
        "SELECT p.player_id FROM players p LEFT JOIN award_checks c ON c.player_id = p.player_id " +
        "WHERE c.fetched_at IS NULL OR c.fetched_at < CASE WHEN p.to_year >= $year THEN $active ELSE $retired END " +
        "ORDER BY (SELECT SUM(l.pts) FROM player_game_lines l WHERE l.player_id = p.player_id) DESC, p.player_id",
        [("$year", activeYear), ("$active", activeBefore.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)), ("$retired", retiredBefore.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))],
        r => r.GetInt32(0));

    /// <summary>How many players have been asked about, of all there are.</summary>
    public (int Checked, int Total) AwardProgress() =>
        Query("SELECT (SELECT COUNT(*) FROM players p JOIN award_checks c ON c.player_id = p.player_id), (SELECT COUNT(*) FROM players)", [], r => (r.GetInt32(0), r.GetInt32(1)))[0];

    public void ReplaceDraft(IReadOnlyList<DraftPick> picks) => Atomic(() =>
    {
        Exec("DELETE FROM draft_picks");
        Batch("INSERT INTO draft_picks (player_id, name, year, round, pick, overall, team_id, team, origin) VALUES ($id, $name, $year, $round, $pick, $overall, $teamId, $team, $origin)", picks, (c, p) =>
        {
            c.Set("$id", p.PlayerId); c.Set("$name", p.Name); c.Set("$year", p.Year); c.Set("$round", p.Round); c.Set("$pick", p.Pick);
            c.Set("$overall", p.Overall); c.Set("$teamId", p.TeamId); c.Set("$team", p.Team); c.Set("$origin", p.Origin);
        });
    });

    /// <summary>The pick that brought the player into the league; the last one for a player drafted twice.</summary>
    public DraftPick? GetDraftPick(int playerId) =>
        Query("SELECT player_id, name, year, round, pick, overall, team_id, team, origin FROM draft_picks WHERE player_id = $id ORDER BY year DESC LIMIT 1", [("$id", playerId)], ReadPick).FirstOrDefault();

    public int? LatestDraftYear() => Query("SELECT MAX(year) FROM draft_picks", [], r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0))[0];

    /// <summary>The colleges, clubs and schools players were drafted from, by their name in lower case without accents or full stops.</summary>
    internal IReadOnlyDictionary<string, string> GetDraftOrigins()
    {
        var known = new Dictionary<string, string>();
        foreach (var name in Query("SELECT origin FROM draft_picks WHERE origin <> '' GROUP BY origin ORDER BY COUNT(*) DESC", [], r => r.GetString(0)))
            known.TryAdd(Fold(name)!.Replace(".", "").Replace("'", ""), name);
        return known;
    }

    internal static DraftPick ReadPick(SqliteDataReader r)
    {
        int? N(int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        return new DraftPick(r.GetInt32(0), r.GetString(1), r.GetInt32(2), N(3), N(4), N(5), r.GetInt32(6), r.GetString(7), r.GetString(8));
    }
}
