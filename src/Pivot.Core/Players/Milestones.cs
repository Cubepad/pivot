using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Players;

/// <summary>A player about to reach a round number in regular season games, the way the NBA counts careers.</summary>
/// <param name="Average">What the player adds a game this season.</param>
public sealed record Milestone(int PlayerId, string Name, int TeamId, string Season, string Stat, int Target, int Total, double Average, bool IsFavourite)
{
    public int Left => Target - Total;

    /// <summary>"12 points from 25,000".</summary>
    public string Text => $"{Many(Left, Stat)} from {Number(Target)}";

    /// <summary>"24,988 so far · 24.3 a game".</summary>
    public string Detail => $"{Number(Total)} so far" + (Stat == StatNames.Games ? "" : $" \u00b7 {Average.ToString("0.0", CultureInfo.InvariantCulture)} a game");

    public override string ToString() => $"{Name}: {Text}, {Detail}";

    private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Many(int n, string stat)
    {
        var words = stat switch { "FG3M" => "threes", _ => StatNames.Plural(stat) };
        return $"{Number(n)} {(n == 1 ? words[..^1] : words)}";
    }
}

/// <summary>Who is about to reach a career milestone.</summary>
public static class Milestones
{
    /// <summary>The most a list holds, favourites first.</summary>
    public const int Most = 6;

    // Near enough to come in about this many games.
    private const double GamesAway = 3;

    // Someone who hasn't played for this long is injured or out of the team: nothing is about to happen.
    private const int ActiveDays = 14;

    /// <summary>Every how many there is a milestone, and the first worth a mention: sooner for a favourite.</summary>
    private static readonly (string Stat, int Step, int First, int FirstForFavourite)[] Steps =
    [
        ("PTS", 1000, 5000, 1000), ("REB", 1000, 3000, 1000), ("AST", 1000, 2000, 1000), ("FG3M", 500, 1000, 500),
        ("STL", 500, 1000, 500), ("BLK", 500, 1000, 500), (StatNames.Games, 100, 500, 100),
    ];

    public static IReadOnlyList<Milestone> Find(PivotDb db, DateOnly today)
    {
        var season = Seasons.Current(today);
        var favourites = FavouritePlayers.Load(db).ToHashSet();
        var found = new List<Milestone>();
        foreach (var c in db.GetCareersOf(season, today.AddDays(-ActiveDays)))
        {
            var favourite = favourites.Contains(c.PlayerId);
            foreach (var (stat, step, first, firstForFavourite) in Steps)
            {
                var (total, now) = c.Totals[stat];
                var target = (total / step + 1) * step;
                var average = (double)now / c.SeasonGames;
                if (target < (favourite ? firstForFavourite : first) || target - total > GamesAway * average) continue;
                found.Add(new Milestone(c.PlayerId, c.Name, c.TeamId, season, stat, target, total, average, favourite));
            }
        }
        // The rarer the better: how many steps up it is, then how near.
        double Weight(Milestone m) => m.Target / (double)Steps.First(s => s.Stat == m.Stat).First;
        return found.OrderByDescending(m => m.IsFavourite).ThenByDescending(Weight).ThenBy(m => m.Left / m.Average).ThenBy(m => m.Name, StringComparer.Ordinal).Take(Most).ToList();
    }
}

/// <summary>Remembers the milestones until games or favourites change, since adding up every career takes a moment. Safe to use from several threads.</summary>
public sealed class MilestoneCache
{
    private readonly object _gate = new();
    private string _stamp = "";
    private IReadOnlyList<Milestone>? _known;

    private static string Stamp(PivotDb db, DateOnly today) => $"{StatRecordsCache.Stamp(db, today)} {string.Join(',', FavouritePlayers.Load(db))}";

    /// <summary>What is known without working anything out; null when that is needed.</summary>
    public IReadOnlyList<Milestone>? Known(PivotDb db, DateOnly today)
    {
        var stamp = Stamp(db, today);
        lock (_gate) return stamp == _stamp ? _known : null;
    }

    public IReadOnlyList<Milestone> Get(PivotDb db, DateOnly today)
    {
        if (Known(db, today) is { } known) return known;
        var stamp = Stamp(db, today);
        var found = Milestones.Find(db, today);
        lock (_gate) (_stamp, _known) = (stamp, found);
        return found;
    }
}
