using System.Globalization;
using Pivot.Core.Shots;

namespace Pivot.Core.Data;

/// <summary>Shots as stored, and when they were fetched.</summary>
public sealed record StoredShots(IReadOnlyList<Shot> Shots, DateTimeOffset FetchedAt);

// Shot charts.
public sealed partial class PivotDb
{
    private static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public void SavePlayerShots(int playerId, string season, string seasonType, IReadOnlyList<Shot> shots, IReadOnlyDictionary<ShotZone, ZoneCount> league, DateTimeOffset at) =>
        SaveSeasonShots("player", playerId, season, seasonType, shots, league, at);

    public void SaveTeamShots(int teamId, string season, string seasonType, IReadOnlyList<Shot> shots, IReadOnlyDictionary<ShotZone, ZoneCount> league, DateTimeOffset at) =>
        SaveSeasonShots("team", teamId, season, seasonType, shots, league, at);

    private void SaveSeasonShots(string whose, int id, string season, string seasonType, IReadOnlyList<Shot> shots, IReadOnlyDictionary<ShotZone, ZoneCount> league, DateTimeOffset at) => Atomic(() =>
    {
        Batch($"INSERT INTO {whose}_shots ({whose}_id, season, season_type, fetched_at, shots, data) VALUES ($p, $s, $t, $at, $n, $d) " +
              $"ON CONFLICT({whose}_id, season, season_type) DO UPDATE SET fetched_at = excluded.fetched_at, shots = excluded.shots, data = excluded.data", [shots], (c, x) =>
        {
            c.Set("$p", id); c.Set("$s", season); c.Set("$t", seasonType); c.Set("$at", Stamp(at)); c.Set("$n", x.Count); c.Set("$d", ShotBlob.Write(x));
        });
        Batch("INSERT INTO zone_averages (season, season_type, zone, made, tried) VALUES ($s, $t, $z, $m, $n) " +
              "ON CONFLICT(season, season_type, zone) DO UPDATE SET made = excluded.made, tried = excluded.tried", league, (c, z) =>
        {
            c.Set("$s", season); c.Set("$t", seasonType); c.Set("$z", (int)z.Key); c.Set("$m", z.Value.Made); c.Set("$n", z.Value.Tried);
        });
    });

    public StoredShots? GetPlayerShots(int playerId, string season, string seasonType) => Stored(
        "SELECT data, fetched_at FROM player_shots WHERE player_id = $p AND season = $s AND season_type = $t", ("$p", playerId), ("$s", season), ("$t", seasonType));

    public StoredShots? GetTeamShots(int teamId, string season, string seasonType) => Stored(
        "SELECT data, fetched_at FROM team_shots WHERE team_id = $p AND season = $s AND season_type = $t", ("$p", teamId), ("$s", season), ("$t", seasonType));

    public void SaveGameShots(string gameId, IReadOnlyList<Shot> shots, DateTimeOffset at) =>
        Batch("INSERT INTO game_shots (game_id, fetched_at, shots, data) VALUES ($g, $at, $n, $d) " +
              "ON CONFLICT(game_id) DO UPDATE SET fetched_at = excluded.fetched_at, shots = excluded.shots, data = excluded.data", [shots], (c, x) =>
        {
            c.Set("$g", gameId); c.Set("$at", Stamp(at)); c.Set("$n", x.Count); c.Set("$d", ShotBlob.Write(x));
        });

    public StoredShots? GetGameShots(string gameId) => Stored("SELECT data, fetched_at FROM game_shots WHERE game_id = $g", ("$g", gameId));

    private StoredShots? Stored(string sql, params (string, object)[] args) =>
        Query(sql, args, r => ShotBlob.Read((byte[])r.GetValue(0)) is { } shots ? new StoredShots(shots, ParseTime(r.GetString(1))) : null).FirstOrDefault();

    public IReadOnlyDictionary<ShotZone, ZoneCount> GetZoneAverages(string season, string seasonType) =>
        Query("SELECT zone, made, tried FROM zone_averages WHERE season = $s AND season_type = $t", [("$s", season), ("$t", seasonType)],
            r => (Zone: (ShotZone)r.GetInt32(0), Count: new ZoneCount(r.GetInt32(1), r.GetInt32(2)))).ToDictionary(x => x.Zone, x => x.Count);

    /// <summary>How many shots the box scores count: what a full chart holds.</summary>
    public int CountPlayerShots(int playerId, string season, string seasonType) => Query(
        "SELECT COALESCE(SUM(l.fga), 0) FROM player_game_lines l JOIN games g USING (game_id) WHERE l.player_id = $p AND g.season = $s AND g.season_type = $t",
        [("$p", playerId), ("$s", season), ("$t", seasonType)], r => r.GetInt32(0))[0];

    public int CountTeamShots(int teamId, string season, string seasonType) => Query(
        "SELECT COALESCE(SUM(l.fga), 0) FROM team_game_lines l JOIN games g USING (game_id) WHERE l.team_id = $p AND g.season = $s AND g.season_type = $t",
        [("$p", teamId), ("$s", season), ("$t", seasonType)], r => r.GetInt32(0))[0];

    public int CountGameShots(string gameId) =>
        Query("SELECT COALESCE(SUM(fga), 0) FROM player_game_lines WHERE game_id = $g", [("$g", gameId)], r => r.GetInt32(0))[0];
}
