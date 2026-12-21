using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.ViewModels;

/// <summary>Builds the game rows the Games and Home pages share.</summary>
public static class GameRows
{
    private const int SparklineBuckets = 24;

    /// <summary>
    /// The row for a game. A played game's sparkline comes from the cached flow only (none if not cached);
    /// an unplayed game's status is <see cref="GameStatusText.Unplayed"/>.
    /// </summary>
    public static GameListItem Build(PivotDb db, GameSummary g, TimeZoneInfo zone, CultureInfo culture)
    {
        var played = GameStatusText.Played(g);
        var flow = played ? GameFlowJson.Deserialize(db.GetFlowJson(g.GameId)) : null;
        var status = !played ? GameStatusText.Unplayed(g, zone, culture) : flow is { Periods: > 4 } ? "Final/OT" : "Final";
        return new GameListItem(g.GameId, g.AwayAbbr, g.AwayPts, g.HomeAbbr, g.HomePts, status,
            flow == null ? null : GameAnalysis.Sparkline(flow, SparklineBuckets), g.AwayTeamId, g.HomeTeamId, g.Season, played);
    }

    /// <summary>The same row once its flow is known: sparkline filled and "Final/OT" where it went to overtime.</summary>
    public static GameListItem WithFlow(GameListItem row, GameFlow flow) => row with
    {
        Sparkline = GameAnalysis.Sparkline(flow, SparklineBuckets),
        Status = flow.Periods > 4 ? "Final/OT" : "Final",
    };
}
