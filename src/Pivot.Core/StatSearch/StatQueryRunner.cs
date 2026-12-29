using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Pivot.Core.Data;
using Pivot.Core.Playoffs;
using Pivot.Core.Scores;

namespace Pivot.Core.StatSearch;

/// <summary>
/// One result. A game row has <see cref="GameId"/>, <see cref="Date"/> and the opponent; a row over several games has
/// <see cref="Games"/>. PlayerId is 0 for a team's row. A streak also has the days it began and last went on,
/// and no TeamAbbr when it carried over to another team. Stage places a playoff game or series: "West Finals, Game 6".
/// Part says which quarter or half, when the question left that open.
/// </summary>
public sealed record StatRow(int Rank, int PlayerId, string Name, int TeamId, string TeamAbbr, string Season, int Games,
    IReadOnlyDictionary<string, double?> Values, string GameId = "", DateOnly? Date = null, string SeasonType = "",
    int OpponentId = 0, string OpponentAbbr = "", bool Home = false, bool Won = false, int TeamPts = 0, int OpponentPts = 0,
    DateOnly? From = null, DateOnly? To = null, bool Active = false, string Stage = "", string Part = "");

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
        if (StatFeeds.Of(q) is not null) return StatFeeds.Run(db, q);
        // Part of a game has no performance score.
        if (q.Part is not null) q = q with { Sort = q.Sort == StatNames.Score ? "PTS" : q.Sort, Conditions = q.Conditions.Where(c => c.Stat != StatNames.Score && c.Than != StatNames.Score).ToList() };
        var abbreviations = db.GetTeamNames().GroupBy(t => t.TeamId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(t => t.Season, t => t));
        TeamSeason? TeamOf(int id, string season) =>
            abbreviations.TryGetValue(id, out var seasons) ? seasons.GetValueOrDefault(season) ?? seasons.Values.Last() : null;
        string Abbr(int id, string season) => TeamOf(id, season)?.Abbreviation ?? "";
        string TeamName(int id, string season) => TeamOf(id, season) is { } t ? Teams.TeamNames.Display(t) : id.ToString(CultureInfo.InvariantCulture);

        return Staged(db, q, q.Show switch
        {
            StatShow.Games => Games(db, q, Abbr, TeamName),
            StatShow.Streaks => Streaks(db, q, Abbr, TeamName),
            StatShow.Counts => Counts(db, q, Abbr, TeamName),
            _ => Combined(db, q, Abbr, TeamName),
        });
    }

    /// <summary>Says which round, and which game of the series, each playoff row is from.</summary>
    private static StatResult Staged(PivotDb db, StatQuery q, StatResult result)
    {
        if (q.Brief) return result;
        if (q.SeasonType == SeasonTypes.Cup && q.Show == StatShow.Games)
        {
            var stages = db.Query("SELECT game_id, COALESCE(sub_label, '') FROM games WHERE season_type = $cup OR label LIKE '%NBA Cup%'", [("$cup", SeasonTypes.Cup)], r => (r.GetString(0), r.GetString(1)))
                .ToDictionary(x => x.Item1, x => x.Item2);
            return result with { Rows = result.Rows.Select(r => r with { Stage = "NBA Cup " + (stages.GetValueOrDefault(r.GameId) is { Length: > 0 } s && s != "Championship" ? s : "Final") }).ToList() };
        }
        var rows = result.Rows.Where(r => q.BySeries || r.SeasonType == SeasonTypes.Playoffs).ToList();
        if (rows.Count == 0) return result;
        var games = SeriesGames.Read(db, rows.Min(r => r.Season), rows.Max(r => r.Season));
        if (q.BySeries)
        {
            var series = games.GroupBy(g => (g.Season, Math.Min(g.HomeTeamId, g.AwayTeamId), Math.Max(g.HomeTeamId, g.AwayTeamId))).ToDictionary(g => g.Key, g => g.First().Title);
            return result with { Rows = result.Rows.Select(r => r with { Stage = series.GetValueOrDefault((r.Season, Math.Min(r.TeamId, r.OpponentId), Math.Max(r.TeamId, r.OpponentId)), "") }).ToList() };
        }
        var byId = games.ToDictionary(g => g.GameId);
        return result with { Rows = result.Rows.Select(r => byId.TryGetValue(r.GameId, out var g) ? r with { Stage = $"{g.Title}, Game {g.Number}" }
            : r.SeasonType == SeasonTypes.Playoffs ? r with { Stage = SeasonTypes.Playoffs } : r).ToList() };
    }

    /// <summary>What a row over several games stands for: a career, a season or a playoff series.</summary>
    private static string Grouping(StatQuery q) => $" GROUP BY {Subject(q)}{(q.BySeason || q.BySeries ? ", g.season" : "")}{(q.BySeries ? $", {Opponent}" : "")}";

    /// <summary>The value columns: the usual ones, plus any stat the question limits or sorts by.</summary>
    internal static IReadOnlyList<string> ColumnsFor(StatQuery q)
    {
        if (q.Part is not null && q.Sort == StatNames.Score) q = q with { Sort = "PTS" };
        if (q.Brief) return q.Show is StatShow.Counts or StatShow.Streaks ? [StatNames.Games] : [q.Sort];
        var asked = q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat]).Append(q.Sort)
            .Where(s => s != StatNames.Games && s != StatNames.Date && s != StatNames.Doubles && !(q.Teams && s == StatNames.Score)).Distinct().ToList();
        if (q.Show == StatShow.Counts) return [StatNames.Games, .. asked];
        if (q.Show == StatShow.Streaks) return [StatNames.Games, .. (q.Teams ? new[] { "PTS", StatNames.OppPts } : ["PTS", "REB", "AST"]).Union(asked)];
        var usual = q.Teams ? TeamColumns : q.Part is null ? GameColumns : GameColumns[1..];
        // A stat nobody kept yet at the time would only be a column of dashes.
        var last = q.Period.LastSeason is { } season ? Core.Seasons.StartYear(season) : int.MaxValue;
        return [.. usual.Where(s => StatNames.FirstYear(s) <= last || asked.Contains(s)), .. asked.Where(s => !usual.Contains(s))];
    }

    // ---- One row per game ----

    private static StatResult Games(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName)
    {
        var where = Where(db, q, conditions: true);
        var from = From(q) + where.Sql;
        var columns = ColumnsFor(q);
        var subject = Subject(q);
        // Counting every game there is takes as long as finding the first: a list only asked who comes first does without.
        var (total, subjects) = q.Brief && q.Conditions.Count == 0 ? (-1, -1) : db.Query($"SELECT COUNT(*), COUNT(DISTINCT {subject}){from}", where.Parameters, r => (r.GetInt32(0), r.GetInt32(1)))[0];
        var name = q.Teams ? "''" : "p.name";
        var split = q.Part is StatPart.AnyQuarter or StatPart.AnyHalf;
        var sort = StatNames.IsKnown(q.Sort) && q.Sort != StatNames.Games && !(q.Teams && q.Sort == StatNames.Score) ? q.Sort : "PTS";
        var sql = $"SELECT {subject}, {name}, l.team_id, g.season, g.game_id, g.date, g.season_type, {Opponent}, {Home}, {Won}, g.home_pts, g.away_pts, " +
            string.Join(", ", columns.Select(s => Sql(q, s))) + (split ? ", l.part" : "") + from +
            $" ORDER BY {(q.Sort == StatNames.Date ? "g.date" : Sql(q, sort))} {(q.Descending ? "DESC" : "ASC")} NULLS LAST, {(sort == "PTS" ? "" : "l.pts DESC, ")}g.date DESC, g.game_id, {subject}{(split ? ", l.part" : "")} LIMIT {Limit(q)}";
        var rank = 0;
        var rows = db.Query(sql, where.Parameters, r =>
        {
            var (team, season, home) = (r.GetInt32(2), r.GetString(3), r.GetInt32(8) != 0);
            var (homePts, awayPts) = (r.GetInt32(10), r.GetInt32(11));
            return new StatRow(++rank, q.Teams ? 0 : r.GetInt32(0), q.Teams ? teamName(team, season) : r.GetString(1), team, abbr(team, season), season, 1,
                Read(r, columns, 12), r.GetString(4), Day(r.GetString(5)), r.GetString(6),
                r.GetInt32(7), abbr(r.GetInt32(7), season), home, r.GetInt32(9) != 0, home ? homePts : awayPts, home ? awayPts : homePts)
            {
                Part = split ? StatChips.PartName(q.Part == StatPart.AnyHalf ? StatPart.FirstHalf + r.GetInt32(12 + columns.Count) - 1 : (StatPart)r.GetInt32(12 + columns.Count)) : "",
            };
        });
        return new StatResult(rows, total < 0 ? rows.Count : total, subjects < 0 ? rows.Count : subjects, columns, 0);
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
        var where = Where(db, q, conditions: true);
        var columns = ColumnsFor(q);
        var stats = columns.Skip(1).ToList(); // each asked stat's average over the matching games
        var sql = $"SELECT {Subject(q)}, {(q.Teams ? "''" : "p.name")}, MAX(g.date), l.team_id, g.season, COUNT(*)" +
            string.Concat(stats.Select(s => $", {(s == StatNames.Score ? StatNames.AverageSql(s) : $"AVG({Sql(q, s)})")}")) + (q.BySeries ? ", " + Opponent : "") + From(q) + where.Sql + Grouping(q);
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
        return new StatRow(0, q.Teams ? 0 : r.GetInt32(0), q.Teams ? teamName(team, season) : r.GetString(1), team, abbr(team, season), season, games, values)
        {
            OpponentId = q.BySeries ? r.GetInt32(r.FieldCount - 1) : 0, OpponentAbbr = q.BySeries ? abbr(r.GetInt32(r.FieldCount - 1), season) : "",
        };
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
        var where = Where(db, q, conditions: false, match: true);
        var columns = ColumnsFor(q);
        var stats = columns.Skip(1).ToList();
        var sql = $"SELECT {Subject(q)}, g.date, g.season, l.team_id, {where.Match}" + string.Concat(stats.Select(s => $", {Sql(q, s)}")) +
            From(q) + where.Sql + $" ORDER BY {Subject(q)}, g.date, g.game_id{(q.Part is StatPart.AnyQuarter or StatPart.AnyHalf ? ", l.part" : "")}";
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

    /// <summary>Whether a row over several games meets the limit.</summary>
    internal static bool Holds(StatCondition c, IReadOnlyDictionary<string, double?> values) => c.Than is not { } than ? Meets(c, values.GetValueOrDefault(c.Stat))
        : values.GetValueOrDefault(c.Stat) is { } a && values.GetValueOrDefault(than) is { } b && (c.Op == StatOp.Under ? a < b : a > b);

    private static StatResult Combined(PivotDb db, StatQuery q, Func<int, string, string> abbr, Func<int, string, string> teamName, bool all = false, IReadOnlyList<string>? only = null)
    {
        var where = Where(db, q, conditions: false);
        // Over all of history the order comes first, from the stats that decide it; the other columns then only take the rows shown.
        var narrow = q.Players.Count == 0 && !q.Teams && !q.Brief && Seasons(q) > 4;
        var columns = only ?? ColumnsFor(narrow ? q with { Brief = true } : q);
        var wanted = columns.Where(c => c != StatNames.Date).Concat(q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat])).Append(q.Sort).Distinct().ToList();
        // A sum is only over the games that have the stat, and comes with how many those are. For a rate: the tries and makes.
        var summed = wanted.Where(s => s is not (StatNames.Score or StatNames.Games or StatNames.Date) && !(q.Teams && s == "MIN")).ToList();
        // A career that began before 1983-84 has a score only when that covers half of it.
        var score = q.Teams || !wanted.Contains(StatNames.Score) ? "NULL" : $"CASE WHEN SUM(g.season >= '{Core.Seasons.First(SeasonEra.BoxScores)}') * 2 >= COUNT(*) THEN {StatNames.AverageSql(StatNames.Score)} END";
        var sql = $"SELECT {Subject(q)}, {(q.Teams ? "''" : "p.name")}, MAX(g.date), l.team_id, g.season, COUNT(*), {score}" +
            string.Concat(summed.Select(s => StatNames.PartsSql(s) is { } rate
                ? $", SUM(CASE WHEN {rate.Makes} IS NOT NULL THEN {rate.Tries} END), COUNT({rate.Tries} + {rate.Makes}), SUM(CASE WHEN {rate.Tries} IS NOT NULL THEN {rate.Makes} END)"
                : $", SUM({Sql(q, s)}), COUNT({Sql(q, s)}), 0")) + (q.BySeries ? ", " + Opponent : "") + From(q) + where.Sql + Grouping(q);
        var totals = q.Show == StatShow.Totals;
        var gaps = Gaps(db, q);
        var rows = db.Query(sql, where.Parameters, r =>
        {
            var games = r.GetInt32(5);
            var values = wanted.ToDictionary(s => s, s => s == StatNames.Games ? games : (double?)null);
            if (values.ContainsKey(StatNames.Score)) values[StatNames.Score] = r.IsDBNull(6) ? null : r.GetDouble(6); // games too short for one don't count
            var official = gaps?[(r.GetInt32(0), q.BySeason ? r.GetString(4) : "")];
            for (var i = 0; i < summed.Count; i++)
            {
                double Part(int n) => r.IsDBNull(7 + 3 * i + n) ? 0 : r.GetDouble(7 + 3 * i + n);
                var (sum, known, makes) = (Part(0), Part(1), Part(2));
                foreach (var g in official ?? [])
                    if (g.Stat == summed[i]) (sum, known, makes) = (sum + g.Value, known + g.Games, makes + (g.Stat == "TS%" ? g.Made / 2 : g.Made));
                if (!Stats.StatTotals.Enough((int)known, games)) continue;
                values[summed[i]] = StatNames.PartsSql(summed[i]) is not null ? sum == 0 ? null : makes / sum : totals ? sum : known == 0 ? null : sum / known;
            }
            return SpanRow(q, r, values, games, abbr, teamName);
        });

        if (all) return new StatResult(rows, rows.Count, rows.Count, columns, 1);

        // An average over a game or two says little: unless told otherwise, ask for a share of the busiest player's games.
        var least = q.MinGames ?? (q.BySeason && q.Players.Count == 1 && q.SeasonType == SeasonTypes.Regular && !totals && q.Sort != StatNames.Date && rows.Count > 0 ? Math.Max(1, Math.Min(20, rows.Max(x => x.Games) / 2))
            : q.BySeason && q.Teams && q.Team is null && q.SeasonType == SeasonTypes.Playoffs && q.Round is null && !totals && rows.Count > 0 ? Math.Min(8, rows.Max(x => x.Games))
            : totals || q.Players.Count > 0 || q.Teams || rows.Count == 0 ? 1
            : q.BySeries || q.Round is not null && q.BySeason ? 3
            : q.BySeason && q.SeasonType == SeasonTypes.Playoffs ? Math.Min(8, rows.Max(x => x.Games))
            : q.BySeason ? q.Conditions.Any(c => !c.Implied) ? 20 : Math.Min(41, Math.Max(1, rows.Max(x => x.Games) / 2)) : Math.Max(1, (int)Math.Ceiling(rows.Max(x => x.Games) * q.MinGamesShare)));
        if (q.TeamGamesShare is { } share && !q.Teams)
        {
            var played = TeamGames(db, q);
            rows = rows.Where(x => x.Games >= share * played.GetValueOrDefault(x.TeamId) - 1e-9).ToList();
        }
        var ranked = Rank(q, rows.Where(x => x.Games >= least && q.Conditions.All(c => Holds(c, x.Values))), columns, least);
        if (!narrow || ranked.Rows.Count == 0) return ranked;

        (int, string, int) Key(StatRow x) => (x.PlayerId, q.BySeason || q.BySeries ? x.Season : "", x.OpponentId);
        var shown = q with { Players = ranked.Rows.Select(x => new NamedId(x.PlayerId, x.Name)).DistinctBy(x => x.Id).ToList(), Conditions = [], MinGames = 1, TeamGamesShare = null, Limit = int.MaxValue };
        var filled = Combined(db, shown, abbr, teamName, all: true, ColumnsFor(q)).Rows.ToDictionary(Key, x => x.Values);
        return ranked with { Columns = ColumnsFor(q), Rows = ranked.Rows.Select(x => filled.TryGetValue(Key(x), out var values) ? x with { Values = values } : x).ToList() };
    }

    /// <summary>
    /// What the league's official totals add to the logs of old games, by player, and season when the list goes season by
    /// season. They only fit whole seasons: null when the question is about some of the games.
    /// </summary>
    private static ILookup<(int, string), SeasonGap>? Gaps(PivotDb db, StatQuery q)
    {
        var p = q.Period;
        if (q.Part is not null || q.Teams || q.SeasonType is null or SeasonTypes.Cup || q.Opponent is not null || q.Home is not null || q.Won is not null || q.OfSeries || q.FaceOff || q.BySeries
            || p.From is not null || p.To is not null || p.LastGames is not null) return null;
        var first = p.FirstSeason;
        if (Core.Seasons.First(q.Era) is { } era && string.CompareOrdinal(era, first) > 0) first = era;
        if (first is not null && Core.Seasons.HasBoxScores(first)) return null; // from here on the logs have it all
        return db.GetSeasonGaps().Where(g => g.SeasonType == q.SeasonType && (q.Team is null || g.TeamId == q.Team.Id)
                && (first is null || string.CompareOrdinal(g.Season, first) >= 0) && (p.LastSeason is null || string.CompareOrdinal(g.Season, p.LastSeason) <= 0)
                && (p.Only is null || p.Only.Split(',').Contains(g.Season)))
            .ToLookup(g => (g.PlayerId, q.BySeason ? g.Season : ""));
    }

    /// <summary>How many of the query's games each team has played.</summary>
    private static Dictionary<int, int> TeamGames(PivotDb db, StatQuery q)
    {
        var teams = q with { Teams = true, Players = [], Rookies = false };
        var where = Where(db, teams, conditions: false);
        return db.Query($"SELECT l.team_id, COUNT(*){From(teams)}{where.Sql} GROUP BY l.team_id", where.Parameters, r => (r.GetInt32(0), r.GetInt32(1)))
            .ToDictionary(x => x.Item1, x => x.Item2);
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

    internal static StatResult Rank(StatQuery q, IEnumerable<StatRow> source, IReadOnlyList<string> columns, int least)
    {
        var all = source.ToList();
        if (q.Sort == StatNames.Date) // the seasons in order
            all = (q.Descending ? all.OrderByDescending(x => x.Season, StringComparer.Ordinal) : all.OrderBy(x => x.Season, StringComparer.Ordinal)).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        double Key(StatRow x) => q.Sort == StatNames.Date ? 0 : x.Values.GetValueOrDefault(q.Sort) ?? (q.Descending ? double.NegativeInfinity : double.PositiveInfinity);
        var ordered = (q.Descending ? all.OrderByDescending(Key) : all.OrderBy(Key))
            .ThenByDescending(x => q.Sort == StatNames.Date ? 0 : x.Games).ThenBy(x => q.Sort == StatNames.Date ? "" : x.Name, StringComparer.Ordinal)
            .ThenByDescending(x => q.Sort == StatNames.Date ? "" : x.Season, StringComparer.Ordinal);
        return new StatResult(ordered.Take(Limit(q)).Select((x, i) => x with { Rank = i + 1 }).ToList(),
            all.Count, all.Select(x => q.Teams ? x.TeamId : x.PlayerId).Distinct().Count(), columns, least);
    }

    // ---- SQL ----

    /// <summary>A list holds 200 at most; int.MaxValue asks for everyone, to find a place far down.</summary>
    private static int Limit(StatQuery q) => q.Limit == int.MaxValue ? q.Limit : Math.Clamp(q.Limit, 1, StatQuery.DefaultLimit);

    /// <summary>A stat of one line. What a team allowed in part of a game follows from its own points; for a player nobody can say.</summary>
    private static string Sql(StatQuery q, string stat) => q.Part is null || stat != StatNames.OppPts ? StatNames.GameSql(stat) : q.Teams ? "(l.pts - l.plus_minus)" : "NULL";

    /// <summary>The lines of part of a game, under the names the lines of whole games have. A half without one of its quarters is the other one.</summary>
    private static string PartLines(StatQuery q, StatPart part)
    {
        var whose = q.Teams ? "team" : "player";
        string Lines(int number, params int[] quarters)
        {
            string Sum(string stat) => quarters.Length == 1 ? $"{stat}{quarters[0]}" : $"({string.Join(" + ", quarters.Select(n => $"COALESCE({stat}{n}, 0)"))})";
            return $"SELECT game_id, {(q.Teams ? "" : "player_id, ")}team_id, {(q.Teams ? "NULL" : Sum("sec") + " / 60.0")} AS min, {string.Join(", ", PivotDb.QuarterStats.Select(s => $"{Sum(s)} AS {s}"))}, {number} AS part " +
                $"FROM {whose}_quarters WHERE {string.Join(" OR ", quarters.Select(n => $"pts{n} IS NOT NULL"))}";
        }
        return "(" + part switch
        {
            StatPart.FirstHalf => Lines(1, 1, 2), StatPart.SecondHalf => Lines(2, 3, 4),
            StatPart.AnyHalf => $"{Lines(1, 1, 2)} UNION ALL {Lines(2, 3, 4)}",
            StatPart.AnyQuarter => string.Join(" UNION ALL ", Enumerable.Range(1, 4).Select(n => Lines(n, n))),
            _ => Lines((int)part, (int)part),
        } + ")";
    }

    private static string Subject(StatQuery q) => q.Teams ? "l.team_id" : "l.player_id";

    /// <summary>
    /// Games first when the period or the players narrow them, so the indexes do the work. Over many seasons for everyone,
    /// reading the lines straight through is several times faster than hopping through an index.
    /// </summary>
    private static string From(StatQuery q)
    {
        var table = q.Part is { } part ? PartLines(q, part) : q.Teams ? "team_game_lines" : "player_game_lines";
        var names = q.Teams ? "" : " CROSS JOIN players p ON p.player_id = l.player_id";
        var many = q.Players.Count is 0 or > 20;
        // Few games are playoff games, so those come first; left to itself, SQLite may start with the players instead.
        if (many && (q.OfSeries || q.SeasonType is SeasonTypes.Playoffs or SeasonTypes.Cup))
            return $" FROM games g CROSS JOIN {table} l ON l.game_id = g.game_id{names}";
        return many && Seasons(q) > 4
            ? $" FROM {table} l{(q.Part is null ? " NOT INDEXED" : "")} CROSS JOIN games g ON g.game_id = l.game_id{names}"
            : $" FROM games g JOIN {table} l ON l.game_id = g.game_id{names.Replace("CROSS JOIN", "JOIN")}";
    }

    /// <summary>Roughly how many seasons a question covers.</summary>
    private static int Seasons(StatQuery q)
    {
        var p = q.Period;
        if (p.Only is { } only) return only.Split(',').Length;
        var first = p.From?.Year ?? (p.FirstSeason is { } a ? Core.Seasons.StartYear(a) : Core.Seasons.First(q.Era) is { } era ? Core.Seasons.StartYear(era) : Core.Seasons.FirstStartYear);
        var last = p.To?.Year ?? (p.LastSeason is { } b ? Core.Seasons.StartYear(b) : 9999);
        return last - first + 1;
    }

    /// <param name="Match">Whether a game meets the limits, for a streak, whose other games count too.</param>
    private sealed record Clause(string Sql, List<(string, object)> Parameters, string Match = "1");

    private static Clause Where(PivotDb db, StatQuery q, bool conditions, bool match = false)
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
        if (!q.Teams) sql.Append(" AND l.min IS NOT 0"); // nobody knows the minutes of many old games
        var p = q.Period;
        if (p.From is { } from) sql.Append(" AND g.date >= ").Append(Bind(Text(from)));
        if (p.To is { } to) sql.Append(" AND g.date <= ").Append(Bind(Text(to)));
        if (p.FirstSeason is { } first && first == p.LastSeason) sql.Append(" AND g.season = ").Append(Bind(first));
        else
        {
            if (p.FirstSeason is { } a) sql.Append(" AND g.season >= ").Append(Bind(a));
            if (p.LastSeason is { } b) sql.Append(" AND g.season <= ").Append(Bind(b));
        }
        if (p.Only is { } only) sql.Append(" AND g.season IN (").Append(string.Join(", ", only.Split(',').Select(x => Bind(x)))).Append(')');
        if (Core.Seasons.First(q.Era) is { } era) sql.Append(" AND g.season >= ").Append(Bind(era));
        if (q.SeasonType == SeasonTypes.Cup)
            // Only the final counts for nothing else: the others are regular season games as well, known by their label.
            sql.Append(q.Round switch
            {
                4 => $" AND g.season_type = '{SeasonTypes.Cup}'", 3 => " AND g.label LIKE '%NBA Cup%' AND g.sub_label LIKE '%Semifinal%'",
                2 => " AND g.label LIKE '%NBA Cup%' AND g.sub_label LIKE '%Quarterfinal%'",
                _ => $" AND g.season >= '2023-24' AND (g.season_type = '{SeasonTypes.Cup}' OR g.label LIKE '%NBA Cup%')",
            });
        else if (q.SeasonType is { } type) sql.Append(" AND g.season_type = ").Append(Bind(type));
        if (!q.Teams && q.Players.Count > 0) sql.Append(" AND l.player_id IN (").Append(string.Join(", ", q.Players.Select(x => Bind(x.Id)))).Append(')');
        if (q.Team is { } team) sql.Append(" AND l.team_id = ").Append(Bind(team.Id));
        if (q.Opponent is { } opponent) sql.Append(" AND ").Append(Opponent).Append(" = ").Append(Bind(opponent.Id));
        if (q.Home is { } home) sql.Append(" AND ").Append(Home).Append(" = ").Append(Bind(home ? 1 : 0));
        if (q.Rookies && !q.Teams) sql.Append(" AND p.from_year = CAST(substr(g.season, 1, 4) AS INTEGER)");

        if (q.Position is { } position && !q.Teams) sql.Append(" AND ").Append(PivotDb.MainPosition("p")).Append(" = ").Append(Bind(position));
        if (q.OfSeries)
        {
            var games = SeriesGames.Read(db, p.FirstSeason, p.LastSeason).Where(g => (q.Round is null || g.Round == q.Round) && (q.Side is null || g.Side == q.Side)
                && (q.SeriesGame is null || g.Number == q.SeriesGame));
            // What was at stake depends on the side, so those are a team's games.
            if (q.Stakes is not null) games = games.ToList();
            if (q.Stakes is not null) sql.Append(" AND g.game_id IN (SELECT value FROM json_each(").Append(Bind("[" + string.Join(",", games.Select(g => $"\"{g.GameId}\"")) + "]")).Append("))");
            sql.Append(q.Stakes is null ? " AND g.game_id IN (SELECT value FROM json_each(" : " AND g.game_id || ':' || l.team_id IN (SELECT value FROM json_each(")
                .Append(Bind("[" + string.Join(",", (q.Stakes is not { } stakes ? games.Select(g => g.GameId)
                    : games.SelectMany(g => new[] { g.HomeTeamId, g.AwayTeamId }.Where(t => stakes switch
                    {
                        StatStakes.Elimination => g.Eliminates(t), StatStakes.Closeout => g.Clinches(t), _ => g.Eliminates(t) && g.Clinches(t),
                    }).Select(t => $"{g.GameId}:{t.ToString(CultureInfo.InvariantCulture)}"))).Select(id => $"\"{id}\"")) + "]")).Append("))");
            if (q.Stakes is not null) sql.Append(" AND g.season_type = ").Append(Bind(SeasonTypes.Playoffs));
        }
        if (q.FaceOff && !q.Teams)
            sql.Append(" AND EXISTS (SELECT 1 FROM player_game_lines o WHERE o.game_id = l.game_id AND o.team_id <> l.team_id AND o.min IS NOT 0 AND o.player_id IN (")
                .Append(string.Join(", ", q.Players.Select(x => Bind(x.Id)))).Append("))");

        if (p.LastGames is { } n)
        {
            var id = Subject(q);
            var recent = $"SELECT gid, sid FROM (SELECT g.game_id AS gid, {id} AS sid, {(q.Part is null ? "ROW_NUMBER" : "DENSE_RANK")}() OVER (PARTITION BY {id} ORDER BY g.date DESC, g.game_id DESC) AS n{From(q)}{sql}) WHERE n <= {Bind(n)}";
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
                    limits.Add($"{Sql(q, c.Stat)} {(c.Op == StatOp.Under ? "<" : ">")} {Sql(q, than)}");
                    continue;
                }
                var op = c.Op switch { StatOp.AtLeast => ">=", StatOp.Over => ">", StatOp.AtMost => "<=", StatOp.Under => "<", _ => "=" };
                limits.Add($"{(c.Stat == StatNames.Score ? $"ROUND({StatNames.GameSql(c.Stat)}, 1)" : Sql(q, c.Stat))} {op} {Bind(c.Value)}");
            }
        var all = string.Join(" AND ", limits);
        if (match) return new Clause(sql.ToString(), parameters, all.Length > 0 ? $"({all})" : "1");
        if (all.Length > 0) sql.Append(" AND ").Append(all);
        return new Clause(sql.ToString(), parameters);
    }

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
