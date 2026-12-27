using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.Scores;

/// <summary>How a score is shown: on the red-to-blue scale, as a 10, or as the very rare 10+.</summary>
public enum ScoreTier { Normal, Ten, Legendary }

/// <summary>How much a badge makes of a score as it comes in: more from each whole number to the next.</summary>
public enum ScoreStep { Plain, Seven, Eight, Nine, Ten, Legendary }

/// <summary>
/// A rating of one player's game, made to agree with Sofascore's. They don't publish their formula; this is what explains 9,700
/// of their ratings of 432 players, from the end of 2025-26 and the start of 2026-27: 0.05 apart on average, of which about half
/// is only their rounding, also for players and games it wasn't set on.
/// Everyone starts at 6 and each thing the box score counts moves it. What a player did is stretched to the end of their band of
/// minutes (see <see cref="Band"/>), so the same line in less time is worth more. It is worth less in a game where everybody
/// did a lot. Big nights, like 40 points or 12 assists, get a little on top, very bad shooting costs more, and what falls
/// under 6 falls two and a half times as fast. When things happened doesn't show in their ratings.
/// The stored value goes past 10; the text and the averages stop there.
/// </summary>
public static class PerformanceScore
{
    /// <summary>Fewer minutes than this say too little for a score.</summary>
    public const int MinMinutes = 10;
    public const double Ten = 10;
    public const double Legendary = 12;
    /// <summary>The lowest score there is.</summary>
    public const double Lowest = 3;

    private const double Start = 6;
    private const double Two = 0.158, Three = 0.259, FreeThrow = 0.072, MissedTwo = -0.0718, MissedThree = -0.0735, MissedFreeThrow = -0.072,
        OffensiveRebound = 0.05, DefensiveRebound = 0.0355, Assist = 0.11, Steal = 0.0862, Block = 0.0855, Turnover = -0.0973,
        Foul = -0.037, SixthFoul = -0.365;
    // How the team did with the player, and without them.
    private const double PlusMinus = 0.0098, PlusMinusLimit = 16.5, Without = -0.0052, WithoutLimit = 19;
    // A game counts in full up to a normal amount of good things done by everyone, less the bad ones, and for 80% at the least.
    private const double NormalGame = 200, LeastPart = 0.8;
    private const double BelowStart = 2.5;
    /// <summary>The sum that is Legendary: about eight games since 1996-97. Past 10 the scores are stretched to put it at 12.</summary>
    private const double ForLegendary = 11.34;
    private const double PastTen = (Legendary - Ten) / (ForLegendary - Ten);

    /// <summary>The scores of a finished game, by player. Nobody has one under <see cref="MinMinutes"/> or without a whole box score.</summary>
    /// <param name="lines">Both teams' players.</param>
    public static IReadOnlyDictionary<int, double> Of(IReadOnlyCollection<PlayerGameLine> lines) => Scores(
        lines, l => l.Min >= MinMinutes && l is { Fga: not null, Fta: not null, Oreb: not null, Dreb: not null, Ast: not null, Stl: not null, Blk: not null, Tov: not null, Pf: not null }, 48, 1);

    /// <summary>A player in a game that is on needs this many minutes, and later as large a part of <see cref="MinMinutes"/> as the game is old.</summary>
    public const int MinMinutesSoFar = 4;
    // Up to the first nothing is carried on to the end of the game, from the second everything.
    private const double EarlyPart = 1 / 3.0, LatePart = 0.7;

    /// <summary>
    /// The scores of a game that is on, by player, going by Sofascore's live ratings: early on <see cref="Of"/> over what they did
    /// so far, and from late in the third quarter what it gives if everybody goes on like that. In between it moves from one to
    /// the other. The same as the finished game's once it is over.
    /// </summary>
    /// <param name="lines">Both teams' players.</param>
    /// <param name="minutes">How long the game has gone on.</param>
    public static IReadOnlyDictionary<int, double> SoFar(IReadOnlyCollection<PlayerGameLine> lines, double minutes)
    {
        if (minutes <= 0) return new Dictionary<int, double>();
        var part = Math.Min(1, minutes / 48);
        var least = part < 1 ? Math.Max(MinMinutesSoFar, MinMinutes * part) : MinMinutes;
        var carriedOn = Math.Clamp((part - EarlyPart) / (LatePart - EarlyPart), 0, 1);
        return Scores(lines, l => l.Min >= least, 48 * part, 1 / (1 + carriedOn * (1 / part - 1)));
    }

    /// <param name="part">The part of a game the lines are taken for: 1 as they are, less to carry them on.</param>
    private static Dictionary<int, double> Scores(IReadOnlyCollection<PlayerGameLine> lines, Func<PlayerGameLine, bool> has, double gameMinutes, double part)
    {
        var scores = new Dictionary<int, double>();
        var done = lines.Sum(l => l.Pts - (N(l.Fga) - l.Fgm) - (N(l.Fta) - l.Ftm) + N(l.Oreb) + N(l.Dreb) + N(l.Ast) + N(l.Stl) + N(l.Blk) - N(l.Tov) - N(l.Pf));
        var game = Math.Clamp(NormalGame / Math.Max(1, done / part), LeastPart, 1);
        var teams = lines.GroupBy(l => l.TeamId).ToList();
        foreach (var team in teams)
        {
            var margin = teams.Count == 2 ? team.Sum(l => l.Pts) - teams.Single(t => t.Key != team.Key).Sum(l => l.Pts) : 0;
            var most = team.Max(Minutes);
            foreach (var l in team)
            {
                if (!has(l)) continue;
                // Before 1996-97 nobody kept plus-minus: the player's part of the margin by minutes stands in for it.
                var with = l.PlusMinus ?? margin * l.Min!.Value / gameMinutes;
                var v = Start + (Line(l) / part + PlusMinus * Math.Clamp(with / part, -PlusMinusLimit, PlusMinusLimit)) * Stretch(l, most, part) * game
                    + Without * Math.Clamp((margin - with) / part, -WithoutLimit, WithoutLimit) + Extra(l);
                scores[l.PlayerId] = v < Start ? Math.Max(Lowest, Start - (Start - v) * BelowStart) : v <= Ten ? v : Ten + (v - Ten) * PastTen;
            }
        }
        return scores;
    }

