using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Pivot.Core.Data;
using Pivot.Core.Scores;

namespace Pivot.Core.StatSearch;

/// <summary>
/// One result. A game row has <see cref="GameId"/>, <see cref="Date"/> and the opponent; a row over several games has
/// <see cref="Games"/>. PlayerId is 0 for a team's row. A streak also has the days it began and last went on,
/// and no TeamAbbr when it carried over to another team.
/// </summary>
public sealed record StatRow(int Rank, int PlayerId, string Name, int TeamId, string TeamAbbr, string Season, int Games,
    IReadOnlyDictionary<string, double?> Values, string GameId = "", DateOnly? Date = null, string SeasonType = "",
    int OpponentId = 0, string OpponentAbbr = "", bool Home = false, bool Won = false, int TeamPts = 0, int OpponentPts = 0,
    DateOnly? From = null, DateOnly? To = null, bool Active = false);

/// <summary>The rows shown, how many matched in all, and by how many different players or teams.</summary>
public sealed record StatResult(IReadOnlyList<StatRow> Rows, int Total, int Subjects, IReadOnlyList<string> Columns, int MinGames)
{
    /// <summary>Whether both hold the same rows and columns; the records' own equality compares their lists by reference.</summary>
    public bool SameAs(StatResult? other) => other is not null
        && (Total, Subjects, MinGames) == (other.Total, other.Subjects, other.MinGames) && Columns.SequenceEqual(other.Columns)
        && Rows.Count == other.Rows.Count && Rows.Zip(other.Rows).All(p =>
            p.First with { Values = p.Second.Values } == p.Second && p.First.Values.Count == p.Second.Values.Count
            && p.First.Values.All(v => p.Second.Values.TryGetValue(v.Key, out var value) && Equals(value, v.Value)));
}

/// <summary>Runs a <see cref="StatQuery"/>. SQL text comes only from <see cref="StatNames"/> and constants; values are parameters.</summary>
public static class StatQueryRunner
{
    private static readonly string[] GameColumns = [StatNames.Score, "MIN", "PTS", "REB", "AST", "STL", "BLK", "FG3M", "TS%"];
    private static readonly string[] TeamColumns = ["PTS", StatNames.OppPts, "REB", "AST", "TOV", "FG%", "3P%", "FT%"];

    // The bare columns next to MAX(g.date) come from that latest row (SQLite's documented rule for a lone MAX).
    private const string Opponent = "(CASE WHEN g.home_team_id = l.team_id THEN g.away_team_id ELSE g.home_team_id END)";
    private const string Home = "(g.home_team_id = l.team_id)";
    private const string Won = "((g.home_pts > g.away_pts) = (g.home_team_id = l.team_id))";

    public static StatResult Run(PivotDb db, StatQuery q)
    {
        var abbreviations = db.GetTeamNames().GroupBy(t => t.TeamId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(t => t.Season, t => t));
        TeamSeason? TeamOf(int id, string season) =>
            abbreviations.TryGetValue(id, out var seasons) ? seasons.GetValueOrDefault(season) ?? seasons.Values.Last() : null;
        string Abbr(int id, string season) => TeamOf(id, season)?.Abbreviation ?? "";
        string TeamName(int id, string season) => TeamOf(id, season) is { } t ? Teams.TeamNames.Display(t) : id.ToString(CultureInfo.InvariantCulture);

        return q.Show switch
        {
            StatShow.Games => Games(db, q, Abbr, TeamName),
            StatShow.Streaks => Streaks(db, q, Abbr, TeamName),
            StatShow.Counts => Counts(db, q, Abbr, TeamName),
            _ => Combined(db, q, Abbr, TeamName),
        };
    }

