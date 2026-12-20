using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Pivot.Core.Data;

public sealed class PivotDb : IDisposable
{
    private const string StatCols = "pts, reb, oreb, dreb, ast, stl, blk, tov, pf, fgm, fga, fg3m, fg3a, ftm, fta, plus_minus";
    private const string StatParams = "$pts, $reb, $oreb, $dreb, $ast, $stl, $blk, $tov, $pf, $fgm, $fga, $fg3m, $fg3a, $ftm, $fta, $pm";
    private const string StatUpdate = "pts=excluded.pts, reb=excluded.reb, oreb=excluded.oreb, dreb=excluded.dreb, ast=excluded.ast, stl=excluded.stl, blk=excluded.blk, tov=excluded.tov, pf=excluded.pf, fgm=excluded.fgm, fga=excluded.fga, fg3m=excluded.fg3m, fg3a=excluded.fg3a, ftm=excluded.ftm, fta=excluded.fta, plus_minus=excluded.plus_minus";

    private readonly SqliteConnection _conn;
    private SqliteTransaction? _tx;

    public PivotDb(string connectionString)
    {
        _conn = new SqliteConnection(connectionString);
        _conn.Open();
        _conn.CreateFunction<string?, string?>("fold", Fold, isDeterministic: true);
    }

    /// <summary>Accent- and case-insensitive form for search: "Dončić" → "doncic".</summary>
    internal static string? Fold(string? text)
    {
        if (text == null) return null;
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public void Dispose() => _conn.Dispose();

    public void Migrate() => Migrate(Migrations.Load());

    // Test seam: runs only the version 1 schema.
    internal void MigrateBaseOnly() => Migrate(Array.Empty<(int, string)>());

    internal void Migrate(IReadOnlyList<(int Version, string Sql)> steps)
    {
        Exec("PRAGMA journal_mode=WAL");
        Exec(Migrations.ReadResource("Pivot.Core.Data.Schema.sql"));
        Exec("INSERT INTO schema_version (version) SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM schema_version)");
        foreach (var step in steps.OrderBy(s => s.Version))
        {
            if (step.Version <= SchemaVersion) continue;
            InTransaction<int>(db =>
            {
                db.Exec(step.Sql);
                using var cmd = db.Cmd("UPDATE schema_version SET version = $v");
                cmd.Set("$v", step.Version);
                cmd.ExecuteNonQuery();
                return 0;
            });
        }
    }

    public int SchemaVersion
    {
        get
        {
            using var cmd = Cmd("SELECT MAX(version) FROM schema_version");
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }
    }

    public T InTransaction<T>(Func<PivotDb, T> work)
    {
        if (_tx != null) throw new InvalidOperationException("Nested transactions are not supported.");
        _tx = _conn.BeginTransaction();
        try
        {
            var result = work(this);
            _tx.Commit();
            return result;
        }
        catch
        {
            try { _tx.Rollback(); } catch (InvalidOperationException) { }
            throw;
        }
        finally
        {
            _tx.Dispose();
            _tx = null;
        }
    }

    // Test helper: single scalar query.
    internal object? Scalar(string sql)
    {
        using var cmd = Cmd(sql);
        return cmd.ExecuteScalar();
    }

    public void UpsertTeamSeasons(IEnumerable<TeamSeason> rows) => Batch(
        "INSERT INTO team_seasons (team_id, season, city, name, abbreviation) VALUES ($id, $season, $city, $name, $abbr) " +
        "ON CONFLICT(team_id, season) DO UPDATE SET city=excluded.city, name=excluded.name, abbreviation=excluded.abbreviation",
        rows, (c, r) =>
        {
            c.Set("$id", r.TeamId); c.Set("$season", r.Season); c.Set("$city", r.City);
            c.Set("$name", r.Name); c.Set("$abbr", r.Abbreviation);
        });

    public void UpsertPlayers(IEnumerable<Player> rows) => Batch(
        "INSERT INTO players (player_id, name, from_year, to_year) VALUES ($id, $name, $from, $to) " +
        "ON CONFLICT(player_id) DO UPDATE SET name=excluded.name, from_year=excluded.from_year, to_year=excluded.to_year",
        rows, (c, r) =>
        {
            c.Set("$id", r.PlayerId); c.Set("$name", r.Name); c.Set("$from", r.FromYear); c.Set("$to", r.ToYear);
        });

    public void UpsertGames(IEnumerable<Game> rows) => Batch(
        "INSERT INTO games (game_id, season, season_type, date, home_team_id, away_team_id, home_pts, away_pts) " +
        "VALUES ($id, $season, $type, $date, $home, $away, $hp, $ap) " +
        "ON CONFLICT(game_id) DO UPDATE SET season=excluded.season, season_type=excluded.season_type, date=excluded.date, " +
        "home_team_id=excluded.home_team_id, away_team_id=excluded.away_team_id, home_pts=excluded.home_pts, away_pts=excluded.away_pts",
        rows, (c, r) =>
        {
            c.Set("$id", r.GameId); c.Set("$season", r.Season); c.Set("$type", r.SeasonType);
            c.Set("$date", r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            c.Set("$home", r.HomeTeamId); c.Set("$away", r.AwayTeamId); c.Set("$hp", r.HomePts); c.Set("$ap", r.AwayPts);
        });

    public void UpsertPlayerGameLines(IEnumerable<PlayerGameLine> rows) => Batch(
        $"INSERT INTO player_game_lines (game_id, player_id, team_id, min, {StatCols}) " +
        $"VALUES ($game, $player, $team, $min, {StatParams}) " +
        $"ON CONFLICT(game_id, player_id) DO UPDATE SET team_id=excluded.team_id, min=excluded.min, {StatUpdate}",
        rows, (c, r) =>
        {
            c.Set("$game", r.GameId); c.Set("$player", r.PlayerId); c.Set("$team", r.TeamId); c.Set("$min", r.Min);
            c.Set("$pts", r.Pts); c.Set("$reb", r.Reb); c.Set("$oreb", r.Oreb); c.Set("$dreb", r.Dreb);
            c.Set("$ast", r.Ast); c.Set("$stl", r.Stl); c.Set("$blk", r.Blk); c.Set("$tov", r.Tov); c.Set("$pf", r.Pf);
            c.Set("$fgm", r.Fgm); c.Set("$fga", r.Fga); c.Set("$fg3m", r.Fg3m); c.Set("$fg3a", r.Fg3a);
            c.Set("$ftm", r.Ftm); c.Set("$fta", r.Fta); c.Set("$pm", r.PlusMinus);
        });

    public void UpsertTeamGameLines(IEnumerable<TeamGameLine> rows) => Batch(
        $"INSERT INTO team_game_lines (game_id, team_id, is_home, won, {StatCols}) " +
        $"VALUES ($game, $team, $home, $won, {StatParams}) " +
        $"ON CONFLICT(game_id, team_id) DO UPDATE SET is_home=excluded.is_home, won=excluded.won, {StatUpdate}",
        rows, (c, r) =>
        {
            c.Set("$game", r.GameId); c.Set("$team", r.TeamId); c.Set("$home", r.IsHome ? 1 : 0); c.Set("$won", r.Won ? 1 : 0);
            c.Set("$pts", r.Pts); c.Set("$reb", r.Reb); c.Set("$oreb", r.Oreb); c.Set("$dreb", r.Dreb);
            c.Set("$ast", r.Ast); c.Set("$stl", r.Stl); c.Set("$blk", r.Blk); c.Set("$tov", r.Tov); c.Set("$pf", r.Pf);
            c.Set("$fgm", r.Fgm); c.Set("$fga", r.Fga); c.Set("$fg3m", r.Fg3m); c.Set("$fg3a", r.Fg3a);
            c.Set("$ftm", r.Ftm); c.Set("$fta", r.Fta); c.Set("$pm", r.PlusMinus);
        });

    public void ReplaceStandings(string season, IEnumerable<StandingRow> rows)
    {
        Atomic(() =>
        {
            using (var del = Cmd("DELETE FROM standings WHERE season = $season"))
            {
                del.Set("$season", season);
                del.ExecuteNonQuery();
            }
            InsertStandings(rows);
        });
    }

    private void InsertStandings(IEnumerable<StandingRow> rows)
    {
        using var cmd = Cmd(
            "INSERT INTO standings (season, team_id, conference, conf_rank, wins, losses, win_pct, games_back, home, road, last10, streak) " +
            "VALUES ($season, $team, $conf, $rank, $w, $l, $pct, $gb, $home, $road, $last10, $streak)");
        foreach (var r in rows)
        {
            cmd.Set("$season", r.Season); cmd.Set("$team", r.TeamId); cmd.Set("$conf", r.Conference);
            cmd.Set("$rank", r.ConfRank); cmd.Set("$w", r.Wins); cmd.Set("$l", r.Losses);
            cmd.Set("$pct", r.WinPct); cmd.Set("$gb", r.GamesBack); cmd.Set("$home", r.Home);
            cmd.Set("$road", r.Road); cmd.Set("$last10", r.Last10); cmd.Set("$streak", r.Streak);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetSyncState(SeasonSyncState s)
    {
        using var cmd = Cmd(
            "INSERT INTO sync_state (season, season_type, completed_at, last_error) VALUES ($season, $type, $done, $err) " +
            "ON CONFLICT(season, season_type) DO UPDATE SET completed_at=excluded.completed_at, last_error=excluded.last_error");
        cmd.Set("$season", s.Season);
        cmd.Set("$type", s.SeasonType);
        cmd.Set("$done", s.CompletedAt?.ToString("O", CultureInfo.InvariantCulture));
        cmd.Set("$err", s.LastError);
        cmd.ExecuteNonQuery();
    }

    public SeasonSyncState? GetSyncState(string season, string seasonType)
    {
        using var cmd = Cmd("SELECT completed_at, last_error FROM sync_state WHERE season = $season AND season_type = $type");
        cmd.Set("$season", season);
        cmd.Set("$type", seasonType);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        DateTimeOffset? done = r.IsDBNull(0)
            ? null
            : DateTimeOffset.Parse(r.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return new SeasonSyncState(season, seasonType, done, r.IsDBNull(1) ? null : r.GetString(1));
    }

    public IReadOnlyList<StandingRow> GetStandings(string season)
    {
        using var cmd = Cmd(
            "SELECT team_id, conference, conf_rank, wins, losses, win_pct, games_back, home, road, last10, streak " +
            "FROM standings WHERE season = $season ORDER BY conference, conf_rank");
        cmd.Set("$season", season);
        using var r = cmd.ExecuteReader();
        var list = new List<StandingRow>();
        while (r.Read())
            list.Add(new StandingRow(season, r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4),
                r.GetDouble(5), r.GetDouble(6), r.GetString(7), r.GetString(8), r.GetString(9), r.GetString(10)));
        return list;
    }

    public TeamSeason? GetTeamSeason(int teamId, string season)
    {
        using var cmd = Cmd("SELECT city, name, abbreviation FROM team_seasons WHERE team_id = $id AND season = $season");
        cmd.Set("$id", teamId);
        cmd.Set("$season", season);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new TeamSeason(teamId, season, r.GetString(0), r.GetString(1), r.GetString(2)) : null;
    }

    public IReadOnlyList<Player> SearchPlayers(string text, int limit)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0 || limit <= 0) return Array.Empty<Player>();
        var escaped = t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        using var cmd = Cmd(
            "SELECT player_id, name, from_year, to_year FROM players WHERE fold(name) LIKE fold($any) ESCAPE '\\' " +
            "ORDER BY CASE WHEN fold(name) LIKE fold($prefix) ESCAPE '\\' THEN 0 ELSE 1 END, to_year DESC, name LIMIT $limit");
        cmd.Set("$any", "%" + escaped + "%");
        cmd.Set("$prefix", escaped + "%");
        cmd.Set("$limit", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<Player>();
        while (r.Read()) list.Add(new Player(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));
        return list;
    }

    public Player? GetPlayer(int playerId)
    {
        using var cmd = Cmd("SELECT name, from_year, to_year FROM players WHERE player_id = $id");
        cmd.Set("$id", playerId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new Player(playerId, r.GetString(0), r.GetInt32(1), r.GetInt32(2)) : null;
    }

    public IReadOnlyList<PlayerGameRow> GetPlayerGames(int playerId) => QueryPlayerGames(new[] { playerId }, requireAll: false);

    public IReadOnlyList<PlayerGameRow> GetGamesWithAll(IReadOnlyList<int> playerIds) =>
        QueryPlayerGames(playerIds.Distinct().ToList(), requireAll: true);

    // One query: game, own team line (home/won/team totals), the other team's line (opponent),
    // and the team's minutes summed from its players' lines.
    private IReadOnlyList<PlayerGameRow> QueryPlayerGames(IReadOnlyList<int> ids, bool requireAll)
    {
        if (ids.Count == 0) return Array.Empty<PlayerGameRow>();
        var names = ids.Select((_, i) => "$p" + i.ToString(CultureInfo.InvariantCulture)).ToList();
        var inList = string.Join(", ", names);
        var shared = requireAll && ids.Count > 1
            ? $" AND (SELECT COUNT(*) FROM player_game_lines x WHERE x.game_id = p.game_id AND x.player_id IN ({inList})) = {ids.Count}"
            : "";
        var cols = string.Join(", ", new[] { "pts", "reb", "oreb", "dreb", "ast", "stl", "blk", "tov", "pf", "fgm", "fga", "fg3m", "fg3a", "ftm", "fta", "plus_minus" }.Select(c => "p." + c));
        using var cmd = Cmd(
            $"SELECT p.game_id, p.player_id, p.team_id, p.min, {cols}, g.season, g.season_type, g.date, opp.team_id, tl.is_home, tl.won, " +
            "tl.fga, tl.fta, tl.tov, (SELECT SUM(m.min) FROM player_game_lines m WHERE m.game_id = p.game_id AND m.team_id = p.team_id) " +
            "FROM player_game_lines p " +
            "JOIN games g ON g.game_id = p.game_id " +
            "JOIN team_game_lines tl ON tl.game_id = p.game_id AND tl.team_id = p.team_id " +
            "JOIN team_game_lines opp ON opp.game_id = p.game_id AND opp.team_id <> p.team_id " +
            $"WHERE p.player_id IN ({inList}){shared} ORDER BY g.date, p.game_id, p.player_id");
        for (var i = 0; i < ids.Count; i++) cmd.Set(names[i], ids[i]);
        using var r = cmd.ExecuteReader();
        var list = new List<PlayerGameRow>();
        while (r.Read())
        {
            var line = new PlayerGameLine(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3),
                r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10),
                r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15), r.GetInt32(16),
                r.GetInt32(17), r.GetInt32(18), r.GetInt32(19));
            list.Add(new PlayerGameRow(line, r.GetString(20), r.GetString(21),
                DateOnly.ParseExact(r.GetString(22), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.GetInt32(23), r.GetInt32(24) != 0, r.GetInt32(25) != 0, r.GetInt32(26), r.GetInt32(27), r.GetInt32(28), r.GetDouble(29)));
        }
        return list;
    }

    public PlayerBio? GetPlayerBio(int playerId)
    {
        using var cmd = Cmd(
            "SELECT birth_date, position, height, weight, college, country, draft_year, draft_round, draft_number, fetched_at " +
            "FROM player_bios WHERE player_id = $id");
        cmd.Set("$id", playerId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        DateOnly? birth = r.IsDBNull(0) ? null : DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new PlayerBio(playerId, birth, r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
            r.IsDBNull(6) ? null : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetInt32(7), r.IsDBNull(8) ? null : r.GetInt32(8),
            ParseTime(r.GetString(9)));
    }

    public void UpsertPlayerBio(PlayerBio b)
    {
        using var cmd = Cmd(
            "INSERT INTO player_bios (player_id, birth_date, position, height, weight, college, country, draft_year, draft_round, draft_number, fetched_at) " +
            "VALUES ($id, $birth, $pos, $ht, $wt, $college, $country, $dy, $dr, $dn, $at) " +
            "ON CONFLICT(player_id) DO UPDATE SET birth_date=excluded.birth_date, position=excluded.position, height=excluded.height, " +
            "weight=excluded.weight, college=excluded.college, country=excluded.country, draft_year=excluded.draft_year, " +
            "draft_round=excluded.draft_round, draft_number=excluded.draft_number, fetched_at=excluded.fetched_at");
        cmd.Set("$id", b.PlayerId);
        cmd.Set("$birth", b.BirthDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Set("$pos", b.Position); cmd.Set("$ht", b.Height); cmd.Set("$wt", b.Weight);
        cmd.Set("$college", b.College); cmd.Set("$country", b.Country);
        cmd.Set("$dy", b.DraftYear); cmd.Set("$dr", b.DraftRound); cmd.Set("$dn", b.DraftNumber);
        cmd.Set("$at", b.FetchedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private const string GameSelect =
        "SELECT g.game_id, g.season, g.season_type, g.date, g.home_team_id, COALESCE(h.abbreviation, CAST(g.home_team_id AS TEXT)), " +
        "COALESCE(h.name, CAST(g.home_team_id AS TEXT)), g.home_pts, g.away_team_id, COALESCE(a.abbreviation, CAST(g.away_team_id AS TEXT)), " +
        "COALESCE(a.name, CAST(g.away_team_id AS TEXT)), g.away_pts FROM games g " +
        "LEFT JOIN team_seasons h ON h.team_id = g.home_team_id AND h.season = g.season " +
        "LEFT JOIN team_seasons a ON a.team_id = g.away_team_id AND a.season = g.season ";

    private static GameSummary ReadGame(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2),
        ParseDate(r.GetString(3)), r.GetInt32(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetInt32(7),
        r.GetInt32(8), r.GetString(9), r.GetString(10), r.IsDBNull(11) ? null : r.GetInt32(11));

    private static DateOnly ParseDate(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatDate(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public GameSummary? GetGame(string gameId)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.game_id = $id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadGame(r) : null;
    }

    public IReadOnlyList<GameSummary> GetGamesOn(DateOnly date)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.date = $date ORDER BY g.game_id");
        cmd.Set("$date", FormatDate(date));
        using var r = cmd.ExecuteReader();
        var list = new List<GameSummary>();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    public DateOnly? LatestGameDateOnOrBefore(DateOnly date)
    {
        using var cmd = Cmd("SELECT MAX(date) FROM games WHERE date <= $date");
        cmd.Set("$date", FormatDate(date));
        return cmd.ExecuteScalar() is string s ? ParseDate(s) : null;
    }

    public DateOnly? AdjacentGameDate(DateOnly date, int direction)
    {
        using var cmd = Cmd(direction < 0
            ? "SELECT MAX(date) FROM games WHERE date < $date"
            : "SELECT MIN(date) FROM games WHERE date > $date");
        cmd.Set("$date", FormatDate(date));
        return cmd.ExecuteScalar() is string s ? ParseDate(s) : null;
    }

    public IReadOnlyList<BoxLine> GetBoxScore(string gameId)
    {
        var cols = string.Join(", ", StatCols.Split(", ").Select(c => "p." + c));
        using var cmd = Cmd(
            $"SELECT p.game_id, p.player_id, p.team_id, p.min, {cols}, " +
            "COALESCE(pl.name, CAST(p.player_id AS TEXT)) FROM player_game_lines p " +
            "LEFT JOIN players pl ON pl.player_id = p.player_id WHERE p.game_id = $id " +
            "ORDER BY p.team_id, p.min DESC, p.player_id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        var list = new List<BoxLine>();
        while (r.Read())
        {
            var line = new PlayerGameLine(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3),
                r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10),
                r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15), r.GetInt32(16),
                r.GetInt32(17), r.GetInt32(18), r.GetInt32(19));
            list.Add(new BoxLine(line, r.GetString(20)));
        }
        return list;
    }

    public TeamGameLine? GetTeamLine(string gameId, int teamId)
    {
        using var cmd = Cmd($"SELECT is_home, won, {StatCols} FROM team_game_lines WHERE game_id = $id AND team_id = $team");
        cmd.Set("$id", gameId);
        cmd.Set("$team", teamId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new TeamGameLine(gameId, teamId, r.GetInt32(0) != 0, r.GetInt32(1) != 0,
            r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8),
            r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15),
            r.GetInt32(16), r.GetInt32(17));
    }

    public IReadOnlyList<StarterInfo> GetStarters(string gameId)
    {
        using var cmd = Cmd("SELECT player_id, team_id, starter, position FROM game_starters WHERE game_id = $id ORDER BY team_id, player_id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        var list = new List<StarterInfo>();
        while (r.Read()) list.Add(new StarterInfo(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2) != 0, r.GetString(3)));
        return list;
    }

    public void SaveStarters(string gameId, IReadOnlyList<StarterInfo> rows, DateTimeOffset at) => Atomic(() =>
    {
        using (var del = Cmd("DELETE FROM game_starters WHERE game_id = $id"))
        {
            del.Set("$id", gameId);
            del.ExecuteNonQuery();
        }
        using (var ins = Cmd("INSERT INTO game_starters (game_id, player_id, team_id, starter, position) VALUES ($id, $player, $team, $starter, $pos)"))
        {
            foreach (var s in rows)
            {
                ins.Set("$id", gameId); ins.Set("$player", s.PlayerId); ins.Set("$team", s.TeamId);
                ins.Set("$starter", s.Starter ? 1 : 0); ins.Set("$pos", s.Position);
                ins.ExecuteNonQuery();
            }
        }
        using var upd = Cmd(
            "INSERT INTO game_details (game_id, starters_fetched_at) VALUES ($id, $at) " +
            "ON CONFLICT(game_id) DO UPDATE SET starters_fetched_at=excluded.starters_fetched_at");
        upd.Set("$id", gameId);
        upd.Set("$at", at.ToString("O", CultureInfo.InvariantCulture));
        upd.ExecuteNonQuery();
    });

    public string? GetFlowJson(string gameId)
    {
        using var cmd = Cmd("SELECT json FROM pbp_cache WHERE game_id = $id");
        cmd.Set("$id", gameId);
        return cmd.ExecuteScalar() as string;
    }

    public void SaveFlowJson(string gameId, string json, DateTimeOffset at) => Atomic(() =>
    {
        var stamp = at.ToString("O", CultureInfo.InvariantCulture);
        using (var cmd = Cmd(
            "INSERT INTO pbp_cache (game_id, json, fetched_at) VALUES ($id, $json, $at) " +
            "ON CONFLICT(game_id) DO UPDATE SET json=excluded.json, fetched_at=excluded.fetched_at"))
        {
            cmd.Set("$id", gameId); cmd.Set("$json", json); cmd.Set("$at", stamp);
            cmd.ExecuteNonQuery();
        }
        using var upd = Cmd(
            "INSERT INTO game_details (game_id, flow_fetched_at) VALUES ($id, $at) " +
            "ON CONFLICT(game_id) DO UPDATE SET flow_fetched_at=excluded.flow_fetched_at");
        upd.Set("$id", gameId); upd.Set("$at", stamp);
        upd.ExecuteNonQuery();
    });

    public void MarkFlowUnavailable(string gameId, DateTimeOffset at)
    {
        using var cmd = Cmd(
            "INSERT INTO game_details (game_id, flow_fetched_at, flow_unavailable) VALUES ($id, $at, 1) " +
            "ON CONFLICT(game_id) DO UPDATE SET flow_fetched_at=excluded.flow_fetched_at, flow_unavailable=1");
        cmd.Set("$id", gameId);
        cmd.Set("$at", at.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public GameDetailsState GetDetailsState(string gameId)
    {
        using var cmd = Cmd(
            "SELECT starters_fetched_at IS NOT NULL, " +
            "EXISTS (SELECT 1 FROM pbp_cache c WHERE c.game_id = d.game_id), flow_unavailable, flow_fetched_at " +
            "FROM game_details d WHERE d.game_id = $id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new GameDetailsState(false, false, false);
        var fetchedAt = r.IsDBNull(3) || !DateTimeOffset.TryParse(r.GetString(3), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var at) ? (DateTimeOffset?)null : at;
        return new GameDetailsState(r.GetInt32(0) != 0, r.GetInt32(1) != 0, r.GetInt32(2) != 0, fetchedAt);
    }

    public string? GetSetting(string key)
    {
        using var cmd = Cmd("SELECT value FROM settings WHERE key = $key");
        cmd.Set("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetSetting(string key, string value)
    {
        using var cmd = Cmd(
            "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value=excluded.value");
        cmd.Set("$key", key);
        cmd.Set("$value", value);
        cmd.ExecuteNonQuery();
    }

    public long SaveComparison(string name, IReadOnlyList<int> playerIds, string mode, DateTimeOffset createdAt)
    {
        using var cmd = Cmd(
            "INSERT INTO saved_comparisons (name, player_ids, mode, created_at) VALUES ($name, $ids, $mode, $at); " +
            "SELECT last_insert_rowid()");
        cmd.Set("$name", name);
        cmd.Set("$ids", string.Join(",", playerIds.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        cmd.Set("$mode", mode);
        cmd.Set("$at", createdAt.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<SavedComparison> GetSavedComparisons()
    {
        using var cmd = Cmd("SELECT id, name, player_ids, mode, created_at FROM saved_comparisons");
        using var r = cmd.ExecuteReader();
        var list = new List<SavedComparison>();
        while (r.Read())
        {
            var ids = r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
            list.Add(new SavedComparison(r.GetInt64(0), r.GetString(1), ids, r.GetString(3), ParseTime(r.GetString(4))));
        }
        return list.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToList();
    }

    public void DeleteSavedComparison(long id)
    {
        using var cmd = Cmd("DELETE FROM saved_comparisons WHERE id = $id");
        cmd.Set("$id", id);
        cmd.ExecuteNonQuery();
    }

    private static DateTimeOffset ParseTime(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private SqliteCommand Cmd(string sql)
    {
        var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _tx;
        return cmd;
    }

    private void Exec(string sql)
    {
        using var cmd = Cmd(sql);
        cmd.ExecuteNonQuery();
    }

    // Runs work in the current transaction, or in its own if none is active.
    private void Atomic(Action work)
    {
        if (_tx != null) work();
        else InTransaction<int>(_ => { work(); return 0; });
    }

    // One prepared command, parameters reused across rows.
    private void Batch<T>(string sql, IEnumerable<T> rows, Action<SqliteCommand, T> bind) => Atomic(() =>
    {
        using var cmd = Cmd(sql);
        foreach (var row in rows)
        {
            bind(cmd, row);
            cmd.ExecuteNonQuery();
        }
    });
}

internal static class SqliteCommandExtensions
{
    // Adds the parameter on first use, then updates its value on later rows.
    public static void Set(this SqliteCommand cmd, string name, object? value)
    {
        if (cmd.Parameters.Contains(name)) cmd.Parameters[name].Value = value ?? DBNull.Value;
        else cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }
}
