using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.Scores;

/// <summary>How a score is shown: on the red-to-blue scale, as a 10, or as the very rare 10+.</summary>
public enum ScoreTier { Normal, Ten, Legendary }

/// <summary>
/// Pivot's own rating of one player's game. Every box score number is worth points, using what a possession was worth that
/// season; plus-minus and the opponent's scoring stand in for the defense a box score misses; what an ordinary player would have given is taken off.
/// Finishing far ahead of every teammate adds to it, most of all in a win, and the result is put on a curve where 6.8 is ordinary.
/// The curve rises quickly through good games and slowly after: the best player of a season averages about 8.6 and
/// a 10 stays rare (about 22 a regular season). The stored value goes past 10; the text and the averages stop there.
/// Set on every game from 1996-97 to December 2026, checked against each season's MVP and, for how ordinary and poor games
/// score, against 398 of Sofascore's public ratings (0.25 apart on average).
/// </summary>
public static class PerformanceScore
{
    /// <summary>Fewer minutes than this say too little for a score.</summary>
    public const int MinMinutes = 10;
    public const double Typical = 6.8;
    public const double Ten = 10;
    public const double Legendary = 12;

    /// <summary>
    /// What is expected of a player: mostly the same whoever plays (18 minutes' worth), plus a quarter of the minutes played. So a
    /// star isn't marked down for carrying a team through 38 minutes. The min weight holds that quarter; this is 18 / 0.25.
    /// </summary>
    internal const double ExpectedMinutes = 72;

    // The curve: points above ordinary → score, in straight lines through these. It climbs fast through good games (7.5)
    // to really good ones (8), then slowly: 9 is an extremely good game (about 200 a season).
    private const double ForGood = 9.6, Good = 8, ForGreat = 17.8, Great = 8.57, ForTen = 37.1;
    /// <summary>What a point under ordinary costs. Gentle: a poor game scores about 6, only a dreadful one under 5.</summary>
    private const double BelowTypical = 0.1;
    /// <summary>What a point is worth past 10, so that 12 (Legendary) falls in the gap above all but seven games since 1996-97.</summary>
    private const double PastTen = 0.11;

    // Standing out: a player whose production is this far ahead of their best teammate's carried the team, which is worth more
    // than the same line in a night when everyone played well. Each point of the lead past the first StandOutFrom counts, up to
    // StandOutMost of them, and less after a loss. A player below ordinary gets none and one a little above it gets a part.
    internal const double StandOutFrom = 15, StandOutMost = 15, StandOut = 0.7, StandOutInLoss = 0.4, StandOutFully = 8;
    /// <summary>With less than this no one is that far ahead: some teammate always has a few. Saves looking at the teammates of most lines.</summary>
    private const double LeastProduction = 25;

    /// <summary>A plus-minus past this counts no further: one game's is partly luck and garbage time.</summary>
    internal const int MostPlusMinus = 12;

    /// <summary>What a player produced, without the cost of missed shots, which the value already takes off.</summary>
    private static readonly string[] Produced = ["pts", "oreb", "dreb", "ast", "stl", "blk", "tov"];
    /// <summary>
    /// Stands in for plus-minus before 1996-97, when nobody kept it: the player's part of the final margin by minutes played.
    /// </summary>
    private static string OwnMargin(string line) =>
        $"(SELECT m.plus_minus * {line}.min / 48.0 FROM team_game_lines m WHERE m.game_id = {line}.game_id AND m.team_id = {line}.team_id), 0";

    private static readonly string[] Stats = ["pts", "oreb", "dreb", "ast", "stl", "blk", "tov", "pf", "fgm", "fga", "fta"];

    /// <summary>
    /// The SQL that works out one line's score, which its score column then holds: slow over many games. NULL under <see cref="MinMinutes"/>. The line is aliased <paramref name="line"/> and its
    /// season's score_seasons row ss.
    /// </summary>
    public static string Sql(string line)
    {
        var value = $"ss.min * ({line}.min + {ExpectedMinutes}) + " + string.Join(" + ", Stats.Select(s => $"ss.{s} * {line}.{s}"))
            + $" + ss.pm * MAX(-{MostPlusMinus}, MIN({MostPlusMinus}, COALESCE({line}.plus_minus, {OwnMargin(line)})))"
            + $" + {line}.min * COALESCE((SELECT ss.opp_poss * (opp.fga + 0.44 * opp.fta - opp.oreb + opp.tov) + ss.opp_pts * opp.pts"
            + $" FROM team_game_lines opp WHERE opp.game_id = {line}.game_id AND opp.team_id <> {line}.team_id), 0)";
        static string Production(string of) => string.Join(" + ", Produced.Select(s => $"ss.{s} * {of}.{s}"));
        // The innermost SELECT has no table, so SQLite works out its long sums once however often they are used.
        return string.Create(CultureInfo.InvariantCulture, $"""
            (CASE WHEN {line}.min >= {MinMinutes} THEN (SELECT CASE
            WHEN v <= 0 THEN MAX(1.0, {Typical} + v * {BelowTypical})
            WHEN v <= {ForGood} THEN {Typical} + v * {(Good - Typical) / ForGood}
            WHEN v <= {ForGreat} THEN {Good} + (v - {ForGood}) * {(Great - Good) / (ForGreat - ForGood)}
            WHEN v <= {ForTen} THEN {Great} + (v - {ForGreat}) * {(Ten - Great) / (ForTen - ForGreat)}
            ELSE {Ten} + (v - {ForTen}) * {PastTen} END
            FROM (SELECT v + {StandOut} * MAX(0.0, MIN(1.0, v / {StandOutFully:0.0})) * lead AS v FROM (SELECT {value} AS v,
            CASE WHEN {Production(line)} > {LeastProduction} THEN COALESCE(MAX(0, MIN({StandOutMost}, {Production(line)} - {StandOutFrom}
            - (SELECT MAX({Production("mate")}) FROM player_game_lines mate
            WHERE mate.game_id = {line}.game_id AND mate.team_id = {line}.team_id AND mate.player_id <> {line}.player_id))), 0)
            * CASE WHEN (SELECT own.won FROM team_game_lines own WHERE own.game_id = {line}.game_id AND own.team_id = {line}.team_id)
            THEN 1 ELSE {StandOutInLoss} END ELSE 0 END AS lead))) END)
            """);
    }

