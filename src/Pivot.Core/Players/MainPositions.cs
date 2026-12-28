using Pivot.Core.Data;
using Pivot.Core.Live;

namespace Pivot.Core.Players;

/// <summary>A career's rebounds, assists and blocks per 36 minutes; null where nobody counted them.</summary>
public readonly record struct PositionRates(double? Reb, double? Ast, double? Blk);

/// <summary>
/// The one position a player mostly plays. NBA.com lists many at two, not always the main one first: Scottie Barnes and Magic Johnson are both
/// "F-G". ESPN has one for whoever plays this season. Where neither settles it, the career does.
/// </summary>
public static class MainPositions
{
    /// <summary>Rebounds and twice the blocks, per 36 minutes, from which a forward-center is a center.</summary>
    private const double Big = 12;
    /// <summary>Assists for each rebound from which a forward-guard is a guard.</summary>
    private const double Playmaker = 0.85;
    /// <summary>Assists for each rebound up to which a guard-forward is a forward.</summary>
    private const double Wing = 1 / 3.0;

    /// <param name="listed">NBA.com's: "G", "F-C".</param>
    /// <param name="espn">"G", "F" or "C"; null when ESPN doesn't have the player.</param>
    /// <returns>"G", "F" or "C"; "" when nobody says.</returns>
    public static string Of(string listed, string? espn, PositionRates rates)
    {
        var letters = listed.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l is "G" or "F" or "C").ToList();
        var first = letters.FirstOrDefault() ?? "";
        // ESPN has Victor Wembanyama and Daniel Gafford at forward, whom NBA.com lists at center too.
        if (letters.Contains("F") && letters.Contains("C") && (espn ?? first) == "F") return rates.Reb + 2 * rates.Blk >= Big ? "C" : "F";
        if (espn is not null) return espn;
        if (letters.Count < 2 || rates is not { Reb: > 0 and var reb, Ast: { } ast }) return first;
        return (letters[0], letters[1]) switch
        {
            ("F", "G") => ast / reb >= Playmaker ? "G" : "F",
            ("G", "F") => ast / reb <= Wing ? "F" : "G",
            _ => first,
        };
    }

    /// <summary>The players whose main position is new or another than the stored one. Whoever ESPN doesn't have keeps theirs.</summary>
    /// <param name="espn">By <see cref="EspnSummary.NameKey"/>; empty when ESPN wasn't asked or didn't answer.</param>
    public static IReadOnlyList<(int PlayerId, string Position)> Changes(PivotDb db, IReadOnlyDictionary<string, string> espn, int startYear)
    {
        var players = db.GetListedPositions();
        // A name says who it is only among those who play now: ESPN's Gary Payton is the son.
        var now = players.Where(p => p.ToYear >= startYear - 1).GroupBy(p => EspnSummary.NameKey(p.Name)).Where(g => g.Count() == 1)
            .Where(g => espn.ContainsKey(g.Key)).ToDictionary(g => g.First().PlayerId, g => espn[g.Key]);
        var asked = players.Where(p => now.ContainsKey(p.PlayerId) || p.Main.Length == 0 && p.Listed.Length > 0).ToList();
        var rates = db.GetPositionRates(asked.Where(p => p.Listed.Contains('-')).Select(p => p.PlayerId));
        return asked.Select(p => (p.PlayerId, p.Main, Position: Of(p.Listed, now.GetValueOrDefault(p.PlayerId), rates.GetValueOrDefault(p.PlayerId))))
            .Where(p => p.Position.Length > 0 && p.Position != p.Main).Select(p => (p.PlayerId, p.Position)).ToList();
    }
}
