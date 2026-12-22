using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Players;

/// <summary>Where a player stands in the league in one stat; <see cref="Tied"/> marks a shared place.</summary>
public sealed record LeaguePlace(int Rank, bool Tied, int Of)
{
    /// <summary>"1st", "T-4th".</summary>
    public string Text => (Tied ? "T-" : "") + Teams.TeamStatText.Ordinal(Rank);
}

/// <summary>A player's places in one regular season. Empty when they played fewer than <see cref="MinGames"/> games.</summary>
public sealed record SeasonRanks(IReadOnlyDictionary<string, LeaguePlace> Places, int MinGames)
{
    public static readonly SeasonRanks None = new(new Dictionary<string, LeaguePlace>(), 0);

    /// <summary>The per-game stats and shooting percentages that are ranked.</summary>
    public static IReadOnlyList<string> Stats { get; } = ["PTS", "REB", "AST", "STL", "BLK", "3P%", "TS%"];

    /// <summary>Ranked as the Players tab ranks: whoever played half as many games as the busiest player, and for a percentage
    /// took enough shots.</summary>
    public static SeasonRanks Read(PivotDb db, int playerId, string season)
    {
        var places = new Dictionary<string, LeaguePlace>();
        var least = 0;
        foreach (var stat in Stats)
        {
            if (StatNames.FirstYear(stat) > Seasons.StartYear(season)) continue;
            var result = StatQueryRunner.Run(db, StatQueryParser.WithVolume(new StatQuery
            {
                Show = StatShow.Averages, Period = StatPeriod.Season(season), SeasonType = SeasonTypes.Regular, Sort = stat,
                Limit = int.MaxValue, MinGamesShare = 0.5, Brief = true,
            }));
            least = Math.Max(least, result.MinGames);
            var values = result.Rows.Select(r => r.Values.GetValueOrDefault(stat)).OfType<double>().ToList();
            if (result.Rows.FirstOrDefault(r => r.PlayerId == playerId)?.Values.GetValueOrDefault(stat) is not { } own) continue;
            places[stat] = new LeaguePlace(values.Count(v => v > own) + 1, values.Count(v => v == own) > 1, values.Count);
        }
        return new SeasonRanks(places, least);
    }
}
