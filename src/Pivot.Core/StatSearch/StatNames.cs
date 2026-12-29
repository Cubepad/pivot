using System.Globalization;
using Pivot.Core.Scores;

namespace Pivot.Core.StatSearch;

/// <summary>The stats a question can use: SQL for one game, a value over several games, and display text.</summary>
public static class StatNames
{
    public const string Doubles = "DOUBLES";
    public const string OppPts = "OPP_PTS";
    public const string Games = "GAMES";
    /// <summary>Sorts games by when they were played. Not a stat, so it has no column.</summary>
    public const string Date = "DATE";
    /// <summary>The performance score; players only, kept with each line from 1983-84 on.</summary>
    public const string Score = "SCORE";

    /// <summary>NBA.com's figures of a whole season; see <see cref="StatFeeds"/>. Usage is a fraction here, like every percentage.</summary>
    public const string Usage = "USG%", OffRating = "OFF_RTG", DefRating = "DEF_RTG", NetRating = "NET_RTG";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, string> Columns = new()
    {
        ["PTS"] = "pts", ["REB"] = "reb", ["OREB"] = "oreb", ["DREB"] = "dreb", ["AST"] = "ast", ["STL"] = "stl", ["BLK"] = "blk",
        ["TOV"] = "tov", ["PF"] = "pf", ["FGM"] = "fgm", ["FGA"] = "fga", ["FG3M"] = "fg3m", ["FG3A"] = "fg3a", ["FTM"] = "ftm",
        ["FTA"] = "fta", ["PLUS_MINUS"] = "plus_minus", ["MIN"] = "min",
    };

    /// <summary>The counting stats in the order the runner reads them.</summary>
    public static IReadOnlyList<string> Counting { get; } =
        ["MIN", "PTS", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "PLUS_MINUS"];

    private static readonly Dictionary<string, (string Plural, string Short)> Text = new()
    {
        ["MIN"] = ("minutes", "MIN"), ["PTS"] = ("points", "PTS"), ["REB"] = ("rebounds", "REB"),
        ["OREB"] = ("offensive rebounds", "OREB"), ["DREB"] = ("defensive rebounds", "DREB"), ["AST"] = ("assists", "AST"),
        ["STL"] = ("steals", "STL"), ["BLK"] = ("blocks", "BLK"), ["TOV"] = ("turnovers", "TOV"), ["PF"] = ("fouls", "PF"),
        ["FGM"] = ("field goals made", "FGM"), ["FGA"] = ("field goal attempts", "FGA"), ["FG3M"] = ("threes made", "3PM"),
        ["FG3A"] = ("three-point attempts", "3PA"), ["FTM"] = ("free throws made", "FTM"), ["FTA"] = ("free throw attempts", "FTA"),
        ["PLUS_MINUS"] = ("plus-minus", "+/−"), ["FG%"] = ("field goal shooting", "FG%"), ["3P%"] = ("three-point shooting", "3P%"),
        ["FT%"] = ("free throw shooting", "FT%"), ["TS%"] = ("true shooting", "TS%"), ["EFG%"] = ("effective shooting", "eFG%"),
        ["AST/TO"] = ("assists per turnover", "AST/TO"), [Doubles] = ("double-figure categories", "10+"),
        [OppPts] = ("points allowed", "OPP"), [Games] = ("games", "GAMES"),
        [Score] = ("performance score", "SCORE"),
        [Usage] = ("usage", "USG%"), [OffRating] = ("offensive rating", "OFF"), [DefRating] = ("defensive rating", "DEF"), [NetRating] = ("net rating", "NET"),
    };

    /// <summary>The stats box scores have.</summary>
    public static IEnumerable<string> All => Text.Keys.Where(s => !IsRating(s));

    /// <summary>Usage or a rating, which only a whole season has.</summary>
    public static bool IsRating(string stat) => stat is Usage or OffRating or DefRating or NetRating;

    public static bool IsKnown(string stat) => Text.ContainsKey(stat);

    public static bool IsPercent(string stat) => stat.EndsWith('%');

    /// <summary>A rate, for which adding games up makes no sense.</summary>
    public static bool IsRate(string stat) => IsPercent(stat) || stat is "AST/TO" or Score || IsRating(stat);

    public static string Plural(string stat) => Text[stat].Plural;

    public static string Short(string stat) => Text[stat].Short;

    /// <summary>The column of the game line table, for the counting stats only.</summary>
    public static string Column(string stat) => Columns[stat];

    /// <summary>
    /// The SQL for one game line, aliased l, with its game aliased g. A rate without attempts is NULL (SQLite divides by
    /// zero to NULL), so it never meets a condition.
    /// </summary>
    public static string AverageSql(string stat) => stat == Score ? PerformanceScore.AverageSql("l") : $"AVG({GameSql(stat)})";

