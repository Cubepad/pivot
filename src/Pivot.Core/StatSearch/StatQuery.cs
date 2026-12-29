namespace Pivot.Core.StatSearch;

/// <summary>
/// What each result row is: one game, a player's (team's) averages, totals or number of matching games, or a streak: the
/// longest run of games in a row that all match.
/// </summary>
public enum StatShow { Games, Averages, Totals, Counts, Streaks }

/// <summary>What a playoff game meant for the player's own team.</summary>
public enum StatStakes { Elimination, Closeout, Deciding }

/// <summary>Part of a game. A half is two quarters, without overtime. With one of the last two, each quarter or half counts by itself.</summary>
public enum StatPart { FirstQuarter = 1, SecondQuarter, ThirdQuarter, FourthQuarter, Overtime, FirstHalf, SecondHalf, AnyQuarter, AnyHalf }

public enum StatOp { AtLeast, Over, AtMost, Under, Exactly }

/// <summary>
/// One limit on a stat, e.g. points over 30. Percentages are fractions (0.7). <see cref="Implied"/> marks one the app
/// added itself, such as a minimum number of shots for a shooting percentage. With <see cref="Than"/> the stat is compared
/// with that other stat instead of the value: more assists than points.
/// </summary>
public sealed record StatCondition(string Stat, StatOp Op, double Value, bool Implied = false, string? Than = null);

/// <summary>When: a date range, a season range, the last N games of each player or team, or nothing (all seasons).</summary>
/// <param name="Only">Several seasons that need not follow each other, split by commas ("2015-16,2021-22"), within the season range.</param>
public sealed record StatPeriod(string Label, DateOnly? From = null, DateOnly? To = null, string? FirstSeason = null,
    string? LastSeason = null, int? LastGames = null, string? Only = null)
{
    public static readonly StatPeriod AllTime = new("All seasons");

    public static StatPeriod Season(string season, string? label = null) => new(label ?? season, FirstSeason: season, LastSeason: season);

    /// <summary>These seasons and none between them.</summary>
    public static StatPeriod Seasons(IEnumerable<string> seasons)
    {
        var all = seasons.Distinct().Order(StringComparer.Ordinal).ToList();
        return all.Count == 1 ? Season(all[0])
            : new(string.Join(", ", all.SkipLast(1)) + " and " + all[^1], FirstSeason: all[0], LastSeason: all[^1], Only: string.Join(',', all));
    }
}

/// <summary>A player or team named in the question.</summary>
public sealed record NamedId(int Id, string Name);

/// <summary>
/// A question about stats, understood: what to list, with which limits, in what order. <see cref="StatQueryRunner"/> runs
/// it; it is only ever built from known stats, ids and dates, so no typed or generated text reaches the database.
/// </summary>
public sealed record StatQuery
{
    public const int DefaultLimit = 200;

    /// <summary>Teams rather than players.</summary>
    public bool Teams { get; init; }
    public StatShow Show { get; init; }
    public IReadOnlyList<StatCondition> Conditions { get; init; } = [];
    public required StatPeriod Period { get; init; }
    /// <summary>Leaves out the seasons before the era. For questions that don't say when; see <see cref="Within"/>.</summary>
    public SeasonEra Era { get; init; }
    /// <summary>A <see cref="SeasonTypes"/> value, or null for every kind of game.</summary>
    public string? SeasonType { get; init; }
    public IReadOnlyList<NamedId> Players { get; init; } = [];
    public NamedId? Team { get; init; }
    public NamedId? Opponent { get; init; }
    public bool? Home { get; init; }
    public bool? Won { get; init; }
    public bool Rookies { get; init; }
    /// <summary>Only players whose main position this is: "G", "F" or "C".</summary>
    public string? Position { get; init; }
    /// <summary>Only this playoff round: 1 for the first to 4 for the NBA Finals.</summary>
    public int? Round { get; init; }
    /// <summary>Only this conference's (or division's) playoff series: "East" or "West".</summary>
    public string? Side { get; init; }
    /// <summary>Only this game of a playoff series: 7 for game sevens.</summary>
    public int? SeriesGame { get; init; }
    /// <summary>Only playoff games where the team could go out, could win the series, or either.</summary>
    public StatStakes? Stakes { get; init; }
    /// <summary>Only games the named players played against each other.</summary>
    public bool FaceOff { get; init; }
    /// <summary>Only the stats of this part of each game, or null for whole games.</summary>
    public StatPart? Part { get; init; }
    /// <summary>Only the last five minutes and overtime of games within five points.</summary>
    public bool Clutch { get; init; }
    /// <summary>What is counted: games, or the quarters or halves of games.</summary>
    public string Unit => Part switch { StatPart.AnyQuarter => "quarter", StatPart.AnyHalf => "half", _ => "game" };
    /// <summary>"5 games", "1 half".</summary>
    public string Units(int count) => $"{count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {(count == 1 ? Unit : Unit == "half" ? "halves" : Unit + "s")}";
    /// <summary>Averages and totals season by season rather than over the whole period.</summary>
    public bool BySeason { get; init; }
    /// <summary>Averages and totals for each playoff series.</summary>
    public bool BySeries { get; init; }
    /// <summary>Fewest games for a row that spans games; null lets the runner choose for averages.</summary>
    public int? MinGames { get; init; }
    /// <summary>Only streaks that haven't ended.</summary>
    public bool Active { get; init; }
    /// <summary>The share of the busiest player's games the runner asks for when it chooses.</summary>
    public double MinGamesShare { get; init; } = 0.25;
    /// <summary>Leaves out players with fewer than this share of their team's games (their latest team's, after a trade). Averages and totals only.</summary>
    public double? TeamGamesShare { get; init; }
    public string Sort { get; init; } = "PTS";
    public bool Descending { get; init; } = true;
    public int Limit { get; init; } = DefaultLimit;

    /// <summary>Whether only some playoff games count, which takes knowing the series.</summary>
    public bool OfSeries => SeasonType != SeasonTypes.Cup && (Round is not null || Side is not null || SeriesGame is not null || Stakes is not null);

    /// <summary>Whether the question reaches back over all seasons, so that an era can narrow it. One that says when is left alone.</summary>
    public bool SpansEras => Period with { Label = "", LastGames = null } == new StatPeriod("");

    /// <summary>The same question within the chosen era, when it doesn't say itself when.</summary>
    public StatQuery Within(SeasonEra era) => this with { Era = SpansEras ? era : SeasonEra.All };

    /// <summary>Only the column the list is sorted by, which is quicker: for showing who comes first.</summary>
    public bool Brief { get; init; }
}

/// <summary>
/// A parsed question. <see cref="Unread"/> holds the words that weren't understood; <see cref="Meaningful"/> is false when
/// nothing in the text said what to look for. <see cref="Missing"/> says why some of the unread words can't be answered;
/// <see cref="Puzzling"/> is whether others might still mean something, put another way.
/// </summary>
public sealed record StatParse(StatQuery Query, IReadOnlyList<string> Unread, bool Meaningful, bool PeriodGiven)
{
    public IReadOnlyList<string> Missing { get; init; } = [];
    /// <summary>The unread words that <see cref="Missing"/> explains.</summary>
    public IReadOnlyList<string> Impossible { get; init; } = [];
    public bool Puzzling { get; init; }
    /// <summary>The question said what to sort by, rather than leaving it to the reader.</summary>
    public bool SortGiven { get; init; }
}
