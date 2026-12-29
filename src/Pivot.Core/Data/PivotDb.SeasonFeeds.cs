using System.Globalization;
using Pivot.Core.Injuries;
using Pivot.Core.SeasonFeeds;

namespace Pivot.Core.Data;

// Injuries, and what NBA.com works out for whole seasons.
public sealed partial class PivotDb
{
    public void ReplaceInjuries(IEnumerable<Injury> injuries) => Atomic(() =>
    {
        Exec("DELETE FROM injuries");
        Batch("INSERT INTO injuries (player_id, name, team_id, status, part, detail, side, returns, reported) VALUES ($p, $n, $t, $s, $part, $d, $side, $r, $at)", injuries, (c, i) =>
        {
            c.Set("$p", i.PlayerId); c.Set("$n", i.Name); c.Set("$t", i.TeamId); c.Set("$s", i.Status); c.Set("$part", i.Part); c.Set("$d", i.Detail); c.Set("$side", i.Side);
            c.Set("$r", i.Returns is { } day ? FormatDate(day) : null); c.Set("$at", i.Reported is { } at ? Stamp(at) : null);
        });
    });

    /// <summary>Everyone on the stored list, however old it is; <see cref="InjuryService.Read"/> knows that.</summary>
    public IReadOnlyList<Injury> GetInjuries() =>
        Query("SELECT player_id, name, team_id, status, part, detail, side, returns, reported FROM injuries", [], r => new Injury(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetString(3),
            r.GetString(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : ParseDate(r.GetString(7)), r.IsDBNull(8) ? null : ParseTime(r.GetString(8))));

    /// <summary>The players' minutes a game over the season and the one before, so that somebody out since last year still counts for what they are.</summary>
    public IReadOnlyDictionary<int, double> GetUsualMinutes(IReadOnlyList<int> playerIds, string season) => playerIds.Count == 0 ? new Dictionary<int, double>() :
        Query($"SELECT l.player_id, AVG(l.min) FROM player_game_lines l JOIN games g ON g.game_id = l.game_id WHERE l.player_id IN ({string.Join(", ", playerIds)}) " +
              "AND g.season IN ($a, $b) AND g.season_type = 'Regular Season' AND l.min > 0 GROUP BY l.player_id",
            [("$a", season), ("$b", Seasons.Format(Seasons.StartYear(season) - 1))], r => (Id: r.GetInt32(0), Min: r.GetDouble(1))).ToDictionary(r => r.Id, r => r.Min);

    /// <summary>Finished games of a season, or of one team in it.</summary>
    public int CountFinishedGames(string season, string seasonType, int teamId = 0) =>
        Query($"SELECT COUNT(*) FROM games WHERE season = $s AND season_type = $t AND {Played} AND ($id = 0 OR home_team_id = $id OR away_team_id = $id)",
            [("$s", season), ("$t", seasonType), ("$id", teamId)], r => r.GetInt32(0))[0];

    /// <summary>Seasons with a finished game of the type.</summary>
    public IReadOnlyList<string> GetFinishedSeasons(string seasonType) =>
        Query($"SELECT DISTINCT season FROM games WHERE season_type = $t AND {Played} ORDER BY season DESC", [("$t", seasonType)], r => r.GetString(0));

    public (DateTimeOffset FetchedAt, int Games)? GetFeedState(SeasonFeed feed, string season, string seasonType, int teamId = 0) =>
        Query("SELECT fetched_at, games FROM season_feeds WHERE feed = $f AND season = $s AND season_type = $t AND team_id = $id",
            [("$f", feed.ToString()), ("$s", season), ("$t", seasonType), ("$id", teamId)], r => ((DateTimeOffset, int)?)(ParseTime(r.GetString(0)), r.GetInt32(1))).FirstOrDefault();

    public void SetFeedState(SeasonFeed feed, string season, string seasonType, int teamId, DateTimeOffset at, int games) =>
        Batch("INSERT INTO season_feeds (feed, season, season_type, team_id, fetched_at, games) VALUES ($f, $s, $t, $id, $at, $n) " +
              "ON CONFLICT(feed, season, season_type, team_id) DO UPDATE SET fetched_at = excluded.fetched_at, games = excluded.games", [feed], (c, f) =>
        {
            c.Set("$f", f.ToString()); c.Set("$s", season); c.Set("$t", seasonType); c.Set("$id", teamId); c.Set("$at", Stamp(at)); c.Set("$n", games);
        });

    /// <summary>Puts the rows in the place of those stored; an empty answer replaces nothing. Returns how many there were.</summary>
    private int Replace<T>(string table, string columns, string season, string seasonType, int teamId, IReadOnlyList<T> rows, Action<T, Action<string, object?>> bind)
    {
        if (rows.Count == 0) return 0;
        Atomic(() =>
        {
            using (var del = Cmd($"DELETE FROM {table} WHERE season = $s AND season_type = $t" + (teamId > 0 ? " AND team_id = $id" : "")))
            {
                del.Set("$s", season);
                del.Set("$t", seasonType);
                if (teamId > 0) del.Set("$id", teamId);
                del.ExecuteNonQuery();
            }
            var names = columns.Split(", ");
            Batch($"INSERT OR REPLACE INTO {table} (season, season_type, {columns}) VALUES ($s, $t, {string.Join(", ", names.Select(n => "$" + n))})", rows, (c, row) =>
            {
                c.Set("$s", season);
                c.Set("$t", seasonType);
                bind(row, (name, value) => c.Set("$" + name, value));
            });
        });
        return rows.Count;
    }

    public int ReplaceRatings(string season, string seasonType, IReadOnlyList<PlayerRatings> rows) =>
        Replace("season_ratings", "player_id, team_id, games, minutes, usage, off_rating, def_rating", season, seasonType, 0, rows, (r, set) =>
        {
            set("player_id", r.PlayerId); set("team_id", r.TeamId); set("games", r.Games); set("minutes", r.Minutes); set("usage", r.Usage); set("off_rating", r.Off); set("def_rating", r.Def);
        });

    public IReadOnlyDictionary<int, PlayerRatings> GetRatings(string season, string seasonType) =>
        Query("SELECT player_id, team_id, games, minutes, usage, off_rating, def_rating FROM season_ratings WHERE season = $s AND season_type = $t", [("$s", season), ("$t", seasonType)],
            r => new PlayerRatings(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6))).ToDictionary(r => r.PlayerId);

