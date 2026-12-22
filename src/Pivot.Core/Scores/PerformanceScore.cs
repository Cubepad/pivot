using System.Globalization;

namespace Pivot.Core.Scores;

/// <summary>How a score is shown: on the red-to-blue scale, as a 10, or as the very rare 10+.</summary>
public enum ScoreTier { Normal, Ten, Legendary }

/// <summary>
/// Pivot's own rating of one player's game. Every box score number is worth points, using what a possession and a rebound
/// were worth that season. What a typical player would have made in the same minutes is taken off, and the rest is put on a
/// scale where 6 is typical and <see cref="ForTen"/> points above it is a 10. The stored value goes past 10; only the text stops there.
/// The scale was set on every regular season game from 1996-97 to December 2026: about 22 tens a full season, and eight 10+ in all.
/// </summary>
public static class PerformanceScore
{
    /// <summary>Fewer minutes than this say too little for a score.</summary>
    public const int MinMinutes = 10;
    public const double Typical = 6;
    public const double Ten = 10;
    public const double Legendary = 12;

    /// <summary>Points above a typical player, at the average pace since 1996-97, that make a 10.</summary>
    private const double ForTen = 19;
    /// <summary>Below typical the scale is a little steeper: this many points cost one.</summary>
    private const double PerPointBelow = 4;

    private static readonly string[] Stats = ["min", "pts", "oreb", "dreb", "ast", "stl", "blk", "tov", "pf", "fgm", "fga", "fta"];

    /// <summary>
    /// The SQL for one line's score, or NULL under <see cref="MinMinutes"/>. The line is aliased <paramref name="line"/> and its
    /// season's score_seasons row ss.
    /// </summary>
    public static string Sql(string line)
    {
        var value = "(" + string.Join(" + ", Stats.Select(s => $"ss.{s} * {line}.{s}")) + ")";
        return string.Create(CultureInfo.InvariantCulture,
            $"(CASE WHEN {line}.min >= {MinMinutes} THEN MAX(1.0, {Typical} + MIN({value} * {(Ten - Typical) / ForTen}, {value} / {PerPointBelow:0.0})) END)");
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

    /// <summary>What a screen reader says.</summary>
    public static string Spoken(double? score) => score is not { } s || double.IsNaN(s) ? "no performance score"
        : Tier(s) == ScoreTier.Legendary ? "performance score 10 plus, legendary" : $"performance score {Text(s)}";

    /// <summary>The average of the games that have a score; null when none do.</summary>
    public static double? Average(IEnumerable<double?> scores) => scores.Average();
}