    /// <summary>The value columns: the usual ones, plus any stat the question limits or sorts by.</summary>
    internal static IReadOnlyList<string> ColumnsFor(StatQuery q)
    {
        if (q.Brief) return q.Show is StatShow.Counts or StatShow.Streaks ? [StatNames.Games] : [q.Sort];
        var asked = q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat]).Append(q.Sort)
            .Where(s => s != StatNames.Games && s != StatNames.Date && s != StatNames.Doubles && !(q.Teams && s == StatNames.Score)).Distinct().ToList();
        if (q.Show == StatShow.Counts) return [StatNames.Games, .. asked];
        if (q.Show == StatShow.Streaks) return [StatNames.Games, .. (q.Teams ? new[] { "PTS", StatNames.OppPts } : ["PTS", "REB", "AST"]).Union(asked)];
        var usual = q.Teams ? TeamColumns : GameColumns;
        return [.. usual, .. asked.Where(s => !usual.Contains(s))];
    }

    // ---- One row per game ----

    private static StatResult Games(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var where = Where(q, conditions: true);
        var from = From(q) + where.Sql;
        var columns = ColumnsFor(q);
        var subject = Subject(q);
        var (total, subjects) = db.Query($"SELECT COUNT(*), COUNT(DISTINCT {subject}){from}", where.Parameters, r => (r.GetInt32(0), r.GetInt32(1)))[0];
        var name = q.Teams ? "''" : "p.name";
        var sort = StatNames.IsKnown(q.Sort) && q.Sort != StatNames.Games && !(q.Teams && q.Sort == StatNames.Score) ? q.Sort : "PTS";
        var sql = $"SELECT {subject}, {name}, l.team_id, g.season, g.game_id, g.date, g.season_type, {Opponent}, {Home}, {Won}, g.home_pts, g.away_pts, " +
            string.Join(", ", columns.Select(StatNames.GameSql)) + from +
            $" ORDER BY {(q.Sort == StatNames.Date ? "g.date" : StatNames.GameSql(sort))} {(q.Descending ? "DESC" : "ASC")} NULLS LAST, {(sort == "PTS" ? "" : "l.pts DESC, ")}g.date DESC, g.game_id, {subject} LIMIT {Limit(q)}";
        var rank = 0;
        var rows = db.Query(sql, where.Parameters, r =>
        {
            var (team, season, home) = (r.GetInt32(2), r.GetString(3), r.GetInt32(8) != 0);
            var (homePts, awayPts) = (r.GetInt32(10), r.GetInt32(11));
            return new StatRow(++rank, q.Teams ? 0 : r.GetInt32(0), q.Teams ? teamName(team, season) : r.GetString(1), team, abbr(team, season), season, 1,
                Read(r, columns, 12), r.GetString(4), Day(r.GetString(5)), r.GetString(6),
                r.GetInt32(7), abbr(r.GetInt32(7), season), home, r.GetInt32(9) != 0, home ? homePts : awayPts, home ? awayPts : homePts);
        });
        return new StatResult(rows, total, subjects, columns, 0);
    }

    private static Dictionary<string, double?> Read(SqliteDataReader r, IReadOnlyList<string> columns, int first)
    {
        var values = new Dictionary<string, double?>();
        for (var i = 0; i < columns.Count; i++) values[columns[i]] = r.IsDBNull(first + i) ? null : r.GetDouble(first + i);
        return values;
    }

    // ---- How many matching games ----

    private static StatResult Counts(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var where = Where(q, conditions: true);
        var columns = ColumnsFor(q);
        var stats = columns.Skip(1).ToList(); // each asked stat's average over the matching games
        var sql = $"SELECT {Subject(q)}, {(q.Teams ? "''" : "p.name")}, MAX(g.date), l.team_id, g.season, COUNT(*)" +
            string.Concat(stats.Select(s => $", {StatNames.AverageSql(s)}")) + From(q) + where.Sql +
            $" GROUP BY {Subject(q)}{(q.BySeason ? ", g.season" : "")}";
        var rows = db.Query(sql, where.Parameters, r =>
        {
            var values = new Dictionary<string, double?> { [StatNames.Games] = r.GetInt32(5) };
            for (var i = 0; i < stats.Count; i++) values[stats[i]] = r.IsDBNull(6 + i) ? null : r.GetDouble(6 + i);
            return SpanRow(q, r, values, r.GetInt32(5), abbr, teamName);
        });
        var least = q.MinGames ?? 1;
        return Rank(q, rows.Where(x => x.Games >= least), columns, least);
    }

    private static StatRow SpanRow(StatQuery q, SqliteDataReader r, IReadOnlyDictionary<string, double?> values, int games,
        Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var (team, season) = (r.GetInt32(3), r.GetString(4));
        return new StatRow(0, q.Teams ? 0 : r.GetInt32(0), q.Teams ? teamName(team, season) : r.GetString(1), team, abbr(team, season), season, games, values);
    }

    // ---- Games in a row ----

    /// <summary>A run of matching games while it is being counted.</summary>
    private sealed class Streak(string from, int stats)
    {
        public readonly string From = from;
        public readonly double[] Sums = new double[stats];
        public readonly int[] Known = new int[stats];
        public string To = "", Season = "";
        public int Team, Games;
        public bool Ended, Moved;
    }

    /// <summary>
    /// The longest run of matching games of each player or team, or every run when the question names who. Games a player
    /// missed don't break a run, and neither does a new season unless the list goes season by season.
    /// </summary>
    private static StatResult Streaks(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var where = Where(q, conditions: false, match: true);
        var columns = ColumnsFor(q);
        var stats = columns.Skip(1).ToList();
        var sql = $"SELECT {Subject(q)}, g.date, g.season, l.team_id, {where.Match}" + string.Concat(stats.Select(s => $", {StatNames.GameSql(s)}")) +
            From(q) + where.Sql + $" ORDER BY {Subject(q)}, g.date, g.game_id";
        var least = Math.Max(2, q.MinGames ?? 2);
        var found = new List<(int Id, Streak Run)>();
        var (id, season, latest) = (0, "", "");
        Streak? run = null;
        void Close(bool ended)
        {
            if (run is { } done && done.Games >= least)
            {
                done.Ended = ended;
                found.Add((id, done));
            }
            run = null;
        }
        db.Each(sql, where.Parameters, r =>
        {
            var (subject, day, year) = (r.GetInt32(0), r.GetString(1), r.GetString(2));
            if (subject != id || q.BySeason && year != season) Close(ended: false);
            (id, season) = (subject, year);
            if (string.CompareOrdinal(year, latest) > 0) latest = year;
            if (r.IsDBNull(4) || r.GetInt32(4) == 0)
            {
                Close(ended: true);
                return;
            }
            run ??= new Streak(day, stats.Count);
            run.Moved |= run.Games > 0 && run.Team != r.GetInt32(3);
            (run.To, run.Season, run.Team) = (day, year, r.GetInt32(3));
            run.Games++;
            for (var i = 0; i < stats.Count; i++)
                if (!r.IsDBNull(5 + i))
                {
                    run.Sums[i] += stats[i] == StatNames.Score ? Math.Min(PerformanceScore.Ten, r.GetDouble(5 + i)) : r.GetDouble(5 + i);
                    run.Known[i]++;
                }
        });
        Close(ended: false);

        var names = q.Teams ? [] : db.Query("SELECT player_id, name FROM players", [], r => (r.GetInt32(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2);
        var rows = found.Select(f =>
        {
            var x = f.Run;
            var values = new Dictionary<string, double?> { [StatNames.Games] = x.Games };
            for (var i = 0; i < stats.Count; i++) values[stats[i]] = x.Known[i] == 0 ? null : x.Sums[i] / x.Known[i];
            // A run nobody ended is only still going in the newest season: a retired player's last one isn't.
            return new StatRow(0, q.Teams ? 0 : f.Id, q.Teams ? teamName(x.Team, x.Season) : names.GetValueOrDefault(f.Id, ""), x.Team,
                x.Moved && !q.Teams ? "" : abbr(x.Team, x.Season), x.Season, // no one team to name after a trade
               
                x.Games, values, From: Day(x.From), To: Day(x.To), Active: !x.Ended && x.Season == latest);
        }).Where(x => !q.Active || x.Active);
        var named = q.Players.Count > 0 || q.Teams && q.Team is not null;
        if (!named && !q.BySeason) rows = rows.GroupBy(x => q.Teams ? x.TeamId : x.PlayerId).Select(g => g.OrderByDescending(x => x.Games).ThenByDescending(x => x.To).First());
        return Rank(q, rows, columns, q.MinGames ?? 1);
    }

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ---- Averages and totals ----

    private static StatResult Combined(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var where = Where(q, conditions: false);
        var columns = ColumnsFor(q);
        var wanted = columns.Concat(q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat])).Append(q.Sort).Distinct().ToList();
        var counting = StatNames.Counting.Where(s => !(q.Teams && s == "MIN")).ToList();
        var sql = $"SELECT {Subject(q)}, {(q.Teams ? "''" : "p.name")}, MAX(g.date), l.team_id, g.season, COUNT(*), SUM({StatNames.GameSql(StatNames.OppPts)}), {(q.Teams || !wanted.Contains(StatNames.Score) ? "NULL" : StatNames.AverageSql(StatNames.Score))}" +
            string.Concat(counting.Select(s => $", SUM(l.{StatNames.Column(s)})")) + From(q) + where.Sql +
            $" GROUP BY {Subject(q)}{(q.BySeason ? ", g.season" : "")}";
        var totals = q.Show == StatShow.Totals;
        var rows = db.Query(sql, where.Parameters, r =>
        {
            var games = r.GetInt32(5);
            var sums = new Dictionary<string, double> { [StatNames.OppPts] = r.IsDBNull(6) ? 0 : r.GetDouble(6) };
            for (var i = 0; i < counting.Count; i++) sums[counting[i]] = r.IsDBNull(8 + i) ? 0 : r.GetDouble(8 + i);
            double? score = r.IsDBNull(7) ? null : r.GetDouble(7); // games too short for one don't count
            var values = wanted.ToDictionary(s => s, s => s == StatNames.Score ? score : Combine(s, sums, games, totals));
            return SpanRow(q, r, values, games, abbr, teamName);
        });

        // An average over a game or two says little: unless told otherwise, ask for a share of the busiest player's games.
        var least = q.MinGames ?? (totals || q.Players.Count > 0 || q.Teams || rows.Count == 0 ? 1
            : q.BySeason ? 20 : Math.Max(1, (int)Math.Ceiling(rows.Max(x => x.Games) * q.MinGamesShare)));
        if (q.TeamGamesShare is { } share && !q.Teams)
        {
            var played = TeamGames(db, q);
            rows = rows.Where(x => x.Games >= share * played.GetValueOrDefault(x.TeamId) - 1e-9).ToList();
        }
        return Rank(q, rows.Where(x => x.Games >= least && q.Conditions.All(c => c.Than is not { } than ? Meets(c, x.Values.GetValueOrDefault(c.Stat))
            : x.Values.GetValueOrDefault(c.Stat) is { } a && x.Values.GetValueOrDefault(than) is { } b && (c.Op == StatOp.Under ? a < b : a > b))), columns, least);
    }

    /// <summary>How many of the query's games each team has played.</summary>
    private static Dictionary<int, int> TeamGames(PivotDb db, StatQuery q)
    {
        var teams = q with { Teams = true, Players = [], Rookies = false };
        var where = Where(teams, conditions: false);
        return db.Query($"SELECT l.team_id, COUNT(*){From(teams)}{where.Sql} GROUP BY l.team_id", where.Parameters, r => (r.GetInt32(0), r.GetInt32(1)))
            .ToDictionary(x => x.Item1, x => x.Item2);
    }

    private static double? Combine(string stat, Dictionary<string, double> s, int games, bool totals)
    {
        static double? Ratio(double a, double b) => b == 0 ? null : a / b;
        return stat switch
        {
            "FG%" => Ratio(s["FGM"], s["FGA"]),
            "3P%" => Ratio(s["FG3M"], s["FG3A"]),
            "FT%" => Ratio(s["FTM"], s["FTA"]),
            "TS%" => Ratio(s["PTS"], 2 * (s["FGA"] + 0.44 * s["FTA"])),
            "EFG%" => Ratio(s["FGM"] + 0.5 * s["FG3M"], s["FGA"]),
            "AST/TO" => Ratio(s["AST"], s["TOV"]),
            StatNames.Games => games,
            _ => !s.TryGetValue(stat, out var sum) ? null : totals ? sum : Ratio(sum, games),
        };
    }

    private static bool Meets(StatCondition c, double? value)
    {
        if (value is not { } v) return false;
        if (c.Stat == StatNames.Score) v = Math.Round(v, 2, MidpointRounding.AwayFromZero); // the average the table shows
        return c.Op switch
        {
            StatOp.AtLeast => v >= c.Value, StatOp.Over => v > c.Value, StatOp.AtMost => v <= c.Value,
            StatOp.Under => v < c.Value, _ => Math.Abs(v - c.Value) < 1e-9,
        };
    }

    private static StatResult Rank(StatQuery q, IEnumerable<StatRow> source, IReadOnlyList<string> columns, int least)
    {
        var all = source.ToList();
        double Key(StatRow x) => x.Values.GetValueOrDefault(q.Sort) ?? (q.Descending ? double.NegativeInfinity : double.PositiveInfinity);
        var ordered = (q.Descending ? all.OrderByDescending(Key) : all.OrderBy(Key))
            .ThenByDescending(x => x.Games).ThenBy(x => x.Name, StringComparer.Ordinal).ThenByDescending(x => x.Season, StringComparer.Ordinal);
        return new StatResult(ordered.Take(Limit(q)).Select((x, i) => x with { Rank = i + 1 }).ToList(),
            all.Count, all.Select(x => q.Teams ? x.TeamId : x.PlayerId).Distinct().Count(), columns, least);
    }

    // ---- SQL ----

    private static int Limit(StatQuery q) => Math.Clamp(q.Limit, 1, StatQuery.DefaultLimit);

    private static string Subject(StatQuery q) => q.Teams ? "l.team_id" : "l.player_id";

    /// <summary>
    /// Games first when the period or the players narrow them, so the indexes do the work. Over many seasons for everyone,
    /// reading the lines straight through is several times faster than hopping through an index.
    /// </summary>
    private static string From(StatQuery q)
    {
        var table = q.Teams ? "team_game_lines" : "player_game_lines";
        var names = q.Teams ? "" : " CROSS JOIN players p ON p.player_id = l.player_id CROSS JOIN score_seasons ss ON ss.season = g.season";
        return q.Players.Count == 0 && Seasons(q.Period) > 4
            ? $" FROM {table} l NOT INDEXED CROSS JOIN games g ON g.game_id = l.game_id{names}"
            : $" FROM games g JOIN {table} l ON l.game_id = g.game_id{names.Replace("CROSS JOIN", "JOIN")}";
    }

    /// <summary>Roughly how many seasons a period covers.</summary>
    private static int Seasons(StatPeriod p)
    {
        var first = p.From?.Year ?? (p.FirstSeason is { } a ? Core.Seasons.StartYear(a) : Core.Seasons.FirstStartYear);
        var last = p.To?.Year ?? (p.LastSeason is { } b ? Core.Seasons.StartYear(b) : 9999);
        return last - first + 1;
    }

    /// <param name="Match">Whether a game meets the limits, for a streak, whose other games count too.</param>
    private sealed record Clause(string Sql, List<(string, object)> Parameters, string Match = "1");

    private static Clause Where(StatQuery q, bool conditions, bool match = false)
    {
        var parameters = new List<(string, object)>();
        string Bind(object value)
        {
            var name = "$v" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add((name, value));
            return name;
        }

        // Which games: these also decide what "last 10 games" counts back over.
        var sql = new StringBuilder(" WHERE g.home_pts IS NOT NULL AND g.away_pts IS NOT NULL");
        if (!q.Teams) sql.Append(" AND l.min > 0");
        var p = q.Period;
        if (p.From is { } from) sql.Append(" AND g.date >= ").Append(Bind(Text(from)));
        if (p.To is { } to) sql.Append(" AND g.date <= ").Append(Bind(Text(to)));
        if (p.FirstSeason is { } first && first == p.LastSeason) sql.Append(" AND g.season = ").Append(Bind(first));
        else
        {
            if (p.FirstSeason is { } a) sql.Append(" AND g.season >= ").Append(Bind(a));
            if (p.LastSeason is { } b) sql.Append(" AND g.season <= ").Append(Bind(b));
        }
        if (q.SeasonType is { } type) sql.Append(" AND g.season_type = ").Append(Bind(type));
        if (!q.Teams && q.Players.Count > 0) sql.Append(" AND l.player_id IN (").Append(string.Join(", ", q.Players.Select(x => Bind(x.Id)))).Append(')');
        if (q.Team is { } team) sql.Append(" AND l.team_id = ").Append(Bind(team.Id));
        if (q.Opponent is { } opponent) sql.Append(" AND ").Append(Opponent).Append(" = ").Append(Bind(opponent.Id));
        if (q.Home is { } home) sql.Append(" AND ").Append(Home).Append(" = ").Append(Bind(home ? 1 : 0));
        if (q.Rookies && !q.Teams) sql.Append(" AND p.from_year = CAST(substr(g.season, 1, 4) AS INTEGER)");

        if (q.Position is { } position && !q.Teams) sql.Append(" AND instr(p.position, ").Append(Bind(position)).Append(") > 0");
        if (q.Round is { } round) sql.Append(" AND ").Append(InRound(Bind(round.ToString(CultureInfo.InvariantCulture)), round));

        if (p.LastGames is { } n)
        {
            var id = Subject(q);
            var recent = $"SELECT gid, sid FROM (SELECT g.game_id AS gid, {id} AS sid, ROW_NUMBER() OVER (PARTITION BY {id} ORDER BY g.date DESC, g.game_id DESC) AS n{From(q)}{sql}) WHERE n <= {Bind(n)}";
            sql.Append($" AND (g.game_id, {id}) IN ({recent})");
        }

        var limits = new List<string>();
        if (q.Won is { } won) limits.Add($"{Won} = {Bind(won ? 1 : 0)}");
        if (conditions || match)
            foreach (var c in q.Conditions)
            {
                if (q.Teams && c.Stat == StatNames.Score) continue; // teams have none
                if (c.Than is { } than)
                {
                    limits.Add($"{StatNames.GameSql(c.Stat)} {(c.Op == StatOp.Under ? "<" : ">")} {StatNames.GameSql(than)}");
                    continue;
                }
                var op = c.Op switch { StatOp.AtLeast => ">=", StatOp.Over => ">", StatOp.AtMost => "<=", StatOp.Under => "<", _ => "=" };
                limits.Add($"{(c.Stat == StatNames.Score ? $"ROUND({StatNames.GameSql(c.Stat)}, 1)" : StatNames.GameSql(c.Stat))} {op} {Bind(c.Value)}");
            }
        var all = string.Join(" AND ", limits);
        if (match) return new Clause(sql.ToString(), parameters, all.Length > 0 ? $"({all})" : "1");
        if (all.Length > 0) sql.Append(" AND ").Append(all);
        return new Clause(sql.ToString(), parameters);
    }

    /// <summary>
    /// A playoff game's id gives its round from 2001-02 on. Before that only the Finals can be told: the season's last two teams.
    /// </summary>
    private static string InRound(string value, int round)
    {
        const string byId = "g.season_type = 'Playoffs' AND g.season >= '2001-02' AND substr(g.game_id, 8, 1) = ";
        if (round != 4) return $"({byId}{value})";
        return $"({byId}{value} OR g.season < '2001-02' AND g.game_id IN (SELECT a.game_id FROM games a JOIN " +
            "(SELECT season, home_team_id AS one, away_team_id AS two, MAX(date) FROM games WHERE season_type = 'Playoffs' AND season < '2001-02' GROUP BY season) f " +
            "ON f.season = a.season WHERE a.season_type = 'Playoffs' AND a.home_team_id IN (f.one, f.two) AND a.away_team_id IN (f.one, f.two)))";
    }

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
