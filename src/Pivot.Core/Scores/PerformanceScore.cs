using System.Globalization;

namespace Pivot.Core.Scores;

/// <summary>How a score is shown: on the red-to-blue scale, as a 10, or as the very rare 10+.</summary>
public enum ScoreTier { Normal, Ten, Legendary }

/// <summary>
/// Pivot's own rating of one player's game. Every box score number is worth points, using what a possession was worth that
/// season; plus-minus and the opponent's scoring stand in for the defense a box score misses; what an ordinary player would have given is taken off, and the rest is put on a curve where 6 is ordinary.
/// The curve rises quickly through good games and slowly near the top: the best player of a season averages about 8.7 and
/// a 10 stays rare (about 22 a regular season). The stored value goes past 10; only the text stops there.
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

    // The curve: points above ordinary → score. Straight lines, each flatter than the one before, so the lowest line counts.
    private const double ForEight = 9.7, ForNine = 17.4, ForTen = 30.5, ForLowest = 22;
    /// <summary>Past 10 the scale stretches again, so that 12 (Legendary) falls in the gap above all but seven games since 1996-97.</summary>
    private const double PastTen = 0.064;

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
            (CASE WHEN {line}.min >= {MinMinutes} THEN (SELECT MAX(1.0, MIN({Typical} + v * {(Typical - 1) / ForLowest}, {Typical} + v * {(8 - Typical) / ForEight},
            8 + (v - {ForEight}) * {1 / (ForNine - ForEight)}, 9 + (v - {ForNine}) * {1 / (ForTen - ForNine)}) + MAX(0.0, v - {ForTen}) * {PastTen}) FROM (SELECT {value} AS v)) END)
            """);
    }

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

    /// <summary>The average of the games that have a score; null when none do.</summary>
    public static double? Average(IEnumerable<double?> scores) => scores.Average();
}
