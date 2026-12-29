using Pivot.Core.Data;

namespace Pivot.Core.Players;

/// <summary>A regular's averages over one regular season; a stat is null when most games don't have it.</summary>
/// <param name="Ts">True shooting, as a fraction.</param>
/// <param name="RelativeTs">Above or below the league's that season.</param>
public sealed record SeasonAverages(int PlayerId, string Season, int Games, double? Min, double Pts, double? Reb, double? Ast, double? Stl, double? Blk, double? Fg3m, double? Ts, double? RelativeTs);

/// <param name="Averages">The season that is like the one asked about.</param>
/// <param name="TeamAbbr">The player's last team that season.</param>
public sealed record SimilarSeason(SeasonAverages Averages, string Name, int TeamId, string TeamAbbr);

/// <summary>Seasons most like one season of a player, by other players, closest first.</summary>
/// <param name="Own">The season asked about; null when the player isn't among its regulars.</param>
public sealed record SimilarSeasonList(SimilarSeason? Own, IReadOnlyList<SimilarSeason> Others)
{
    public static readonly SimilarSeasonList None = new(null, []);
}

/// <summary>
/// Finds the seasons most like a player's from all the box scores on this PC; nothing is fetched. The averages of a season are worked
/// out once and stored, and again only when it has had more games, so later looks cost a few milliseconds. One instance.
/// </summary>
public sealed class SimilarSeasons(Func<PivotDb> openDb)
{
    /// <summary>Whoever played in this share of the games of the busiest player is a regular.</summary>
    public const double RegularShare = 0.5;

    /// <summary>In a season younger than this nobody's averages say much yet.</summary>
    public const int LeastGames = 10;

    public const int Shown = 5;

    // What counts as alike: how much the stat matters, and how far apart two regulars usually are in it.
    private static readonly (Func<SeasonAverages, double?> Of, double Weight, double Spread)[] Stats =
    [
        (a => a.Pts, 2, 6.0), (a => a.Reb, 1.5, 2.5), (a => a.Ast, 1.5, 2.0), (a => a.Fg3m, 1, 0.77), (a => a.Min, 0.75, 8.5),
        (a => a.Blk, 0.75, 0.53), (a => a.RelativeTs, 0.75, 0.048), (a => a.Stl, 0.5, 0.45),
    ];

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Database errors propagate. The first call after an update reads all the history, one season at a time.</summary>
    public Task<SimilarSeasonList> FindAsync(int playerId, string season, CancellationToken ct = default) => Task.Run(async () =>
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var db = openDb();
            var games = db.GetFinishedGameCounts();
            foreach (var due in db.GetSeasonAverageCounts() is var known ? games.Where(g => known.GetValueOrDefault(g.Key) != g.Value).ToList() : [])
            {
                ct.ThrowIfCancellationRequested();
                db.BuildSeasonAverages(due.Key, due.Value, RegularShare);
            }
        }
        finally { _one.Release(); }
        using (var db = openDb())
        {
            var all = db.GetSeasonAverages();
            if (all.FirstOrDefault(a => a.PlayerId == playerId && a.Season == season) is not { Games: >= LeastGames } own) return SimilarSeasonList.None;
            var found = Closest(own, all, Shown);
            if (found.Count == 0) return SimilarSeasonList.None;
            SimilarSeason Named(SeasonAverages a)
            {
                var (name, teamId, team) = db.GetPlayerInSeason(a.PlayerId, a.Season);
                return new SimilarSeason(a, name, teamId, team);
            }
            return new SimilarSeasonList(Named(own), found.Select(Named).ToList());
        }
    }, ct);

    /// <summary>
    /// The nearest seasons, one for each other player. Only the stats kept in the season asked about count, and a season without one of
    /// them is left out: nobody counted steals before 1973-74.
    /// </summary>
    internal static IReadOnlyList<SeasonAverages> Closest(SeasonAverages own, IEnumerable<SeasonAverages> all, int count)
    {
        var stats = Stats.Where(s => s.Of(own) is not null).ToList();
        double? Distance(SeasonAverages other)
        {
            var sum = 0.0;
            foreach (var (of, weight, spread) in stats)
            {
                if (of(other) is not { } value) return null;
                var apart = (value - of(own)!.Value) / spread;
                sum += weight * apart * apart;
            }
            return sum;
        }
        return all.Where(a => a.PlayerId != own.PlayerId && a.Games >= LeastGames).Select(a => (Season: a, Distance: Distance(a))).Where(a => a.Distance is not null)
            .GroupBy(a => a.Season.PlayerId).Select(g => g.MinBy(a => a.Distance)).OrderBy(a => a.Distance).Take(count).Select(a => a.Season).ToList();
    }
}