    private static double Line(PlayerGameLine l)
    {
        int threes = N(l.Fg3m), missedThrees = N(l.Fg3a) - threes;
        return Two * (l.Fgm - threes) + Three * threes + FreeThrow * l.Ftm + MissedTwo * (N(l.Fga) - l.Fgm - missedThrees) + MissedThree * missedThrees
            + MissedFreeThrow * (N(l.Fta) - l.Ftm) + OffensiveRebound * N(l.Oreb) + DefensiveRebound * N(l.Dreb) + Assist * N(l.Ast)
            + Steal * N(l.Stl) + Block * N(l.Blk) + Turnover * N(l.Tov) + Foul * N(l.Pf) + (N(l.Pf) >= 6 ? SixthFoul : 0);
    }

    // The nights that get something on top, or lose it, however long the player played.
    private static double Extra(PlayerGameLine l)
    {
        int threes = N(l.Fg3m), triedThrees = N(l.Fg3a), tried = N(l.Fga);
        return (l.Pts >= 40 ? 0.19 : 0) + (N(l.Ast) >= 12 ? 0.22 : 0) + (N(l.Oreb) + N(l.Dreb) >= 18 ? 0.11 : 0) + (N(l.Stl) >= 5 ? 0.14 : 0)
            + (N(l.Blk) >= 5 ? 0.16 : 0) + (N(l.Oreb) >= 7 ? 0.14 : 0) + (N(l.Tov) >= 7 ? -0.145 : 0)
            + (triedThrees >= 7 && threes * 5 <= triedThrees ? -0.217 : 0) + (triedThrees >= 8 && threes * 4 >= triedThrees * 3 ? 0.235 : 0)
            + (tried >= 15 && l.Fgm < 0.22 * tried ? -0.204 : 0) + (tried >= 15 && l.Fgm * 4 >= tried * 3 ? 0.2 : 0);
    }

    private static int N(int? stat) => stat ?? 0;

    private static double Minutes(PlayerGameLine l) => l.Seconds / 60.0 ?? l.Min ?? 0;

    /// <summary>How much a player's line is stretched for their minutes.</summary>
    /// <param name="most">The minutes of whoever on the team played the most.</param>
    private static double Stretch(PlayerGameLine l, double most, double part)
    {
        var min = Minutes(l) / part;
        most /= part;
        if (l.Seconds is not null) return Band(min, most) / min;
        // Whole minutes can be from half a minute less to half a minute more, which matters on the edge of a band.
        var off = 0.25 / part;
        return (Band(min - off, most - off) + Band(min - off, most + off) + Band(min + off, most - off) + Band(min + off, most + off)) / 4 / min;
    }

    /// <summary>
    /// Where a band of minutes ends: at 10, 16, 24 and 36, and for the longest at what the busiest on the team played. In a team
    /// where nobody reached 36 it is 30 in place of 36.
    /// </summary>
    private static double Band(double min, double most) => min switch
    {
        < 10 => 10,
        < 16 => 16,
        < 24 => 24,
        _ when most >= 36 => min < 36 ? 36 : Math.Max(min, most),
        < 30 => Math.Clamp(most, min, 30),
        _ => Math.Max(min, most),
    };

    /// <summary>The SQL for the average of the lines' stored scores. A game counts for 10 at most, the most it shows.</summary>
    public static string AverageSql(string line) => $"AVG(MIN({Ten.ToString("0.0", CultureInfo.InvariantCulture)}, {line}.score))";

    /// <summary>The value as people see it: one decimal. Tiers and limits go by this, so the text and the colour always agree.</summary>
    public static double Rounded(double score) => Math.Round(score, 1, MidpointRounding.AwayFromZero);

    public static ScoreTier Tier(double score) =>
        Rounded(score) >= Legendary ? ScoreTier.Legendary : Rounded(score) >= Ten ? ScoreTier.Ten : ScoreTier.Normal;

    /// <summary>It goes by the number as it is shown. An average is no 10, whatever it is.</summary>
    public static ScoreStep Step(double score, bool average = false)
    {
        if (!average && Tier(score) is var tier && tier != ScoreTier.Normal) return tier == ScoreTier.Ten ? ScoreStep.Ten : ScoreStep.Legendary;
        return Math.Round(score, average ? 2 : 1, MidpointRounding.AwayFromZero) switch
        {
            >= 9 => ScoreStep.Nine,
            >= 8 => ScoreStep.Eight,
            >= 7 => ScoreStep.Seven,
            _ => ScoreStep.Plain,
        };
    }

    /// <summary>"7.4", "10", "10+", or "–" without a score.</summary>
    public static string Text(double? score) => score is not { } s || double.IsNaN(s) ? "–" : Tier(s) switch
    {
        ScoreTier.Legendary => "10+",
        ScoreTier.Ten => "10",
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
