using System.Text.RegularExpressions;

namespace Pivot.Core.StatSearch;

/// <summary>
/// Reads "in the 4th quarter", "in a half" or "overtime". What is left of the question then reads like one about games: a
/// single quarter is "a game", and "the 4th quarter" of all games needs no word.
/// </summary>
internal static class StatParts
{
    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const string Lead = @"(?:\b(?:in|during|over|of|for|from|by|on) )?(?:\b(?<lead>the|his|her|their|an?|any|one|each|every|single|per)\b )*";
    // Not the first half of a season, a month or 2015.
    private const string OfTime = @"(?! (?:of (?:the |this |last |a |his |their |each |every )*(?:season|year|\d{4}|series|month|decade|century|career|playoffs|jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)|century|season\b))";

    // "Half of his points".
    private const string Share = @"(?! of (?:his|her|their|its|all (?!time))\b)";

    private static readonly Regex Quarter = R($@"{Lead}\b(?:(?<n>1st|first|opening|2nd|second|3rd|third|4th|fourth|final|last)[- ](?:quarter|qtr|period)|q ?(?<n>[1-4])|(?<n>[1-4])q)(?<many>s)?\b{OfTime}");
    private static readonly Regex Half = R($@"{Lead}\b(?:(?<n>1st|first|opening|2nd|second|final|last)[- ](?:half|(?<many>halves))|h(?<n>[12])|(?<n>[12])h)\b{OfTime}");
    // "Overtime games" are whole games that went on longer.
    private static readonly Regex Overtime = R($@"{Lead}\b(?:over[- ]?time|ot)(?<many>s)?\b(?: periods?)?(?![- ](?:games?|wins?|won|loss(?:es)?|lost|victor(?:y|ies)|thrillers?)\b)");
    private static readonly Regex AnyQuarter = R($@"{Lead}\b(?:quarter|qtr)(?<many>s)?\b{Share}{OfTime}");
    private static readonly Regex AnyHalf = R($@"(?:\b(?:in|during|over|for) )?(?:(?:\b(?<lead>an?|any|one|each|every|single|per)\b )+half|(?<=\b(?:points?|pts?|rebounds?|assists?|threes?|steals?|blocks?|best|scoring) )half|\b(?<many>halves))\b(?! an?\b){Share}{OfTime}");

    /// <summary>Takes the first part named out of the text. Another one stays in it, for the question to be only half understood.</summary>
    public static StatPart? Take(ref string text)
    {
        foreach (var (pattern, open) in new[] { (Quarter, false), (Half, false), (Overtime, false), (AnyQuarter, true), (AnyHalf, true) })
        {
            if (pattern.Match(text) is not { Success: true } m) continue;
            var lead = m.Groups["lead"].Captures.Select(c => c.Value).ToHashSet();
            var words = lead.Contains("per") ? " per game "
                : m.Groups["many"].Success ? " games "
                : open || lead.Overlaps(["a", "an", "any", "one", "single"]) ? " game " : " ";
            text = Regex.Replace(text[..m.Index] + words + text[(m.Index + m.Length)..], @"\s+", " ").Trim();
            if (pattern == AnyQuarter) return StatPart.AnyQuarter;
            if (pattern == AnyHalf) return StatPart.AnyHalf;
            if (pattern == Overtime) return StatPart.Overtime;
            var number = m.Groups["n"].Value switch { "1st" or "first" or "opening" or "1" => 1, "2nd" or "second" or "2" => 2, "3rd" or "third" or "3" => 3, "final" or "last" => 0, _ => 4 };
            return pattern == Half ? number == 1 ? StatPart.FirstHalf : StatPart.SecondHalf : number == 0 ? StatPart.FourthQuarter : (StatPart)number;
        }
        return null;
    }
}
