using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.Teams;

/// <summary>Navigation parameter for a team page. A null season means the team's latest season.</summary>
public record TeamRef(int TeamId, string? Season);

/// <summary>Navigation parameter for a team vs team comparison.</summary>
public record TeamPair(int TeamA, int TeamB, string Season);

/// <summary>Display text for the team stats shared by the team page and the team compare.</summary>
internal static class TeamStatText
{
    public const string Missing = "—";

    /// <summary>The rows in display order: TeamStats key, label, lower-is-better.</summary>
    public static readonly (string Key, string Label, bool LowerIsBetter)[] Rows =
    [
        ("pts", "Points", false), ("opp_pts", "Opp points", true), ("reb", "Rebounds", false), ("ast", "Assists", false),
        ("tov", "Turnovers", true), ("fg_pct", "FG%", false), ("fg3_pct", "3P%", false), ("ft_pct", "FT%", false),
        ("efg_pct", "eFG%", false), ("ortg", "Off rating", false), ("drtg", "Def rating", true), ("net", "Net rating", false),
        ("pace", "Pace", false),
    ];

    public static string Format(string key, double? value)
    {
        if (value is not { } v) return Missing;
        return key switch
        {
            "fg_pct" or "fg3_pct" or "ft_pct" or "efg_pct" => Percent(v),
            "net" => Signed(v),
            _ => v.ToString("0.0", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The value rounded exactly as <see cref="Format"/> shows it.</summary>
    public static double Display(string key, double v) =>
        double.Parse(Format(key, v).Replace("%", "").Replace("+", "").Replace("\u2212", "-"), CultureInfo.InvariantCulture);

    public static string Percent(double fraction) => (fraction * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>One decimal with a sign: "+4.2", "−1.3" (U+2212), "0.0".</summary>
    public static string Signed(double v)
    {
        var r = Math.Round(v, 1, MidpointRounding.AwayFromZero);
        return r > 0 ? "+" + r.ToString("0.0", CultureInfo.InvariantCulture)
            : r < 0 ? "\u2212" + (-r).ToString("0.0", CultureInfo.InvariantCulture)
            : "0.0";
    }

    public static string Ordinal(int n)
    {
        var suffix = (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n + suffix;
    }

    public static string Title(TeamSeason? t, int teamId) => t == null ? $"Team {teamId}" : TeamNames.Display(t);

    /// <summary>"East" or "West" from the standings' conference text ("Central" for 1949-50's third division), else null.</summary>
    public static string? Conference(string text) =>
        text.StartsWith("E", StringComparison.OrdinalIgnoreCase) ? "East"
        : text.StartsWith("W", StringComparison.OrdinalIgnoreCase) ? "West" : text == "Central" ? text : null;
}
