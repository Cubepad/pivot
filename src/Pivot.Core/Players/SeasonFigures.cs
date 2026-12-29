using Pivot.Core.Data;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Players;

/// <summary>What NBA.com worked out about one player's regular season: ratings and clutch stats, with their places in the league.</summary>
/// <param name="Ratings">Null while it isn't stored, and for a player without minutes.</param>
/// <param name="Clutch">Null for a player who had no clutch minutes, too.</param>
/// <param name="Places">Under <see cref="StatNames.Usage"/> and the ratings' names, and "PTS" for points in the clutch.</param>
/// <param name="Stored">Whether NBA.com's figures of the season are there at all.</param>
public sealed record SeasonFigures(PlayerRatings? Ratings, ClutchLine? Clutch, IReadOnlyDictionary<string, LeaguePlace> Places, bool Stored)
{
    public static readonly SeasonFigures None = new(null, null, new Dictionary<string, LeaguePlace>(), false);

    /// <summary>Who counts for the places, for a tooltip.</summary>
    public const string Ranked = "players with at least 15 minutes a game in half the season's games";

    public static SeasonFigures Read(PivotDb db, int playerId, string season)
    {
        var ratings = db.GetRatings(season, SeasonTypes.Regular);
        var clutch = db.GetClutch(season, SeasonTypes.Regular);
        var places = new Dictionary<string, LeaguePlace>();
        void Place<T>(string stat, IReadOnlyDictionary<int, T> all, Func<T, int> games, Func<T, bool> counts, Func<T, double> value, bool lowest = false) where T : class
        {
            if (!all.TryGetValue(playerId, out var own)) return;
            var least = Math.Max(1, (int)Math.Ceiling(all.Values.Max(games) * 0.5));
            bool In(T x) => games(x) >= least && counts(x);
            if (!In(own)) return;
            var others = all.Values.Where(In).Select(value).ToList();
            var v = value(own);
            places[stat] = new LeaguePlace(others.Count(x => lowest ? x < v : x > v) + 1, others.Count(x => x == v) > 1, others.Count);
        }
        static bool Regular(PlayerRatings r) => r.Minutes >= StatFeeds.LeastMinutes;
        Place(StatNames.Usage, ratings, r => r.Games, Regular, r => r.Usage);
        Place(StatNames.OffRating, ratings, r => r.Games, Regular, r => r.Off);
        Place(StatNames.DefRating, ratings, r => r.Games, Regular, r => r.Def, lowest: true);
        Place(StatNames.NetRating, ratings, r => r.Games, Regular, r => Math.Round(r.Net, 1));
        Place("PTS", clutch, c => c.Games, _ => true, c => (double)c.Pts / c.Games);
        return new SeasonFigures(ratings.GetValueOrDefault(playerId), clutch.GetValueOrDefault(playerId), places, ratings.Count > 0 || clutch.Count > 0);
    }
}