    public static string GameSql(string stat) => stat switch
    {
        "FG%" => "l.fgm * 1.0 / l.fga",
        "3P%" => "l.fg3m * 1.0 / l.fg3a",
        "FT%" => "l.ftm * 1.0 / l.fta",
        "TS%" => "l.pts / (2.0 * (l.fga + 0.44 * l.fta))",
        "EFG%" => "(l.fgm + 0.5 * COALESCE(l.fg3m, 0)) / l.fga",
        "AST/TO" => "l.ast * 1.0 / l.tov",
        Doubles => "((l.pts >= 10) + COALESCE(l.reb >= 10, 0) + COALESCE(l.ast >= 10, 0) + COALESCE(l.stl >= 10, 0) + COALESCE(l.blk >= 10, 0))",
        OppPts => "(CASE WHEN g.home_team_id = l.team_id THEN g.away_pts ELSE g.home_pts END)",
        Score => "l.score",
        _ => "l." + Columns[stat],
    };

    /// <summary>What a rate over several games divides, for one of them: a try at true shooting is worth two points. Null for a stat that isn't a rate.</summary>
    internal static (string Tries, string Makes)? PartsSql(string stat) => stat switch
    {
        "FG%" => ("l.fga", "l.fgm"), "3P%" => ("l.fg3a", "l.fg3m"), "FT%" => ("l.fta", "l.ftm"),
        "TS%" => ("(l.fga + 0.44 * l.fta)", "l.pts / 2.0"), "EFG%" => ("l.fga", "(l.fgm + 0.5 * COALESCE(l.fg3m, 0))"),
        "AST/TO" => ("l.tov", "l.ast"), _ => null,
    };

    /// <summary>The start year of the first season with the stat.</summary>
    public static int FirstYear(string stat) => stat switch
    {
        "PLUS_MINUS" or Usage or OffRating or DefRating or NetRating => Seasons.PlayByPlayStartYear, Score => Seasons.BoxScoreStartYear,
        "FG3M" or "FG3A" or "3P%" => 1979, "TOV" or "AST/TO" => 1977, "STL" or "BLK" or "OREB" or "DREB" => 1973,
        "MIN" => 1951, "REB" => 1950, _ => Seasons.FirstStartYear,
    };

    /// <summary>"30", "70%", "7.5".</summary>
    public static string Number(string stat, double value) =>
        IsPercent(stat) ? (value * 100).ToString("0.#", Invariant) + "%" : value.ToString("0.##", Invariant);

    /// <summary>A table cell: whole numbers for a game or totals, one decimal for averages and rates, "—" for nothing.</summary>
    public static string Cell(string stat, double? value, StatShow show)
    {
        if (value is not { } v) return "—";
        if (IsPercent(stat)) return (v * 100).ToString("0.0", Invariant) + "%";
        if (stat == "AST/TO") return v.ToString("0.0", Invariant);
        if (stat == Score) return show == StatShow.Games ? PerformanceScore.Text(v) : PerformanceScore.AverageText(v);
        if (stat == Games) return v.ToString("0", Invariant);
        if (stat is OffRating or DefRating) return v.ToString("0.0", Invariant);
        if (stat == NetRating) show = StatShow.Averages;
        var text = show is StatShow.Averages or StatShow.Streaks ? v.ToString("0.0", Invariant) : v.ToString("0", Invariant);
        if (stat is not ("PLUS_MINUS" or NetRating)) return text;
        if (text is "0" or "0.0" or "-0" or "-0.0") return text.TrimStart('-');
        return v > 0 ? "+" + text : text.Replace('-', '\u2212');
    }

    /// <summary>"Over 30 points", "At least 70% true shooting", "Triple-double".</summary>
    public static string Describe(StatCondition c)
    {
        if (c.Than is { } than) return $"{(c.Op == StatOp.Under ? "Fewer" : "More")} {Plural(c.Stat)} than {Plural(than)}";
        if (c is { Stat: Doubles, Op: StatOp.AtLeast, Value: 2 or 3 })
            return c.Value == 3 ? "Triple-double" : "Double-double";
        if (c is { Stat: Score, Op: StatOp.AtLeast, Value: PerformanceScore.Legendary }) return "Legendary performances (10+)";
        var words = c.Op switch
        {
            StatOp.AtLeast => "At least", StatOp.Over => "Over", StatOp.AtMost => "At most", StatOp.Under => "Under", _ => "Exactly",
        };
        if (c.Op == StatOp.Exactly && c.Value == 0) return "No " + Plural(c.Stat);
        return $"{words} {Number(c.Stat, c.Value).Replace('-', '\u2212')} {Plural(c.Stat)}";
    }
}