    public int ReplaceClutch(string season, string seasonType, IReadOnlyList<ClutchLine> rows) =>
        Replace("season_clutch", "player_id, team_id, games, wins, minutes, pts, reb, ast, stl, blk, tov, fgm, fga, fg3m, fg3a, ftm, fta, plus_minus", season, seasonType, 0, rows, (r, set) =>
        {
            set("player_id", r.PlayerId); set("team_id", r.TeamId); set("games", r.Games); set("wins", r.Wins); set("minutes", r.Minutes);
            set("pts", r.Pts); set("reb", r.Reb); set("ast", r.Ast); set("stl", r.Stl); set("blk", r.Blk); set("tov", r.Tov);
            set("fgm", r.Fgm); set("fga", r.Fga); set("fg3m", r.Fg3m); set("fg3a", r.Fg3a); set("ftm", r.Ftm); set("fta", r.Fta); set("plus_minus", r.PlusMinus);
        });

    public IReadOnlyDictionary<int, ClutchLine> GetClutch(string season, string seasonType) =>
        Query("SELECT player_id, team_id, games, wins, minutes, pts, reb, ast, stl, blk, tov, fgm, fga, fg3m, fg3a, ftm, fta, plus_minus FROM season_clutch WHERE season = $s AND season_type = $t",
            [("$s", season), ("$t", seasonType)], r => new ClutchLine(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetDouble(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8),
                r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15), r.GetInt32(16), r.GetInt32(17))).ToDictionary(r => r.PlayerId);

    public int ReplaceLineups(string season, string seasonType, int teamId, IReadOnlyList<Lineup> rows) =>
        Replace("lineups", "team_id, players, games, minutes, off_rating, def_rating", season, seasonType, teamId, rows, (r, set) =>
        {
            set("team_id", r.TeamId); set("players", string.Join('-', r.Players)); set("games", r.Games); set("minutes", r.Minutes); set("off_rating", r.Off); set("def_rating", r.Def);
        });

    /// <summary>The team's five-man groups, the one with most minutes first.</summary>
    public IReadOnlyList<Lineup> GetLineups(int teamId, string season, string seasonType) =>
        Query("SELECT players, games, minutes, off_rating, def_rating FROM lineups WHERE season = $s AND season_type = $t AND team_id = $id ORDER BY minutes DESC, players",
            [("$s", season), ("$t", seasonType), ("$id", teamId)], r => new Lineup(teamId, r.GetString(0).Split('-').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToList(),
                r.GetInt32(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4)));

    public int ReplaceOnOff(string season, string seasonType, int teamId, IReadOnlyList<OnOffLine> rows) =>
        Replace("on_off", "team_id, player_id, on_minutes, on_off_rating, on_def_rating, off_minutes, off_off_rating, off_def_rating", season, seasonType, teamId, rows, (r, set) =>
        {
            set("team_id", r.TeamId); set("player_id", r.PlayerId); set("on_minutes", r.OnMinutes); set("on_off_rating", r.OnOff); set("on_def_rating", r.OnDef);
            set("off_minutes", r.OffMinutes); set("off_off_rating", r.OffOff); set("off_def_rating", r.OffDef);
        });

    /// <summary>The team with and without each of its players, the one with most minutes first.</summary>
    public IReadOnlyList<OnOffLine> GetOnOff(int teamId, string season, string seasonType) =>
        Query("SELECT player_id, on_minutes, on_off_rating, on_def_rating, off_minutes, off_off_rating, off_def_rating FROM on_off WHERE season = $s AND season_type = $t AND team_id = $id " +
              "ORDER BY on_minutes DESC, player_id", [("$s", season), ("$t", seasonType), ("$id", teamId)],
            r => new OnOffLine(teamId, r.GetInt32(0), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6)));
}
