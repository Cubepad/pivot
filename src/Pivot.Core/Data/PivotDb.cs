using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Pivot.Core.Stats;
using Pivot.Core.Games;
using Pivot.Core.Scores;

namespace Pivot.Core.Data;

public sealed partial class PivotDb : IDisposable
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
        // Reads straight from Windows' own copy of the file instead of making one for every connection, which these open and close
        // all the time: about half the processor time, and no more memory. A limit, not a size: a file past it is read the usual way.
        // Not in a 32-bit process, whose addresses are scarce.
        if (Environment.Is64BitProcess) Exec("PRAGMA mmap_size=536870912");
        _conn.CreateFunction<string?, string?>("fold", Fold, isDeterministic: true);
    }

    /// <summary>Accent- and case-insensitive form for search: "Dončić" → "doncic".</summary>
    internal static string? Fold(string? text)
    {
        return text == null ? null : Unaccented(text).ToLowerInvariant();
    }

    /// <summary>"Dončić" → "Doncic".</summary>
    internal static string Unaccented(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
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
                // The games stored before scores existed, or scored by an older formula. With the step, so that closing the app
                // halfway starts both over.
                if (step.Version == Migrations.ScoreFormula)
                    db.RefreshScores(db.Query("SELECT DISTINCT season FROM games WHERE home_pts IS NOT NULL ORDER BY season", [], r => r.GetString(0)));
                using var cmd = db.Cmd("UPDATE schema_version SET version = $v");
                cmd.Set("$v", step.Version);
                cmd.ExecuteNonQuery();
                return 0;
            });
        }
    }

    /// <summary>
    /// Whether <see cref="Migrate()"/> has every game to go through again, which takes a while. False for a new database.
    /// </summary>
    public bool MigratesSlowly()
    {
        if (Query("SELECT COUNT(*) FROM sqlite_master WHERE name IN ('schema_version', 'games')", [], r => r.GetInt32(0))[0] < 2) return false;
        return SchemaVersion < Migrations.ScoreFormula && Query("SELECT EXISTS (SELECT 1 FROM games)", [], r => r.GetInt32(0))[0] != 0;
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

    /// <summary>Adds a team's season only when that (team, season) row is missing; an existing row is never changed.</summary>
    public void InsertMissingTeamSeasons(IEnumerable<TeamSeason> rows) => Batch(
        "INSERT INTO team_seasons (team_id, season, city, name, abbreviation) VALUES ($id, $season, $city, $name, $abbr) " +
        "ON CONFLICT(team_id, season) DO NOTHING",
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

    /// <summary>Sets the positions of players already stored; the others are not added.</summary>
    public void SetPlayerPositions(IEnumerable<(int PlayerId, string Position)> rows) => Batch(
        "UPDATE players SET position = $pos WHERE player_id = $id",
        rows, (c, r) => { c.Set("$id", r.PlayerId); c.Set("$pos", r.Position); });

    public void SetMainPositions(IEnumerable<(int PlayerId, string Position)> rows) => Batch(
        "UPDATE players SET main_position = $pos WHERE player_id = $id",
        rows, (c, r) => { c.Set("$id", r.PlayerId); c.Set("$pos", r.Position); });

    /// <summary>A player's one position; the first that NBA.com lists until it is worked out.</summary>
    internal static string MainPosition(string players) => $"COALESCE(NULLIF({players}.main_position, ''), substr({players}.position, 1, 1))";

    /// <summary>"G", "F" or "C"; "" when it isn't known.</summary>
    public string GetMainPosition(int playerId) => Query($"SELECT {MainPosition("p")} FROM players p WHERE p.player_id = $id", [("$id", playerId)], r => r.GetString(0)).FirstOrDefault() ?? "";

    /// <summary>Every player with what NBA.com lists them at and the main position that is stored.</summary>
    internal IReadOnlyList<(int PlayerId, string Name, int ToYear, string Listed, string Main)> GetListedPositions() =>
        Query("SELECT player_id, name, to_year, position, main_position FROM players", [], r => (r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4)));

    /// <summary>What tells a career's position, per 36 minutes of the games that have each number.</summary>
    internal IReadOnlyDictionary<int, Players.PositionRates> GetPositionRates(IEnumerable<int> players)
    {
        static string Rate(string stat) => $"SUM(CASE WHEN l.{stat} IS NOT NULL THEN l.{stat} END) * 36.0 / NULLIF(SUM(CASE WHEN l.{stat} IS NOT NULL THEN l.min END), 0)";
        return Query($"SELECT l.player_id, {Rate("reb")}, {Rate("ast")}, {Rate("blk")} FROM json_each($ids) i JOIN player_game_lines l ON l.player_id = i.value " +
                     "JOIN games g ON g.game_id = l.game_id WHERE g.season_type = $type AND l.min > 0 GROUP BY l.player_id",
            [("$ids", "[" + string.Join(",", players) + "]"), ("$type", SeasonTypes.Regular)],
            r => (Id: r.GetInt32(0), Rates: new Players.PositionRates(r.IsDBNull(1) ? null : r.GetDouble(1), r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3))))
            .ToDictionary(x => x.Id, x => x.Rates);
    }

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

    /// <summary>
    /// League schedule rows. New games come in without points. An existing game only gets its tip-off time and status,
    /// plus its date while it has no score (postponed games move); points, season type and teams stay the game log's.
    /// </summary>
    public void UpsertSchedule(IEnumerable<ScheduledGame> rows) => Batch(
        "INSERT INTO games (game_id, season, season_type, date, home_team_id, away_team_id, home_pts, away_pts, start_time_utc, status, label, sub_label, arena, arena_city) " +
        "VALUES ($id, $season, $type, $date, $home, $away, NULL, NULL, $start, $status, $label, $sub, $arena, $city) " +
        "ON CONFLICT(game_id) DO UPDATE SET start_time_utc=excluded.start_time_utc, status=excluded.status, label=excluded.label, sub_label=excluded.sub_label, " +
        "arena=excluded.arena, arena_city=excluded.arena_city, " +
        "date=CASE WHEN games.home_pts IS NOT NULL AND games.away_pts IS NOT NULL THEN games.date ELSE excluded.date END",
        rows, (c, r) =>
        {
            c.Set("$id", r.GameId); c.Set("$season", r.Season); c.Set("$type", r.SeasonType);
            c.Set("$date", FormatDate(r.Date));
            c.Set("$home", r.HomeTeamId); c.Set("$away", r.AwayTeamId);
            c.Set("$start", r.StartUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            c.Set("$status", r.Status);
            c.Set("$label", r.Label); c.Set("$sub", r.SubLabel);
            c.Set("$arena", r.Arena); c.Set("$city", r.ArenaCity);
        });

    /// <summary>Sets the schedule's labels and arenas on games already stored. A game that isn't stored is not added.</summary>
    public void SetScheduleDetails(IEnumerable<ScheduledGame> rows) => Batch(
        "UPDATE games SET label = $label, sub_label = $sub, arena = $arena, arena_city = $city WHERE game_id = $id",
        rows, (c, r) =>
        {
            c.Set("$id", r.GameId); c.Set("$label", r.Label); c.Set("$sub", r.SubLabel);
            c.Set("$arena", r.Arena); c.Set("$city", r.ArenaCity);
        });

    /// <summary>True when the season's stored NBA Cup final is due by the day but has no score.</summary>
    public bool HasUnscoredCupFinal(string season, DateOnly onOrBefore)
    {
        using var cmd = Cmd("SELECT COUNT(*) FROM games WHERE season = $season AND season_type = $type AND date <= $date " +
            "AND (home_pts IS NULL OR away_pts IS NULL)");
        cmd.Set("$season", season);
        cmd.Set("$type", SeasonTypes.Cup);
        cmd.Set("$date", FormatDate(onOrBefore));
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>How many of the season's games came from the league schedule (have a status), played or not.</summary>
    public int CountScheduledGames(string season)
    {
        using var cmd = Cmd("SELECT COUNT(*) FROM games WHERE season = $season AND status IS NOT NULL");
        cmd.Set("$season", season);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Removes the season's games that came only from the league schedule, have no score and are no longer in
    /// <paramref name="fetchedIds"/> (a game that was dropped or re-numbered), with their cached flow, details and starters.
    /// A game with a score, or one never seen in the schedule (no status), stays. Returns how many games were removed.
    /// </summary>
    public int DeleteStaleSchedule(string season, IReadOnlyCollection<string> fetchedIds)
    {
        var keep = fetchedIds as ISet<string> ?? fetchedIds.ToHashSet();
        var stale = new List<string>();
        using (var cmd = Cmd("SELECT game_id FROM games WHERE season = $season AND home_pts IS NULL AND away_pts IS NULL AND status IS NOT NULL"))
        {
            cmd.Set("$season", season);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (!keep.Contains(r.GetString(0))) stale.Add(r.GetString(0));
        }
        foreach (var chunk in stale.Chunk(400))
        {
            var ids = string.Join(", ", chunk.Select((_, i) => "$g" + i));
            foreach (var table in new[] { "pbp_cache", "game_plays", "game_rotations", "game_win_chances", "game_details", "game_starters", "games" })
            {
                using var del = Cmd($"DELETE FROM {table} WHERE game_id IN ({ids})");
                for (var i = 0; i < chunk.Length; i++) del.Set("$g" + i, chunk[i]);
                del.ExecuteNonQuery();
            }
        }
        return stale.Count;
    }

    public void UpsertPlayerGameLines(IEnumerable<PlayerGameLine> rows)
    {
        var lines = rows as IReadOnlyCollection<PlayerGameLine> ?? rows.ToList();
        Atomic(() =>
        {
            UpsertPlayerLines(lines);
            if (SchemaVersion < Migrations.ScoreFormula) return; // an old database on its way up: Migrate fills the scores in
            var seasons = new SortedSet<string>(StringComparer.Ordinal);
            using var cmd = Cmd("SELECT season FROM games WHERE game_id = $id");
            foreach (var id in lines.Select(l => l.GameId).Distinct())
            {
                cmd.Set("$id", id);
                if (cmd.ExecuteScalar() is string season) seasons.Add(season);
            }
            RefreshScores(seasons);
        });
    }

    /// <summary>Stores the exact time played in the season's lines that are there, and works its scores out with it.</summary>
    public void SetExactMinutes(string season, IEnumerable<(string GameId, int PlayerId, int Seconds)> rows) => Atomic(() =>
    {
        // Within a minute of the line's own, or one of the two is wrong.
        Batch("UPDATE player_game_lines SET seconds = $s WHERE game_id = $g AND player_id = $p AND ABS(min - $s / 60.0) <= 1", rows,
            (c, r) => { c.Set("$s", r.Seconds); c.Set("$g", r.GameId); c.Set("$p", r.PlayerId); });
        RefreshScores([season]);
    });

    /// <summary>The day of the season's first game, not before <paramref name="from"/>, with a player whose exact time isn't stored.</summary>
    public DateOnly? FirstGameWithoutExactMinutes(string season, DateOnly from) =>
        Query("SELECT MIN(g.date) FROM games g JOIN player_game_lines l ON l.game_id = g.game_id " +
              "WHERE g.season = $s AND g.date >= $d AND l.seconds IS NULL AND l.min > 0", [("$s", season), ("$d", FormatDate(from))],
            r => r.IsDBNull(0) ? (DateOnly?)null : ParseDate(r.GetString(0)))[0];

    /// <summary>Works the seasons' scores out again. Every line from 1983-84 has one, unless for lack of minutes.</summary>
    private void RefreshScores(IEnumerable<string> seasons)
    {
        using var set = Cmd("UPDATE player_game_lines SET score = $score WHERE game_id = $g AND player_id = $p");
        foreach (var season in seasons.Where(Seasons.HasBoxScores)) // earlier ones have too few stats for a fair score
        {
            var stored = Query($"SELECT l.game_id, l.player_id, l.seconds, l.score, l.team_id, l.min, {StatCols} " +
                "FROM games g JOIN player_game_lines l ON l.game_id = g.game_id WHERE g.season = $s", [("$s", season)],
                r => (Line: PlayerLine(r, r.GetString(0), r.GetInt32(1), 4) with { Seconds = r.IsDBNull(2) ? null : r.GetInt32(2) },
                    Score: r.IsDBNull(3) ? (double?)null : r.GetDouble(3)));
            foreach (var game in stored.GroupBy(l => l.Line.GameId))
            {
                var scores = PerformanceScore.Of(game.Select(l => l.Line).ToList());
                foreach (var (line, old) in game)
                {
                    double? score = scores.TryGetValue(line.PlayerId, out var s) ? s : null;
                    if (score == old) continue; // only what changes is written: usually one night
                    set.Set("$score", score);
                    set.Set("$g", line.GameId);
                    set.Set("$p", line.PlayerId);
                    set.ExecuteNonQuery();
                }
            }
        }
    }

    /// <summary>The best performance score of a game; null when nobody has one.</summary>
    public TopScore? GetTopScore(string gameId) =>
        Query($"SELECT p.player_id, COALESCE(pl.name, CAST(p.player_id AS TEXT)), p.team_id, p.score " +
              "FROM player_game_lines p " +
              "LEFT JOIN players pl ON pl.player_id = p.player_id WHERE p.game_id = $g AND p.score IS NOT NULL " +
              "ORDER BY p.score DESC, p.pts DESC, p.player_id LIMIT 1", [("$g", gameId)],
            r => new TopScore(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetDouble(3))).FirstOrDefault();

    /// <summary>One player's performance score in one game; null when they have none.</summary>
    public double? GetScore(string gameId, int playerId) =>
        Query("SELECT p.score FROM player_game_lines p WHERE p.game_id = $g AND p.player_id = $p", [("$g", gameId), ("$p", playerId)],
            r => r.IsDBNull(0) ? (double?)null : r.GetDouble(0)).FirstOrDefault();

    private void UpsertPlayerLines(IEnumerable<PlayerGameLine> rows) => Batch(
        $"INSERT INTO player_game_lines (game_id, player_id, team_id, min, {StatCols}) " +
        $"VALUES ($game, $player, $team, $min, {StatParams}) " +
        $"ON CONFLICT(game_id, player_id) DO UPDATE SET {(SchemaVersion < Migrations.ScoreFormula ? "" : "seconds = CASE WHEN min IS excluded.min THEN seconds END, ")}team_id=excluded.team_id, min=excluded.min, {StatUpdate}",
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

    /// <summary>
    /// The season's standings with the home and road records, last ten and streak worked out from the games where NBA.com
    /// has none, which is so before 1996-97.
    /// </summary>
    public IReadOnlyList<StandingRow> GetFullStandings(string season)
    {
        var rows = GetStandings(season);
        if (rows.All(s => s.Home.Length > 0 && s.Streak.Length > 0)) return rows;
        var games = Query("SELECT home_team_id, away_team_id, home_pts > away_pts FROM games WHERE season = $s AND season_type = 'Regular Season' " +
            "AND home_pts IS NOT NULL AND away_pts IS NOT NULL ORDER BY date, game_id", [("$s", season)], r => (Home: r.GetInt32(0), Away: r.GetInt32(1), HomeWon: r.GetInt32(2) != 0));
        static string Record(IReadOnlyCollection<bool> won) => $"{won.Count(w => w)}-{won.Count(w => !w)}";
        return rows.Select(s =>
        {
            var played = games.Where(g => g.Home == s.TeamId || g.Away == s.TeamId).Select(g => (AtHome: g.Home == s.TeamId, Won: g.HomeWon == (g.Home == s.TeamId))).ToList();
            if (played.Count == 0) return s;
            var last = played[^1].Won;
            return s with
            {
                Home = Record(played.Where(g => g.AtHome).Select(g => g.Won).ToList()), Road = Record(played.Where(g => !g.AtHome).Select(g => g.Won).ToList()),
                Last10 = Record(played.TakeLast(10).Select(g => g.Won).ToList()),
                Streak = $"{(last ? "W" : "L")} {played.AsEnumerable().Reverse().TakeWhile(g => g.Won == last).Count()}",
            };
        }).ToList();
    }

    /// <summary>The teams that played in a season's playoffs.</summary>
    public IReadOnlySet<int> GetPlayoffTeams(string season) =>
        Query("SELECT home_team_id FROM games WHERE season = $s AND season_type = 'Playoffs' UNION SELECT away_team_id FROM games WHERE season = $s AND season_type = 'Playoffs'",
            [("$s", season)], r => r.GetInt32(0)).ToHashSet();

    /// <summary>The newest season (they sort as text) that has any standings rows, or null before the first sync.</summary>
    public string? LatestStandingsSeason()
    {
        using var cmd = Cmd("SELECT MAX(season) FROM standings");
        return cmd.ExecuteScalar() as string;
    }

    public TeamSeason? GetTeamSeason(int teamId, string season)
    {
        using var cmd = Cmd("SELECT city, name, abbreviation FROM team_seasons WHERE team_id = $id AND season = $season");
        cmd.Set("$id", teamId);
        cmd.Set("$season", season);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new TeamSeason(teamId, season, r.GetString(0), r.GetString(1), r.GetString(2)) : null;
    }

    public IReadOnlyList<Player> SearchPlayers(string text, int limit, SeasonEra era = SeasonEra.All)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0 || limit <= 0) return Array.Empty<Player>();
        var escaped = t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        using var cmd = Cmd(
            "SELECT player_id, name, from_year, to_year FROM players WHERE fold(name) LIKE fold($any) ESCAPE '\\' AND to_year >= $since " +
            "ORDER BY CASE WHEN fold(name) LIKE fold($prefix) ESCAPE '\\' THEN 0 ELSE 1 END, to_year DESC, name LIMIT $limit");
        cmd.Set("$any", "%" + escaped + "%");
        cmd.Set("$prefix", escaped + "%");
        cmd.Set("$limit", limit);
        cmd.Set("$since", Seasons.First(era) is { } first ? Seasons.StartYear(first) : 0);
        using var r = cmd.ExecuteReader();
        var list = new List<Player>();
        while (r.Read()) list.Add(new Player(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));
        // Someone typing an old star's whole name wants the player, whatever the filter says.
        return list.Count == 0 && era != SeasonEra.All ? SearchPlayers(text!, limit) : list;
    }

    public IReadOnlyList<Player> GetAllPlayers()
    {
        using var cmd = Cmd("SELECT player_id, name, from_year, to_year FROM players");
        using var r = cmd.ExecuteReader();
        var list = new List<Player>();
        while (r.Read()) list.Add(new Player(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));
        return list;
    }

    /// <summary>Points scored in every stored game, by player; players without games are missing.</summary>
    public IReadOnlyDictionary<int, long> GetCareerPoints(IReadOnlyList<int> playerIds)
    {
        var ids = string.Join(", ", playerIds.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        using var cmd = Cmd($"SELECT player_id, SUM(pts) FROM player_game_lines WHERE player_id IN ({ids}) GROUP BY player_id");
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<int, long>();
        while (r.Read()) map[r.GetInt32(0)] = r.GetInt64(1);
        return map;
    }

    /// <summary>Whether the player has a game for the team.</summary>
    public bool PlayedFor(int playerId, int teamId) =>
        Query("SELECT 1 FROM player_game_lines WHERE player_id = $p AND team_id = $t LIMIT 1", [("$p", playerId), ("$t", teamId)], r => 1).Count > 0;

    /// <summary>Whether the player has a game in the season.</summary>
    public bool PlayedInSeason(int playerId, string season)
    {
        using var cmd = Cmd("SELECT EXISTS (SELECT 1 FROM player_game_lines l JOIN games g ON g.game_id = l.game_id WHERE l.player_id = $id AND g.season = $season AND l.min IS NOT 0)");
        cmd.Set("$id", playerId);
        cmd.Set("$season", season);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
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
            "tl.fga, tl.fta, tl.tov, (SELECT CASE WHEN COUNT(m.min) = COUNT(*) THEN SUM(m.min) END FROM player_game_lines m WHERE m.game_id = p.game_id AND m.team_id = p.team_id), " +
            "p.score " +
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
            var line = PlayerLine(r, r.GetString(0), r.GetInt32(1), 2);
            list.Add(new PlayerGameRow(line, r.GetString(20), r.GetString(21),
                DateOnly.ParseExact(r.GetString(22), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.GetInt32(23), r.GetInt32(24) != 0, r.GetInt32(25) != 0, r.IsDBNull(26) ? null : r.GetInt32(26), r.IsDBNull(27) ? null : r.GetInt32(27),
                r.IsDBNull(28) ? null : r.GetInt32(28), r.IsDBNull(29) ? null : r.GetDouble(29),
                r.IsDBNull(30) ? null : r.GetDouble(30)));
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
        "COALESCE(a.name, CAST(g.away_team_id AS TEXT)), g.away_pts, g.start_time_utc, g.status, g.label, g.sub_label, g.arena, g.arena_city FROM games g " +
        "LEFT JOIN team_seasons h ON h.team_id = g.home_team_id AND h.season = g.season " +
        "LEFT JOIN team_seasons a ON a.team_id = g.away_team_id AND a.season = g.season ";

    private static GameSummary ReadGame(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2),
        ParseDate(r.GetString(3)), r.GetInt32(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetInt32(7),
        r.GetInt32(8), r.GetString(9), r.GetString(10), r.IsDBNull(11) ? null : r.GetInt32(11),
        r.IsDBNull(12) ? null : ParseTime(r.GetString(12)), r.IsDBNull(13) ? null : r.GetInt32(13),
        r.IsDBNull(14) ? null : r.GetString(14), r.IsDBNull(15) ? null : r.GetString(15),
        r.IsDBNull(16) ? null : r.GetString(16), r.IsDBNull(17) ? null : r.GetString(17));

    private static DateOnly ParseDate(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatDate(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The games with these ids that are stored, in no order.</summary>
    public IReadOnlyList<GameSummary> GetGames(IEnumerable<string> gameIds) =>
        Query(GameSelect + "WHERE g.game_id IN (SELECT value FROM json_each($ids))", [("$ids", System.Text.Json.JsonSerializer.Serialize(gameIds.ToArray()))], ReadGame);

    public GameSummary? GetGame(string gameId)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.game_id = $id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadGame(r) : null;
    }

    /// <summary>Games that tipped off (by the schedule) in the span and have no result stored, except postponed ones: being
    /// played now, or just over.</summary>
    public IReadOnlyList<AwaitedGame> GetGamesAwaitingResult(DateTimeOffset from, DateTimeOffset to)
    {
        using var cmd = Cmd("SELECT game_id, date, home_team_id, away_team_id FROM games WHERE start_time_utc >= $from AND start_time_utc <= $to " +
            "AND NOT (home_pts IS NOT NULL AND away_pts IS NOT NULL) AND COALESCE(status, 0) <> $postponed ORDER BY start_time_utc, game_id");
        cmd.Set("$from", from.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Set("$to", to.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Set("$postponed", GameStatus.Postponed);
        using var r = cmd.ExecuteReader();
        var list = new List<AwaitedGame>();
        while (r.Read()) list.Add(new AwaitedGame(r.GetString(0), ParseDate(r.GetString(1)), r.GetInt32(2), r.GetInt32(3)));
        return list;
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

    /// <summary>How many games each day has, from one day to another inclusive; days without games are left out.</summary>
    public IReadOnlyDictionary<DateOnly, int> CountGamesByDay(DateOnly from, DateOnly to)
    {
        using var cmd = Cmd("SELECT date, COUNT(*) FROM games WHERE date BETWEEN $from AND $to GROUP BY date");
        cmd.Set("$from", FormatDate(from));
        cmd.Set("$to", FormatDate(to));
        using var r = cmd.ExecuteReader();
        var counts = new Dictionary<DateOnly, int>();
        while (r.Read()) counts[ParseDate(r.GetString(0))] = r.GetInt32(1);
        return counts;
    }

    /// <summary>Every team-season row (id, season, city, name, abbreviation), oldest first within a team. Read once for search.</summary>
    public IReadOnlyList<TeamSeason> GetTeamNames()
    {
        using var cmd = Cmd("SELECT team_id, season, city, name, abbreviation FROM team_seasons ORDER BY team_id, season");
        using var r = cmd.ExecuteReader();
        var list = new List<TeamSeason>();
        while (r.Read()) list.Add(new TeamSeason(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        return list;
    }

    /// <summary>Games between two teams in either arrangement, newest first.</summary>
    public IReadOnlyList<GameSummary> GetGamesBetween(int teamA, int teamB, int limit)
    {
        if (limit <= 0) return Array.Empty<GameSummary>();
        using var cmd = Cmd(GameSelect +
            "WHERE (g.home_team_id = $a AND g.away_team_id = $b) OR (g.home_team_id = $b AND g.away_team_id = $a) " +
            "ORDER BY g.date DESC, g.game_id DESC LIMIT $limit");
        cmd.Set("$a", teamA);
        cmd.Set("$b", teamB);
        cmd.Set("$limit", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<GameSummary>();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    /// <summary>The team's playoff games of a season, played or not, oldest first.</summary>
    public IReadOnlyList<GameSummary> GetTeamPlayoffGames(int teamId, string season)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.season = $season AND g.season_type = $type " +
            "AND (g.home_team_id = $team OR g.away_team_id = $team) ORDER BY g.date, g.game_id");
        cmd.Set("$season", season);
        cmd.Set("$type", SeasonTypes.Playoffs);
        cmd.Set("$team", teamId);
        using var r = cmd.ExecuteReader();
        var list = new List<GameSummary>();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    /// <summary>A season's playoff games, played or not, oldest first.</summary>
    public IReadOnlyList<GameSummary> GetPlayoffGames(string season) =>
        Query(GameSelect + "WHERE g.season = $season AND g.season_type = $type ORDER BY g.date, g.game_id",
            [("$type", SeasonTypes.Playoffs), ("$season", season)], ReadGame);

    /// <summary>Every NBA Cup final with a score, newest first.</summary>
    public IReadOnlyList<GameSummary> GetCupFinals() =>
        Query(GameSelect + "WHERE g.season_type = $type AND g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL ORDER BY g.date DESC",
            [("$type", SeasonTypes.Cup)], ReadGame);

    /// <summary>Seasons with playoff games, newest first.</summary>
    public IReadOnlyList<string> GetPlayoffSeasons() =>
        Query("SELECT DISTINCT season FROM games WHERE season_type = $type ORDER BY season DESC", [("$type", SeasonTypes.Playoffs)], r => r.GetString(0));

    public DateOnly? LatestGameDateOnOrBefore(DateOnly date)
    {
        using var cmd = Cmd("SELECT MAX(date) FROM games WHERE date <= $date");
        cmd.Set("$date", FormatDate(date));
        return cmd.ExecuteScalar() is string s ? ParseDate(s) : null;
    }

    /// <summary>The latest day on or before <paramref name="date"/> with at least one game that has both scores.</summary>
    public DateOnly? LatestFinishedGameDateOnOrBefore(DateOnly date)
    {
        using var cmd = Cmd("SELECT MAX(date) FROM games WHERE date <= $date AND home_pts IS NOT NULL AND away_pts IS NOT NULL");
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
            $"COALESCE(pl.name, CAST(p.player_id AS TEXT)), p.score FROM player_game_lines p " +
            "LEFT JOIN players pl ON pl.player_id = p.player_id WHERE p.game_id = $id " +
            "ORDER BY p.team_id, p.min DESC NULLS LAST, p.pts DESC, p.player_id");
        cmd.Set("$id", gameId);
        using var r = cmd.ExecuteReader();
        var list = new List<BoxLine>();
        while (r.Read())
        {
            var line = PlayerLine(r, r.GetString(0), r.GetInt32(1), 2);
            list.Add(new BoxLine(line, r.GetString(20), r.IsDBNull(21) ? null : r.GetDouble(21)));
        }
        return list;
    }

    public TeamGameLine? GetTeamLine(string gameId, int teamId)
    {
        using var cmd = Cmd($"SELECT is_home, won, {StatCols} FROM team_game_lines WHERE game_id = $id AND team_id = $team");
        cmd.Set("$id", gameId);
        cmd.Set("$team", teamId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? TeamLine(r, gameId, teamId, 0) : null;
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

    public IReadOnlyDictionary<string, string> GetFlowJsons(IReadOnlyCollection<string> gameIds)
    {
        var result = new Dictionary<string, string>();
        foreach (var chunk in gameIds.Distinct().Chunk(500))
        {
            using var cmd = Cmd($"SELECT game_id, json FROM pbp_cache WHERE game_id IN ({string.Join(", ", chunk.Select((_, i) => "$g" + i))})");
            for (var i = 0; i < chunk.Length; i++) cmd.Set("$g" + i, chunk[i]);
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetString(0)] = r.GetString(1);
        }
        return result;
    }

    // A game that has been played: the league schedule also stores games without a score yet.
    private const string Played = "home_pts IS NOT NULL AND away_pts IS NOT NULL";

    // One row per team per played game. Minutes come from the (game_id, player_id) primary key, so only
    // the selected games' player lines are touched.
    private const string TeamGameSelect =
        "WITH sg AS (SELECT * FROM games g WHERE g.season = $season AND g." + Played + " {0}), " +
        "sides AS (" +
        "SELECT game_id, season, season_type, date, 1 AS is_home, home_team_id AS team_id, away_team_id AS opp_id, home_pts AS pts, away_pts AS opp_pts FROM sg " +
        "UNION ALL " +
        "SELECT game_id, season, season_type, date, 0, away_team_id, home_team_id, away_pts, home_pts FROM sg) " +
        "SELECT s.game_id, s.season, s.season_type, s.date, s.is_home, s.opp_id, COALESCE(os.abbreviation, CAST(s.opp_id AS TEXT)), " +
        "s.pts, s.opp_pts, " +
        "t.game_id, t.is_home, t.won, {1}, o.game_id, o.is_home, o.won, {2}, " +
        "(SELECT SUM(p.min) FROM player_game_lines p WHERE p.game_id = s.game_id AND p.team_id = s.team_id), s.team_id " +
        "FROM sides s " +
        "LEFT JOIN team_seasons os ON os.team_id = s.opp_id AND os.season = s.season " +
        "LEFT JOIN team_game_lines t ON t.game_id = s.game_id AND t.team_id = s.team_id " +
        "LEFT JOIN team_game_lines o ON o.game_id = s.game_id AND o.team_id = s.opp_id " +
        "{3} ORDER BY s.date, s.game_id, s.is_home DESC";

    private static string TeamGameSql(string gameFilter, string sideFilter) => string.Format(CultureInfo.InvariantCulture,
        TeamGameSelect, gameFilter,
        string.Join(", ", StatCols.Split(", ").Select(c => "t." + c)),
        string.Join(", ", StatCols.Split(", ").Select(c => "o." + c)), sideFilter);

    private static TeamGameLine? ReadLine(SqliteDataReader r, int at, int teamId) =>
        r.IsDBNull(at) ? null : TeamLine(r, r.GetString(at), teamId, at + 1);

    private static List<TeamGameRow> ReadTeamGames(SqliteCommand cmd)
    {
        var list = new List<TeamGameRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var opp = r.GetInt32(5);
            var final = !r.IsDBNull(7) && !r.IsDBNull(8);
            // A real game has at least 240 team minutes; some old games have incomplete player lines. Overtime counts.
            var minutes = Math.Max(r.IsDBNull(47) ? 0 : r.GetDouble(47), 240);
            list.Add(new TeamGameRow(r.GetInt32(48), r.GetString(0), r.GetString(1), r.GetString(2), ParseDate(r.GetString(3)), r.GetInt32(4) != 0,
                opp, r.GetString(6), final ? r.GetInt32(7) : null, final ? r.GetInt32(8) : null,
                ReadLine(r, 9, r.GetInt32(48)), ReadLine(r, 28, opp), minutes));
        }
        return list;
    }

    public IReadOnlyList<TeamGameRow> GetTeamGames(int teamId, string season)
    {
        using var cmd = Cmd(TeamGameSql("AND (g.home_team_id = $team OR g.away_team_id = $team)", "WHERE s.team_id = $team"));
        cmd.Set("$season", season);
        cmd.Set("$team", teamId);
        return ReadTeamGames(cmd);
    }

    /// <summary>Every game of the team's season, played or not, oldest first by day then tip-off.</summary>
    public IReadOnlyList<GameSummary> GetTeamSeasonGames(int teamId, string season)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.season = $season AND (g.home_team_id = $team OR g.away_team_id = $team) " +
            "ORDER BY g.date, g.start_time_utc IS NULL, g.start_time_utc, g.game_id");
        cmd.Set("$season", season);
        cmd.Set("$team", teamId);
        var list = new List<GameSummary>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    /// <summary>
    /// The team's games in the season that have no score yet (scheduled, live, postponed, or seen only in a game log),
    /// oldest first by day then tip-off.
    /// </summary>
    public IReadOnlyList<GameSummary> GetUpcomingTeamGames(int teamId, string season)
    {
        using var cmd = Cmd(GameSelect + "WHERE g.season = $season AND (g.home_team_id = $team OR g.away_team_id = $team) " +
            "AND NOT (g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL) " +
            "ORDER BY g.date, g.start_time_utc IS NULL, g.start_time_utc, g.game_id");
        cmd.Set("$season", season);
        cmd.Set("$team", teamId);
        var list = new List<GameSummary>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    /// <summary>
    /// The team's games between two days (inclusive) that do not have both scores, by day, then tip-off (unknown last),
    /// then id. Not tied to a season, so it works across a season boundary.
    /// </summary>
    public IReadOnlyList<GameSummary> GetUnscoredTeamGames(int teamId, DateOnly from, DateOnly to)
    {
        using var cmd = Cmd(GameSelect + "WHERE (g.home_team_id = $team OR g.away_team_id = $team) AND g.date >= $from AND g.date <= $to " +
            "AND NOT (g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL) " +
            "ORDER BY g.date, g.start_time_utc IS NULL, g.start_time_utc, g.game_id");
        cmd.Set("$team", teamId);
        cmd.Set("$from", FormatDate(from));
        cmd.Set("$to", FormatDate(to));
        var list = new List<GameSummary>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadGame(r));
        return list;
    }

    /// <summary>The team's newest game with both scores on or before the day (any season); null when it has none.</summary>
    public GameSummary? LatestFinishedTeamGame(int teamId, DateOnly onOrBefore)
    {
        using var cmd = Cmd(GameSelect + "WHERE (g.home_team_id = $team OR g.away_team_id = $team) AND g.date <= $date " +
            "AND g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL ORDER BY g.date DESC, g.game_id DESC LIMIT 1");
        cmd.Set("$team", teamId);
        cmd.Set("$date", FormatDate(onOrBefore));
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadGame(r) : null;
    }

    /// <summary>
    /// Each team's newest <paramref name="count"/> regular-season results in the season (true = won), oldest first.
    /// A team with no finished games isn't in the dictionary.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<bool>> GetLastResults(string season, int count)
    {
        using var cmd = Cmd(
            "WITH played AS (SELECT * FROM games WHERE season = $season AND season_type = 'Regular Season' " +
            "AND home_pts IS NOT NULL AND away_pts IS NOT NULL), " +
            "sides AS (SELECT home_team_id AS team, date, game_id, home_pts > away_pts AS won FROM played " +
            "UNION ALL SELECT away_team_id, date, game_id, away_pts > home_pts FROM played), " +
            "ranked AS (SELECT *, ROW_NUMBER() OVER (PARTITION BY team ORDER BY date DESC, game_id DESC) AS n FROM sides) " +
            "SELECT team, won FROM ranked WHERE n <= $count ORDER BY team, n DESC");
        cmd.Set("$season", season);
        cmd.Set("$count", count);
        var results = new Dictionary<int, IReadOnlyList<bool>>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var team = r.GetInt32(0);
            if (!results.TryGetValue(team, out var list)) results[team] = list = new List<bool>();
            ((List<bool>)list).Add(r.GetInt32(1) != 0);
        }
        return results;
    }

    public IReadOnlyList<TeamGameRow> GetSeasonTeamGames(string season, string seasonType)
    {
        using var cmd = Cmd(TeamGameSql("AND g.season_type = $type", ""));
        cmd.Set("$season", season);
        cmd.Set("$type", seasonType);
        return ReadTeamGames(cmd);
    }

    /// <summary>Everyone listed for this season or the one before, with the team of their last game (0 without one).</summary>
    public IReadOnlyList<(int PlayerId, string Name, int TeamId)> GetCurrentPlayers(int startYear)
    {
        using var cmd = Cmd("SELECT pl.player_id, pl.name, COALESCE((SELECT l.team_id FROM player_game_lines l JOIN games g ON g.game_id = l.game_id " +
            "WHERE l.player_id = pl.player_id ORDER BY g.date DESC LIMIT 1), 0) FROM players pl WHERE pl.to_year >= $year");
        cmd.Set("$year", startYear - 1);
        using var r = cmd.ExecuteReader();
        var list = new List<(int, string, int)>();
        while (r.Read()) list.Add((r.GetInt32(0), r.GetString(1), r.GetInt32(2)));
        return list;
    }

    public IReadOnlyList<RosterLine> GetRoster(int teamId, string season, string seasonType = SeasonTypes.Regular) => ReadRoster(season, seasonType, "p.team_id", teamId);

    /// <summary>One player's regular season with every team they had; null without a game.</summary>
    public RosterLine? GetPlayerSeason(int playerId, string season) => ReadRoster(season, SeasonTypes.Regular, "p.player_id", playerId).FirstOrDefault();

    /// <summary>Everyone's games, minutes and average score with each team they had in a regular season or its playoffs.</summary>
    public IReadOnlyList<TeamScoreLine> GetTeamScoreLines(string season, string seasonType = SeasonTypes.Regular)
    {
        using var cmd = Cmd("SELECT p.team_id, p.player_id, COUNT(*), COALESCE(SUM(CASE WHEN p.score IS NOT NULL THEN p.min END), 0), " + PerformanceScore.AverageSql("p") + " " +
            "FROM games g JOIN player_game_lines p ON p.game_id = g.game_id " +
            "WHERE g.season = $season AND g.season_type = $type AND g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL GROUP BY p.team_id, p.player_id");
        cmd.Set("$season", season);
        cmd.Set("$type", seasonType);
        using var r = cmd.ExecuteReader();
        var list = new List<TeamScoreLine>();
        while (r.Read()) list.Add(new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3), r.IsDBNull(4) ? null : r.GetDouble(4)));
        return list;
    }

    private List<RosterLine> ReadRoster(string season, string seasonType, string column, int id)
    {
        // Per stat: what the games' logs have and in how many of them, then what the official totals add. A gap without a
        // team is a traded player's: it says nothing about one team's games, unless all the player's are asked for.
        var counting = new[] { "MIN", "REB", "AST", "STL", "BLK", "TOV", "PLUS_MINUS" };
        var rates = new[] { ("FG%", "fgm", "fga"), ("3P%", "fg3m", "fg3a"), ("FT%", "ftm", "fta") };
        var gaps = GetSeasonGaps(season, seasonType).Where(g => column == "p.player_id" ? g.PlayerId == id : g.TeamId == id)
            .ToDictionary(g => (g.PlayerId, g.Stat));
        using var cmd = Cmd(
            "SELECT p.player_id, COALESCE(pl.name, CAST(p.player_id AS TEXT)), COUNT(*), SUM(p.pts), " +
            PerformanceScore.AverageSql("p") + ", COALESCE(" + MainPosition("pl") + ", ''), " +
            string.Join(", ", counting.Select(StatSearch.StatNames.Column).Select(c => $"SUM(p.{c}), COUNT(p.{c})")) + ", " +
            string.Join(", ", rates.Select(r => $"SUM(CASE WHEN p.{r.Item3} IS NOT NULL THEN p.{r.Item2} END), SUM(CASE WHEN p.{r.Item2} IS NOT NULL THEN p.{r.Item3} END), COUNT(p.{r.Item2} + p.{r.Item3})")) + " " +
            "FROM games g JOIN player_game_lines p ON p.game_id = g.game_id " +
            "LEFT JOIN players pl ON pl.player_id = p.player_id " +
            "WHERE g.season = $season AND g.season_type = $type AND g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL " +
            $"AND {column} = $id GROUP BY p.player_id ORDER BY SUM(p.min) DESC NULLS LAST, SUM(p.pts) DESC, p.player_id");
        cmd.Set("$type", seasonType);
        cmd.Set("$season", season);
        cmd.Set("$id", id);
        using var r = cmd.ExecuteReader();
        var list = new List<RosterLine>();
        while (r.Read())
        {
            var (player, games) = (r.GetInt32(0), r.GetInt32(2));
            double? D(int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
            double? Total(string stat)
            {
                var at = 6 + 2 * Array.IndexOf(counting, stat);
                var (sum, known) = (D(at) ?? 0, r.GetInt32(at + 1));
                if (gaps.TryGetValue((player, stat), out var g)) (sum, known) = (sum + g.Value, known + g.Games);
                return known == 0 || !StatTotals.Enough(known, games) ? null : known == games ? sum : sum / known * games;
            }
            (double? Makes, double? Tries) Shots(int rate)
            {
                var at = 6 + 2 * counting.Length + 3 * rate;
                var (makes, tries, known) = (D(at) ?? 0, D(at + 1) ?? 0, r.GetInt32(at + 2));
                if (gaps.TryGetValue((player, rates[rate].Item1), out var g)) (makes, tries, known) = (makes + g.Made, tries + g.Value, known + g.Games);
                return known == 0 || !StatTotals.Enough(known, games) ? (null, null) : (makes, tries);
            }
            var (fg, threes, ft) = (Shots(0), Shots(1), Shots(2));
            list.Add(new RosterLine(player, r.GetString(1), games, Total("MIN"), r.GetDouble(3), Total("REB"), Total("AST"), Total("STL"), Total("BLK"), Total("TOV"),
                fg.Makes, fg.Tries, threes.Makes, threes.Tries, ft.Makes, ft.Tries, Total("PLUS_MINUS"), D(4), r.GetString(5)));
        }
        return list;
    }

    /// <summary>
    /// Whether a career from before 1996-97 is downloaded back to its first season. Seasons come newest first, so all the
    /// others then are too.
    /// </summary>
    public bool HasWholeCareer(Player player) =>
        player.FromYear is < Seasons.FirstStartYear or >= Seasons.PlayByPlayStartYear || GetSyncState(Seasons.Format(player.FromYear), SeasonTypes.Regular)?.CompletedAt is not null;

    // ---- Official season totals ----

    /// <summary>What a season's official totals add to the players' logs.</summary>
    public IReadOnlyList<SeasonGap> GetSeasonGaps(string season, string seasonType) =>
        Query(GapSelect + "WHERE season = $s AND season_type = $t", [("$s", season), ("$t", seasonType)], ReadGap);

    /// <summary>What the official totals add to a player's logs, in every season.</summary>
    public IReadOnlyList<SeasonGap> GetSeasonGaps(int playerId) => Query(GapSelect + "WHERE player_id = $p", [("$p", playerId)], ReadGap);

    /// <summary>What the official totals add to everyone's logs, in every season.</summary>
    public IReadOnlyList<SeasonGap> GetSeasonGaps() => Query(GapSelect, [], ReadGap);

    private const string GapSelect = "SELECT player_id, season, season_type, team_id, stat, games, value, made FROM season_gaps ";

    private static SeasonGap ReadGap(SqliteDataReader r) =>
        new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetInt32(5), r.GetDouble(6), r.GetDouble(7));

    /// <summary>
    /// Compares a season's official totals with its game logs, already stored, and keeps what the logs lack. A player
    /// whose games don't add up to the official number is left to the logs alone.
    /// </summary>
    public void ReplaceSeasonGaps(string season, string seasonType, IReadOnlyList<OfficialTotals> official) => Atomic(() =>
    {
        using (var del = Cmd("DELETE FROM season_gaps WHERE season = $s AND season_type = $t"))
        {
            del.Set("$s", season);
            del.Set("$t", seasonType);
            del.ExecuteNonQuery();
        }
        var logs = Query($"SELECT player_id, team_id, min, {StatCols} FROM player_game_lines JOIN games g USING (game_id) WHERE g.season = $s AND g.season_type = $t AND min IS NOT 0",
            [("$s", season), ("$t", seasonType)], r => PlayerLine(r, "", r.GetInt32(0), 1)).ToLookup(l => l.PlayerId);
        Batch("INSERT INTO season_gaps (player_id, season, season_type, team_id, stat, games, value, made) VALUES ($p, $s, $t, $team, $stat, $n, $v, $m)",
            official.SelectMany(o => SeasonGaps.Find(o, season, seasonType, logs[o.PlayerId].ToList())), (c, g) =>
            {
                c.Set("$p", g.PlayerId); c.Set("$s", g.Season); c.Set("$t", g.SeasonType); c.Set("$team", g.TeamId);
                c.Set("$stat", g.Stat); c.Set("$n", g.Games); c.Set("$v", g.Value); c.Set("$m", g.Made);
            });
    });

    public IReadOnlyList<FranchiseSpan> GetFranchiseHistory(int teamId)
    {
        using var cmd = Cmd("SELECT season, city, name, abbreviation FROM team_seasons WHERE team_id = $team ORDER BY season");
        cmd.Set("$team", teamId);
        using var r = cmd.ExecuteReader();
        var spans = new List<FranchiseSpan>();
        while (r.Read())
        {
            string season = r.GetString(0), city = r.GetString(1), name = r.GetString(2), abbr = r.GetString(3);
            if (spans.Count > 0 && spans[^1] is var last && last.City == city && last.Name == name && last.Abbreviation == abbr)
                spans[^1] = last with { LastSeason = season };
            else spans.Add(new FranchiseSpan(city, name, abbr, season, season));
        }
        return spans;
    }

    public IReadOnlyList<string> GetTeamSeasons(int teamId)
    {
        using var cmd = Cmd("SELECT DISTINCT season FROM games WHERE (home_team_id = $team OR away_team_id = $team) AND " + Played +
            " ORDER BY season DESC");
        cmd.Set("$team", teamId);
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>
    /// League true shooting per season and season type over every team game line: Σpts ÷ (2 × (Σfga + 0.44 × Σfta)).
    /// Seasons without any attempts are left out.
    /// </summary>
    public LeagueAverages GetLeagueAverages()
    {
        using var cmd = Cmd(
            "SELECT g.season, g.season_type, SUM(t.pts), SUM(t.fga) + 0.44 * SUM(t.fta) " +
            "FROM games g JOIN team_game_lines t ON t.game_id = g.game_id WHERE t.fga IS NOT NULL AND t.fta IS NOT NULL " +
            "GROUP BY g.season, g.season_type");
        using var r = cmd.ExecuteReader();
        var ts = new Dictionary<(string Season, string SeasonType), double>();
        while (r.Read())
        {
            var attempts = r.GetDouble(3);
            if (attempts > 0) ts[(r.GetString(0), r.GetString(1))] = r.GetInt64(2) / (2 * attempts);
        }
        return new LeagueAverages(ts);
    }

    /// <summary>The newest season that has any played game, or null when none are synced.</summary>
    public string? LatestSeasonWithGames()
    {
        using var cmd = Cmd("SELECT MAX(season) FROM games WHERE " + Played);
        return cmd.ExecuteScalar() as string;
    }

    public IReadOnlyList<TeamSeason> GetTeamsInSeason(string season)
    {
        using var cmd = Cmd(
            "SELECT team_id, season, city, name, abbreviation FROM team_seasons WHERE season = $season AND team_id IN " +
            "(SELECT home_team_id FROM games WHERE season = $season AND " + Played +
            " UNION SELECT away_team_id FROM games WHERE season = $season AND " + Played + ") " +
            "ORDER BY city, name");
        cmd.Set("$season", season);
        using var r = cmd.ExecuteReader();
        var list = new List<TeamSeason>();
        while (r.Read()) list.Add(new TeamSeason(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        return list;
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

    public void SavePlays(string gameId, IReadOnlyList<GamePlay> plays, DateTimeOffset at)
    {
        using var cmd = Cmd("INSERT INTO game_plays (game_id, fetched_at, data) VALUES ($id, $at, $data) " +
            "ON CONFLICT(game_id) DO UPDATE SET fetched_at=excluded.fetched_at, data=excluded.data");
        cmd.Set("$id", gameId); cmd.Set("$at", at.ToString("O", CultureInfo.InvariantCulture)); cmd.Set("$data", PlaysBlob.Write(plays));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Null when the plays weren't stored yet, or can't be read.</summary>
    public IReadOnlyList<GamePlay>? GetPlays(string gameId)
    {
        using var cmd = Cmd("SELECT data FROM game_plays WHERE game_id = $id");
        cmd.Set("$id", gameId);
        return cmd.ExecuteScalar() is byte[] data ? PlaysBlob.Read(data) : null;
    }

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

    /// <summary>How many played games are stored, and the first and last season they come from.</summary>
    public (int Games, string First, string Last) PlayedGamesSummary()
    {
        using var cmd = Cmd("SELECT COUNT(*), COALESCE(MIN(season), ''), COALESCE(MAX(season), '') FROM games WHERE home_pts IS NOT NULL");
        using var r = cmd.ExecuteReader();
        r.Read();
        return (r.GetInt32(0), r.GetString(1), r.GetString(2));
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

    /// <param name="seasons">Each player's season, aligned with <paramref name="playerIds"/>; stored comma-separated.</param>
    public long SaveComparison(string name, IReadOnlyList<int> playerIds, IReadOnlyList<string> seasons, string mode, DateTimeOffset createdAt)
    {
        using var cmd = Cmd(
            "INSERT INTO saved_comparisons (name, player_ids, player_seasons, mode, created_at) VALUES ($name, $ids, $seasons, $mode, $at); " +
            "SELECT last_insert_rowid()");
        cmd.Set("$name", name);
        cmd.Set("$ids", string.Join(",", playerIds.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        cmd.Set("$seasons", string.Join(",", seasons));
        cmd.Set("$mode", mode);
        cmd.Set("$at", createdAt.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<SavedComparison> GetSavedComparisons()
    {
        using var cmd = Cmd("SELECT id, name, player_ids, mode, created_at, player_seasons FROM saved_comparisons");
        using var r = cmd.ExecuteReader();
        var list = new List<SavedComparison>();
        while (r.Read())
        {
            var ids = r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
            // Saved before migration 004, or with fewer seasons than players: the missing ones are null ("use the default").
            var stored = r.IsDBNull(5) ? Array.Empty<string>() : r.GetString(5).Split(',');
            var seasons = ids.Select((_, i) => i < stored.Length && stored[i].Length > 0 ? stored[i] : null).ToList();
            list.Add(new SavedComparison(r.GetInt64(0), r.GetString(1), ids, seasons, r.GetString(3), ParseTime(r.GetString(4))));
        }
        return list.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToList();
    }

    public void DeleteSavedComparison(long id)
    {
        using var cmd = Cmd("DELETE FROM saved_comparisons WHERE id = $id");
        cmd.Set("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Saved game ids, most recently saved first.</summary>
    public IReadOnlyList<string> GetSavedGames() =>
        Query("SELECT game_id FROM saved_games ORDER BY saved_at DESC, game_id DESC", [], r => r.GetString(0));

    /// <summary>Saved performances, most recently saved first.</summary>
    public IReadOnlyList<(string GameId, int PlayerId)> GetSavedPerformances() =>
        Query("SELECT game_id, player_id FROM saved_performances ORDER BY saved_at DESC, game_id DESC, player_id", [], r => (r.GetString(0), r.GetInt32(1)));

    /// <summary>The best performances on this day of the year in earlier years, one a player. Games without scores (before 1983-84) aren't among them.</summary>
    public IReadOnlyList<(string GameId, int PlayerId)> GetBestOnThisDay(DateOnly today, int most)
    {
        // Every year's date by itself, which the index on the date answers at once.
        var days = Enumerable.Range(Seasons.FirstStartYear, Math.Max(0, today.Year - Seasons.FirstStartYear))
            .Where(y => today.Day <= DateTime.DaysInMonth(y, today.Month)).Select(y => $"'{FormatDate(new DateOnly(y, today.Month, today.Day))}'").ToList();
        if (days.Count == 0) return [];
        return Query("SELECT l.game_id, l.player_id, MAX(l.score) FROM games g JOIN player_game_lines l ON l.game_id = g.game_id " +
              $"WHERE g.date IN ({string.Join(", ", days)}) AND l.score IS NOT NULL GROUP BY l.player_id ORDER BY MAX(l.score) DESC, l.player_id LIMIT $n",
            [("$n", most)], r => (r.GetString(0), r.GetInt32(1)));
    }

    /// <summary>Saves or removes a game. Saving one already saved keeps its first time.</summary>
    public void SetGameSaved(string gameId, bool saved, DateTimeOffset at)
    {
        using var cmd = Cmd(saved ? "INSERT OR IGNORE INTO saved_games (game_id, saved_at) VALUES ($g, $t)" : "DELETE FROM saved_games WHERE game_id = $g");
        cmd.Set("$g", gameId);
        if (saved) cmd.Set("$t", at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Saves or removes a player's performance in a game.</summary>
    public void SetPerformanceSaved(string gameId, int playerId, bool saved, DateTimeOffset at)
    {
        using var cmd = Cmd(saved
            ? "INSERT OR IGNORE INTO saved_performances (game_id, player_id, saved_at) VALUES ($g, $p, $t)"
            : "DELETE FROM saved_performances WHERE game_id = $g AND player_id = $p");
        cmd.Set("$g", gameId);
        cmd.Set("$p", playerId);
        if (saved) cmd.Set("$t", at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    /// <summary>One player's line in one game, or null.</summary>
    /// <summary>The player's newest game of any season and type with minutes played; null when there is none.</summary>
    public string? LatestPlayerGameId(int playerId) =>
        Query("SELECT l.game_id FROM player_game_lines l JOIN games g USING (game_id) WHERE l.player_id = $p AND l.min IS NOT 0 " +
              "ORDER BY g.date DESC, l.game_id DESC LIMIT 1", [("$p", playerId)], r => r.GetString(0)).FirstOrDefault();

    /// <summary>The last season the player played a Regular Season game in.</summary>
    public string? LatestRegularSeason(int playerId) =>
        Query("SELECT MAX(g.season) FROM player_game_lines l JOIN games g USING (game_id) WHERE l.player_id = $p AND l.min IS NOT 0 " +
              "AND g.season_type = 'Regular Season'", [("$p", playerId)], r => r.IsDBNull(0) ? null : r.GetString(0)).FirstOrDefault();

    /// <summary>
    /// Regular Season averages in a season, or in every season for a null one, with the team and season of the last game
    /// counted. Null without a game.
    /// </summary>
    public PlayerAverages? GetPlayerAverages(int playerId, string? season)
    {
        var gaps = GetSeasonGaps(playerId).Where(g => g.SeasonType == SeasonTypes.Regular && (season is null || g.Season == season)).ToList();
        double? Average(SqliteDataReader r, int at, string stat)
        {
            var (sum, known) = (r.IsDBNull(at) ? 0 : r.GetDouble(at), r.GetInt32(at + 1));
            foreach (var g in gaps.Where(g => g.Stat == stat)) (sum, known) = (sum + g.Value, known + g.Games);
            return known == 0 || !StatTotals.Enough(known, r.GetInt32(0)) ? null : sum / known;
        }
        return Query("WITH played AS (SELECT l.pts, l.reb, l.ast, l.team_id, g.season, g.date, l.game_id FROM player_game_lines l JOIN games g USING (game_id) " +
              "WHERE l.player_id = $p AND l.min IS NOT 0 AND g.season_type = 'Regular Season' AND ($s = '' OR g.season = $s)) " +
              "SELECT COUNT(*), AVG(pts), SUM(reb), COUNT(reb), SUM(ast), COUNT(ast), (SELECT team_id FROM played ORDER BY date DESC, game_id DESC LIMIT 1), MAX(season) FROM played",
            [("$p", playerId), ("$s", season ?? "")],
            r => r.GetInt32(0) == 0 ? null : new PlayerAverages(r.GetDouble(1), Average(r, 2, "REB"), Average(r, 4, "AST"), r.GetInt32(6), r.GetString(7))).FirstOrDefault();
    }

    public PlayerGameLine? GetPlayerGameLine(string gameId, int playerId) =>
        Query("SELECT team_id, min, pts, reb, oreb, dreb, ast, stl, blk, tov, pf, fgm, fga, fg3m, fg3a, ftm, fta, plus_minus " +
              "FROM player_game_lines WHERE game_id = $g AND player_id = $p", [("$g", gameId), ("$p", playerId)],
            r => PlayerLine(r, gameId, playerId, 0)).FirstOrDefault();

    /// <summary>A player's line from its team, minutes and <see cref="StatCols"/>, which start at the column <paramref name="at"/>.</summary>
    private static PlayerGameLine PlayerLine(SqliteDataReader r, string gameId, int playerId, int at)
    {
        int? N(int i) => r.IsDBNull(at + 2 + i) ? null : r.GetInt32(at + 2 + i);
        return new PlayerGameLine(gameId, playerId, r.GetInt32(at), r.IsDBNull(at + 1) ? null : r.GetDouble(at + 1),
            r.GetInt32(at + 2), N(1), N(2), N(3), N(4), N(5), N(6), N(7), N(8), r.GetInt32(at + 11), N(10), N(11), N(12), r.GetInt32(at + 15), N(14), N(15));
    }

    /// <summary>A team's line from is_home, won and <see cref="StatCols"/>, which start at the column <paramref name="at"/>.</summary>
    private static TeamGameLine TeamLine(SqliteDataReader r, string gameId, int teamId, int at)
    {
        int? N(int i) => r.IsDBNull(at + 2 + i) ? null : r.GetInt32(at + 2 + i);
        return new TeamGameLine(gameId, teamId, r.GetInt32(at) != 0, r.GetInt32(at + 1) != 0,
            r.GetInt32(at + 2), N(1), N(2), N(3), N(4), N(5), N(6), N(7), N(8), r.GetInt32(at + 11), N(10), N(11), N(12), r.GetInt32(at + 15), N(14), N(15));
    }

    private static DateTimeOffset ParseTime(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    /// <summary>Runs a query built by Core (never from typed text) with its parameters, and reads every row.</summary>
    internal List<T> Query<T>(string sql, IEnumerable<(string Name, object Value)> parameters, Func<SqliteDataReader, T> read)
    {
        using var cmd = Cmd(sql);
        foreach (var (name, value) in parameters) cmd.Set(name, value);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    /// <summary>Hands each row to <paramref name="read"/> without keeping any, for results too long to hold.</summary>
    internal void Each(string sql, IEnumerable<(string Name, object Value)> parameters, Action<SqliteDataReader> read)
    {
        using var cmd = Cmd(sql);
        foreach (var (name, value) in parameters) cmd.Set(name, value);
        using var r = cmd.ExecuteReader();
        while (r.Read()) read(r);
    }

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