    /// <summary>A player in a game that is on needs this many minutes, and later as large a part of <see cref="MinMinutes"/> as the game is old.</summary>
    public const int MinMinutesSoFar = 4;

    /// <summary>
    /// The scores of a game that is on, by player: the formula of <see cref="Sql"/> on what they did so far, the same once 48
    /// minutes are played. Until then what is expected of a player, and the lead over the teammates that counts, are only the part of
    /// a game that was played; and the value is raised by the root of that part. That way the scores of any moment are spread like
    /// final ones: over 2025-26 the average was 6.98 after a quarter and 6.93 at half-time, and half-time scores were 0.41 from the
    /// final ones. Raised to a full game's worth, 382 players would have had a 10 after the first quarter; 20 ended with one.
    /// </summary>
    /// <param name="lines">Both teams' players.</param>
    /// <param name="minutes">How long the game has gone on.</param>
    /// <param name="ahead">The team in the lead, or the winner; null when tied.</param>
    public static IReadOnlyDictionary<int, double> SoFar(IReadOnlyCollection<PlayerGameLine> lines, ScoreWeights w, double minutes, int? ahead)
    {
        var scores = new Dictionary<int, double>();
        if (minutes <= 0) return scores;
        var part = Math.Min(1, minutes / 48);
        var raise = 1 / Math.Sqrt(part);
        var least = part < 1 ? Math.Max(MinMinutesSoFar, MinMinutes * part) : MinMinutes;
        double Production(PlayerGameLine l) => w.Pts * l.Pts + w.Oreb * (l.Oreb ?? 0) + w.Dreb * (l.Dreb ?? 0) + w.Ast * (l.Ast ?? 0)
            + w.Stl * (l.Stl ?? 0) + w.Blk * (l.Blk ?? 0) + w.Tov * (l.Tov ?? 0);
        foreach (var team in lines.GroupBy(l => l.TeamId))
        {
            var others = lines.Where(l => l.TeamId != team.Key).ToList();
            var margin = team.Sum(l => l.Pts) - others.Sum(l => l.Pts);
            var defense = w.OppPoss * others.Sum(l => (l.Fga ?? 0) + 0.44 * (l.Fta ?? 0) - (l.Oreb ?? 0) + (l.Tov ?? 0)) + w.OppPts * others.Sum(l => l.Pts);
            foreach (var l in team)
            {
                if (l.Min is not { } min || min < least) continue;
                var produced = Production(l);
                var v = w.Min * (min + ExpectedMinutes * part) + produced + w.Pf * (l.Pf ?? 0) + w.Fgm * l.Fgm + w.Fga * (l.Fga ?? 0) + w.Fta * (l.Fta ?? 0)
                    + w.Pm * Math.Clamp(l.PlusMinus ?? margin * min / 48, -MostPlusMinus, MostPlusMinus) + min * defense;
                var lead = 0.0;
                if (produced > LeastProduction * part && team.Any(m => m.PlayerId != l.PlayerId))
                    lead = Math.Clamp(produced - StandOutFrom * part - team.Where(m => m.PlayerId != l.PlayerId).Max(Production), 0, StandOutMost * part)
                        * (ahead == l.TeamId ? 1 : StandOutInLoss);
                v *= raise;
                v += StandOut * Math.Clamp(v / StandOutFully, 0, 1) * lead * raise;
                scores[l.PlayerId] = OnCurve(v);
            }
        }
        return scores;
    }

    private static double OnCurve(double v) => v switch
    {
        <= 0 => Math.Max(1, Typical + v * BelowTypical),
        <= ForGood => Typical + v * (Good - Typical) / ForGood,
        <= ForGreat => Good + (v - ForGood) * (Great - Good) / (ForGreat - ForGood),
        <= ForTen => Great + (v - ForGreat) * (Ten - Great) / (ForTen - ForGreat),
        _ => Ten + (v - ForTen) * PastTen,
    };

    /// <summary>The SQL for the average of the lines' stored scores. A game counts for 10 at most, the most it shows.</summary>
    public static string AverageSql(string line) => $"AVG(MIN({Ten.ToString("0.0", CultureInfo.InvariantCulture)}, {line}.score))";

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
