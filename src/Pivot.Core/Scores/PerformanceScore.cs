using System.Globalization;

namespace Pivot.Core.Scores;

/// <summary>How a score is shown: on the red-to-blue scale, as a 10, or as the very rare 10+.</summary>
public enum ScoreTier { Normal, Ten, Legendary }

/// <summary>
/// Pivot's own rating of one player's game. Every box score number is worth points, using what a possession was worth that
/// season; plus-minus and the opponent's scoring stand in for the defense a box score misses; what an ordinary player would have given is taken off, and the rest is put on a curve where 6 is ordinary.
/// The curve rises quickly through good games and slowly from 8 on: the best player of a season averages about 8.4 and
/// a 10 stays rare (about 22 a regular season). The stored value goes past 10; the text and the averages stop there.
/// Set on every game from 1996-97 to December 2026, and checked against each season's MVP.
/// </summary>
public static class PerformanceScore
{
    /// <summary>Fewer minutes than this say too little for a score.</summary>
    public const int MinMinutes = 10;
    public const double Typical = 6;
    public const double Ten = 10;
    public const double Legendary = 12;

    /// <summary>
    /// What is expected of a player: mostly the same whoever plays (18 minutes' worth), plus a quarter of the minutes played. So a
    /// star isn't marked down for carrying a team through 38 minutes. The min weight holds that quarter; this is 18 / 0.25.
    /// </summary>
    internal const double ExpectedMinutes = 72;

    // The curve: points above ordinary → score, in straight lines through these. 7.5 is a good game, 8 a really good one and 9
    // an extremely good one (about 145 a season), so the way from 8 to 9 is long.
    private const double ForEight = 9.5, ForNine = 24, ForTen = 30.2, ForLowest = 22;
    /// <summary>What a point is worth past 10, so that 12 (Legendary) falls in the gap above all but seven games since 1996-97.</summary>
    private const double PastTen = 0.1373;

    /// <summary>A plus-minus past this counts no further: one game's is partly luck and garbage time.</summary>
    internal const int MostPlusMinus = 12;

    private static readonly string[] Stats = ["pts", "oreb", "dreb", "ast", "stl", "blk", "tov", "pf", "fgm", "fga", "fta"];

    /// <summary>
    /// The SQL for one line's score, or NULL under <see cref="MinMinutes"/>. The line is aliased <paramref name="line"/> and its
    /// season's score_seasons row ss.
    /// </summary>
    public static string Sql(string line)
    {
        var value = $"ss.min * ({line}.min + {ExpectedMinutes}) + " + string.Join(" + ", Stats.Select(s => $"ss.{s} * {line}.{s}"))
            + $" + ss.pm * MAX(-{MostPlusMinus}, MIN({MostPlusMinus}, {line}.plus_minus))"
            + $" + {line}.min * COALESCE((SELECT ss.opp_poss * (opp.fga + 0.44 * opp.fta - opp.oreb + opp.tov) + ss.opp_pts * opp.pts"
            + $" FROM team_game_lines opp WHERE opp.game_id = {line}.game_id AND opp.team_id <> {line}.team_id), 0)";
        // The inner SELECT names the value, so the long sum is worked out once.
        return string.Create(CultureInfo.InvariantCulture, $"""
            (CASE WHEN {line}.min >= {MinMinutes} THEN (SELECT CASE
            WHEN v <= 0 THEN MAX(1.0, {Typical} + v * {(Typical - 1) / ForLowest})
            WHEN v <= {ForEight} THEN {Typical} + v * {(8 - Typical) / ForEight}
            WHEN v <= {ForNine} THEN 8 + (v - {ForEight}) * {1 / (ForNine - ForEight)}
            WHEN v <= {ForTen} THEN 9 + (v - {ForNine}) * {1 / (ForTen - ForNine)}
            ELSE {Ten} + (v - {ForTen}) * {PastTen} END FROM (SELECT {value} AS v)) END)
            """);
    }

    /// <summary>The SQL for the average of the lines' scores. A game counts for 10 at most, the most it shows.</summary>
    public static string AverageSql(string line) => $"AVG(MIN({Ten.ToString("0.0", CultureInfo.InvariantCulture)}, {Sql(line)}))";

    /// <summary>The value as people see it: one decimal. Tiers and limits go by this, so the text and the colour always agree.</summary>
    public static double Rounded(double score) => Math.Round(score, 1, MidpointRounding.AwayFromZero);

    public static ScoreTier Tier(double score) =>
        Rounded(score) >= Legendary ? ScoreTier.Legendary : Rounded(score) >= Ten ? ScoreTier.Ten : ScoreTier.Normal;

    /// <summary>"7.4", "10.0", "10+", or "–" without a score.</summary>
    public static string Text(double? score) => score is not { } s || double.IsNaN(s) ? "–" : Tier(s) switch
    {
        ScoreTier.Legendary => "10+",
        ScoreTier.Ten => "10.0",
        _ => Rounded(s).ToString("0.0", CultureInfo.InvariantCulture),
    };

    /// <summary>An average over games, with two decimals: "8.05". It has no 10+, which is for single games.</summary>
    public static string AverageText(double? score) => score is not { } s || double.IsNaN(s) ? "–"
        : Math.Min(Ten, Math.Round(s, 2, MidpointRounding.AwayFromZero)).ToString("0.00", CultureInfo.InvariantCulture);

    public static string SpokenAverage(double? score) => score is not { } s || double.IsNaN(s) ? "no performance score"
        : $"average performance score {AverageText(s)}";

    /// <summary>What a screen reader says.</summary>
    public static string Spoken(double? score) => score is not { } s || double.IsNaN(s) ? "no performance score"
        : Tier(s) == ScoreTier.Legendary ? "performance score 10 plus, legendary" : $"performance score {Text(s)}";

    /// <summary>The average of the games that have a score, each counting for 10 at most; null when none do.</summary>
    public static double? Average(IEnumerable<double?> scores) => scores.Average(s => s is { } v ? Math.Min(Ten, v) : s);
}
