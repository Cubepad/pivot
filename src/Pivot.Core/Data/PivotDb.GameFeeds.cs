using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Players;

namespace Pivot.Core.Data;

// What is fetched for one finished game the first time it is looked at, besides its plays and shots.
public sealed partial class PivotDb
{
    public void SaveRotation(string gameId, IReadOnlyList<Stint> stints, DateTimeOffset at) =>
        Batch("INSERT INTO game_rotations (game_id, fetched_at, data) VALUES ($id, $at, $data) " +
              "ON CONFLICT(game_id) DO UPDATE SET fetched_at = excluded.fetched_at, data = excluded.data", [stints], (c, s) =>
        {
            c.Set("$id", gameId); c.Set("$at", Stamp(at)); c.Set("$data", RotationBlob.Write(s));
        });

    /// <summary>Null when it wasn't stored yet, or can't be read.</summary>
    public IReadOnlyList<Stint>? GetRotation(string gameId) =>
        Query("SELECT data FROM game_rotations WHERE game_id = $id", [("$id", gameId)], r => (byte[])r[0]).FirstOrDefault() is { } data ? RotationBlob.Read(data) : null;

    /// <param name="chances">Null when ESPN has none.</param>
    public void SaveWinChances(string gameId, WinChances? chances, DateTimeOffset at) =>
        Batch("INSERT INTO game_win_chances (game_id, fetched_at, swing, data) VALUES ($id, $at, $s, $data) " +
              "ON CONFLICT(game_id) DO UPDATE SET fetched_at = excluded.fetched_at, swing = excluded.swing, data = excluded.data", [gameId], (c, id) =>
        {
            c.Set("$id", id); c.Set("$at", Stamp(at)); c.Set("$s", chances?.Swing); c.Set("$data", chances is null ? null : WinChanceBlob.Write(chances.Points));
        });

    public StoredChances? GetWinChances(string gameId) =>
        Query("SELECT fetched_at, swing, data FROM game_win_chances WHERE game_id = $id", [("$id", gameId)], r =>
        {
            double? swing = r.IsDBNull(1) ? null : r.GetDouble(1);
            var points = r.IsDBNull(2) ? null : WinChanceBlob.Read((byte[])r[2]);
            return new StoredChances(ParseTime(r.GetString(0)), swing, swing is { } s && points is not null ? new WinChances(points, s) : null);
        }).FirstOrDefault();

    /// <summary>How exciting the game was (<see cref="Excitement"/>); null while its win chances aren't stored.</summary>
    public int? GetExcitement(string gameId) =>
        Query("SELECT swing FROM game_win_chances WHERE game_id = $id AND swing IS NOT NULL", [("$id", gameId)], r => (int?)Excitement.Score(r.GetDouble(0))).FirstOrDefault();

    /// <summary>How many finished regular season games each season has.</summary>
    public IReadOnlyDictionary<string, int> GetFinishedGameCounts() =>
        Query($"SELECT season, COUNT(*) FROM games WHERE season_type = 'Regular Season' AND {Played} GROUP BY season", [], r => (Season: r.GetString(0), Games: r.GetInt32(1)))
            .ToDictionary(r => r.Season, r => r.Games);

    /// <summary>How many games each season had when its averages were worked out.</summary>
    public IReadOnlyDictionary<string, int> GetSeasonAverageCounts() =>
        Query("SELECT season, games FROM season_averages_state", [], r => (Season: r.GetString(0), Games: r.GetInt32(1))).ToDictionary(r => r.Season, r => r.Games);

    /// <summary>Works out the averages of everyone who played at least <paramref name="share"/> of the busiest player's games.</summary>
    public void BuildSeasonAverages(string season, int games, double share) => Atomic(() =>
    {
        // A stat most of a player's games don't have has no average; shooting needs both kinds of attempts.
        static string Average(string stat) => $"CASE WHEN COUNT(l.{stat}) * 2 > COUNT(*) THEN AVG(l.{stat}) END";
        const string tries = "2 * SUM(l.fga + 0.44 * l.fta)";
        Batch("DELETE FROM season_averages WHERE season = $s", [season], (c, s) => c.Set("$s", s));
        Batch($"""
            WITH lines AS (
                SELECT l.player_id, COUNT(*) AS games, {Average("min")} AS min, AVG(l.pts) AS pts, {Average("reb")} AS reb, {Average("ast")} AS ast, {Average("stl")} AS stl,
                       {Average("blk")} AS blk, {Average("fg3m")} AS fg3m, CASE WHEN COUNT(l.fga + l.fta) = COUNT(*) THEN SUM(l.pts) / NULLIF({tries}, 0) END AS ts
                FROM games g JOIN player_game_lines l ON l.game_id = g.game_id WHERE g.season = $s AND g.season_type = 'Regular Season' GROUP BY l.player_id),
            league AS (
                SELECT SUM(l.pts) / NULLIF({tries}, 0) AS ts FROM games g JOIN team_game_lines l ON l.game_id = g.game_id
                WHERE g.season = $s AND g.season_type = 'Regular Season' AND l.fga IS NOT NULL AND l.fta IS NOT NULL)
            INSERT INTO season_averages (season, player_id, games, min, pts, reb, ast, stl, blk, fg3m, ts, rel_ts)
            SELECT $s, player_id, games, min, pts, reb, ast, stl, blk, fg3m, ts, ts - (SELECT ts FROM league) FROM lines WHERE games >= $share * (SELECT MAX(games) FROM lines)
            """, [season], (c, s) => { c.Set("$s", s); c.Set("$share", share); });
        Batch("INSERT INTO season_averages_state (season, games) VALUES ($s, $n) ON CONFLICT(season) DO UPDATE SET games = excluded.games", [season], (c, s) => { c.Set("$s", s); c.Set("$n", games); });
    });

    public IReadOnlyList<SeasonAverages> GetSeasonAverages()
    {
        static double? N(Microsoft.Data.Sqlite.SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
        return Query("SELECT player_id, season, games, min, pts, reb, ast, stl, blk, fg3m, ts, rel_ts FROM season_averages", [],
            r => new SeasonAverages(r.GetInt32(0), r.GetString(1), r.GetInt32(2), N(r, 3), r.GetDouble(4), N(r, 5), N(r, 6), N(r, 7), N(r, 8), N(r, 9), N(r, 10), N(r, 11)));
    }

    /// <summary>The player's name and the team of their last game that season, under its name then.</summary>
    public (string Name, int TeamId, string TeamAbbr) GetPlayerInSeason(int playerId, string season)
    {
        var name = Query("SELECT name FROM players WHERE player_id = $p", [("$p", playerId)], r => r.GetString(0)).FirstOrDefault() ?? "";
        var teamId = Query("SELECT l.team_id FROM player_game_lines l JOIN games g ON g.game_id = l.game_id WHERE l.player_id = $p AND g.season = $s ORDER BY g.date DESC LIMIT 1",
            [("$p", playerId), ("$s", season)], r => r.GetInt32(0)).FirstOrDefault();
        return (name, teamId, GetTeamSeason(teamId, season)?.Abbreviation ?? "");
    }
}
