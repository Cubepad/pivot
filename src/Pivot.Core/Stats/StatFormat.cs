using System.Globalization;

namespace Pivot.Core.Stats;

/// <summary>Display text for comparison rows: value formatting, friendly labels and bar lengths.</summary>
public static class StatFormat
{
    public const string Missing = "—";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Explicit labels; internal so tests can check every row key has one.</summary>
    internal static IReadOnlyDictionary<string, string> KnownLabels { get; } = new Dictionary<string, string>
    {
        ["PTS"] = "Points", ["REB"] = "Rebounds", ["AST"] = "Assists", ["STL"] = "Steals", ["BLK"] = "Blocks",
        ["TOV"] = "Turnovers", ["MIN"] = "Minutes", ["FGM"] = "FGM", ["FGA"] = "FGA", ["FG3M"] = "3PM",
        ["FG3A"] = "3PA", ["FTM"] = "FTM", ["FTA"] = "FTA", ["OREB"] = "Off. rebounds", ["DREB"] = "Def. rebounds",
        ["PF"] = "Fouls", ["PLUS_MINUS"] = "+/−", ["FG%"] = "FG%", ["3P%"] = "3P%", ["FT%"] = "FT%",
        ["TS%"] = "TS%", ["rTS%"] = "rTS%", ["EFG%"] = "eFG%", ["USG%"] = "USG%", ["AST/TO"] = "AST/TO",
        ["SCORE"] = "Performance score", ["OFF_RTG"] = "Off. rating", ["DEF_RTG"] = "Def. rating", ["NET_RTG"] = "Net rating",
    };

    /// <summary>
    /// Shooting percentages are fractions shown ×100 ("54.3%"); USG% is already ×100; AST/TO and per-game or
    /// per-36 values have one decimal; totals are integers. rTS% is a signed fraction shown ×100 ("+4.2",
    /// "−1.3" with U+2212). Null is "—".
    /// </summary>
    public static string Format(string key, double? value, StatView view)
    {
        if (value is not { } v) return Missing;
        return key switch
        {
            "SCORE" => Scores.PerformanceScore.AverageText(v),
            "FG%" or "3P%" or "FT%" or "TS%" or "EFG%" => (v * 100).ToString("0.0", Invariant) + "%",
            "rTS%" => Signed(v * 100),
            "USG%" => v.ToString("0.0", Invariant) + "%",
            "AST/TO" or "OFF_RTG" or "DEF_RTG" => v.ToString("0.0", Invariant),
            "NET_RTG" => Signed(v),
            _ when view == StatView.Totals => v.ToString("0", Invariant),
            _ => v.ToString("0.0", Invariant),
        };
    }

    /// <summary>One decimal with a sign; anything that rounds to zero is "0.0".</summary>
    private static string Signed(double v)
    {
        var rounded = Math.Round(v, 1, MidpointRounding.AwayFromZero);
        if (rounded == 0) return "0.0";
        return (rounded > 0 ? "+" : "\u2212") + Math.Abs(rounded).ToString("0.0", Invariant);
    }

    /// <summary>A count from one game, "—" when nobody recorded it.</summary>
    public static string Count(int? value) => value?.ToString(Invariant) ?? Missing;

    /// <summary>A player's minutes in one game, whole: nobody publishes the seconds with them. "—" when they weren't recorded.</summary>
    public static string Minutes(double? value) => value is { } v ? Math.Round(Math.Max(0, v), MidpointRounding.AwayFromZero).ToString("0", Invariant) : Missing;

    /// <summary>", 7 rebounds" for a screen reader; nothing when nobody recorded it.</summary>
    public static string Spoken(int? value, string unit) => value is null ? "" : $", {Count(value)} {unit}";

    public static string Label(string key) => KnownLabels.TryGetValue(key, out var label) ? label : key;

    /// <summary>
    /// Each bar's length as a fraction of the row's largest absolute value. Null, zero and negative values get 0,
    /// and so does every value when the largest is 0.
    /// </summary>
    public static IReadOnlyList<double> BarFractions(IReadOnlyList<double?> values)
    {
        var max = values.Where(v => v.HasValue).Select(v => Math.Abs(v!.Value)).DefaultIfEmpty(0).Max();
        return values.Select(v => v is { } x && x > 0 && max > 0 ? x / max : 0.0).ToList();
    }

    /// <summary>Keys whose values can be negative and mean something: rTS% and plus-minus.</summary>
    public static bool IsSigned(string key) => key is "rTS%" or "PLUS_MINUS";

    /// <summary>
    /// Bar lengths for one row. Signed keys give values in [−1, 1], scaled by the largest absolute value (negative values
    /// point left); every other key uses <see cref="BarFractions(IReadOnlyList{double?})"/>.
    /// </summary>
    public static IReadOnlyList<double> BarFractions(string key, IReadOnlyList<double?> values)
    {
        if (!IsSigned(key)) return BarFractions(values);
        var max = values.Where(v => v.HasValue).Select(v => Math.Abs(v!.Value)).DefaultIfEmpty(0).Max();
        return values.Select(v => v is { } x && max > 0 ? x / max : 0.0).ToList();
    }
}
