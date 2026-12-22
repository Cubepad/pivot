using System.Collections.Concurrent;
using Pivot.Core.Data;

namespace Pivot.Core.StatSearch;

/// <summary>A record worth looking up. Its question goes through the ordinary search, which shows the whole list.</summary>
/// <param name="Counts">A milestone: what matters is how many reached it, not who comes first.</param>
public sealed record RecordPick(string Group, string Title, string Question, bool Counts = false);

/// <summary>A record with whoever holds it. <see cref="Row"/> is null when nobody does.</summary>
public sealed record RecordHolder(RecordPick Pick, StatQuery Query, StatRow? Row, int Total, int Subjects);

/// <summary>The records and milestones advanced search offers before anything is asked, for this season or all time.</summary>
public static class StatRecords
{
    public const string SingleGame = "Single game", Streaks = "Games in a row", Totals = "Season totals", Careers = "Careers", OneSeason = "Best seasons",
        Milestones = "Milestones";

    public static IReadOnlyList<RecordPick> ThisSeason { get; } = Build(allTime: false);
    public static IReadOnlyList<RecordPick> AllTime { get; } = Build(allTime: true);

    private static List<RecordPick> Build(bool allTime)
    {
        var picks = new List<RecordPick>();
        var when = allTime ? " all time" : " this season";
        void Add(string group, params (string Title, string Question)[] of) => picks.AddRange(of.Select(x => new RecordPick(group, x.Title, x.Question + when)));
        void Reached(params (string Title, string Question)[] of) => picks.AddRange(of.Select(x => new RecordPick(Milestones, x.Title, x.Question + when, Counts: true)));

        Add(SingleGame, ("Best performance", "Best performances"), ("Most points", "Most points in a game"), ("Most rebounds", "Most rebounds in a game"),
            ("Most assists", "Most assists in a game"), ("Most threes", "Most threes in a game"), ("Most steals", "Most steals in a game"), ("Most blocks", "Most blocks in a game"));
        Add(Streaks, ("30-point games", "Longest streak of 30 point games"), ("20-point games", "Longest streak of 20 point games"),
            ("Double-doubles", "Longest streak of double-doubles"), ("Triple-doubles", "Longest streak of triple-doubles"),
            ("Games with a three", "Longest streak of games with a three"), ("Winning streak", "Longest winning streaks"), ("Losing streak", "Longest losing streaks"));
        Add(allTime ? Careers : Totals, ("Most points", "Most total points"), ("Most rebounds", "Most total rebounds"), ("Most assists", "Most total assists"),
            ("Most threes", "Most total threes made"), ("Most triple-doubles", "Most triple-doubles"), ("Most double-doubles", "Most double-doubles"), ("Most 40-point games", "Most 40 point games"));
        if (allTime)
            picks.AddRange(new (string Title, string Question)[]
            {
                ("Highest average score", "Best players in a season in at least 50 games"), ("Most points a game", "Highest scoring average in a season in at least 50 games"),
                ("Most points", "Most points in a season"), ("Most threes", "Most threes made in a season"), ("Most triple-doubles", "Most triple-doubles in a season"),
                ("Most 40-point games", "Most 40 point games in a season"),
            }.Select(x => new RecordPick(OneSeason, x.Title, x.Question)));
        Reached(("50-point games", "50 point games"), ("60-point games", "60 point games"), ("40-point triple-doubles", "40 point triple-doubles"), ("20 points and 20 rebounds", "20 point 20 rebound games"),
            ("5 in all five stats", "5x5 games"), ("10 or more threes", "Games with 10 threes"), ("Performance score of 10", "Perfect 10s"));
        if (allTime)
            Reached(("20,000 points", "Players with over 20000 points"), ("10,000 rebounds", "Players with over 10000 rebounds"), ("10,000 assists", "Players with over 10000 assists"), ("2,500 threes", "Players with over 2500 threes made"));
        return picks;
    }

    public static RecordHolder Find(PivotDb db, RecordPick pick, DateOnly today, SeasonEra era = SeasonEra.All)
    {
        var query = StatQueryParser.Parse(db, pick.Question, today).Query.Within(era);
        var result = StatQueryRunner.Run(db, query with { Limit = 1, Brief = true });
        return new RecordHolder(pick, query, result.Rows.FirstOrDefault(), result.Total, result.Subjects);
    }
}

/// <summary>
/// Remembers the record holders until the games change: the all-time ones read every game there is, which takes
/// seconds. Safe to use from several threads.
/// </summary>
public sealed class StatRecordsCache
{
    private readonly ConcurrentDictionary<(RecordPick Pick, string Stamp, SeasonEra Era), RecordHolder> _known = new();

    /// <summary>What the holders depend on: how many games have finished, and the day.</summary>
    public static string Stamp(PivotDb db, DateOnly today) =>
        db.Query("SELECT COUNT(*) || ' ' || COALESCE(SUM(home_pts + away_pts), 0) FROM games WHERE home_pts IS NOT NULL", [], r => r.GetString(0))[0] + " " + today.ToString("O");

    public bool TryGet(RecordPick pick, string stamp, SeasonEra era, out RecordHolder holder) => _known.TryGetValue((pick, stamp, era), out holder!);

    public void Keep(RecordHolder holder, string stamp, SeasonEra era)
    {
        foreach (var old in _known.Keys.Where(k => k.Stamp != stamp)) _known.TryRemove(old, out _);
        _known[(holder.Pick, stamp, era)] = holder;
    }
}
