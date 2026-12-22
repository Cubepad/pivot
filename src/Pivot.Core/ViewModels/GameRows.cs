using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Scores;

namespace Pivot.Core.ViewModels;

/// <summary>Builds the game rows the Games and Home pages share.</summary>
public enum GameSide { Away, Home }

public static class GameRows
{
    private const int SparklineBuckets = 24;

    /// <summary>
    /// The row for a game. A played game's sparkline comes from the cached flow only (none if not cached);
    /// an unplayed game's status is <see cref="GameStatusText.Unplayed"/>.
    /// </summary>
    public static GameListItem Build(PivotDb db, GameSummary g, TimeZoneInfo zone, CultureInfo culture, DateTimeOffset nowUtc)
    {
        var played = GameStatusText.Played(g);
        var flow = played ? GameFlowJson.Deserialize(db.GetFlowJson(g.GameId)) : null;
        var status = !played ? GameStatusText.Unplayed(g, zone, culture) : flow is { Periods: > 4 } ? "Final/OT" : "Final";
        var unavailable = played && flow == null && GameDetailsService.IsUnavailable(db.GetDetailsState(g.GameId), nowUtc);
        var label = GameLabels.For(db, g);
        return new GameListItem(g.GameId, g.AwayAbbr, g.AwayPts, g.HomeAbbr, g.HomePts, status,
            flow == null ? null : GameAnalysis.Sparkline(flow, SparklineBuckets), g.AwayTeamId, g.HomeTeamId, g.Season, played,
            g.AwayName, g.HomeName, unavailable, 0, g.Date, label?.Title ?? "", label?.Detail ?? "",
            ArenaText.For(g.Arena, g.ArenaCity), played ? db.GetTopScore(g.GameId) : null);
    }

    /// <summary>True when hovering the game can show its flow: it was played and NBA.com is not known to lack one.</summary>
    public static bool CanPreview(GameListItem g) => g.Played && !g.FlowUnavailable;

    /// <summary>What a screen reader says for the game, e.g. "Rockets 106 at Raptors 108, Final, Raptors won".</summary>
    public static string AccessibleName(GameListItem g)
    {
        var away = string.IsNullOrEmpty(g.AwayName) ? g.AwayAbbr : g.AwayName;
        var home = string.IsNullOrEmpty(g.HomeName) ? g.HomeAbbr : g.HomeName;
        var label = (g.Label.Length > 0 ? ", " + g.Label : "") + (g.LabelDetail.Length > 0 ? ", " + g.LabelDetail : "");
        if (g.Best is { } best) label += $", best {best.Name}, {PerformanceScore.Spoken(best.Score)}";
        if (!g.Played) return $"{away} at {home}, {g.Status}{label}";
        var text = $"{away} {g.AwayPts} at {home} {g.HomePts}, {g.Status}";
        return g.Winner switch
        {
            GameSide.Away => $"{text}, {away} won{label}",
            GameSide.Home => $"{text}, {home} won{label}",
            _ => text + label,
        };
    }

    /// <summary>The row after a flow fetch: the flow filled in, or marked unavailable when NBA.com has none.</summary>
    public static GameListItem WithDetails(GameListItem row, GameDetails details) =>
        details.Flow is { } flow ? WithFlow(row, flow)
        : details.FlowUnavailable ? row with { FlowUnavailable = true }
        : row;

    /// <summary>The same row once its flow is known: sparkline filled and "Final/OT" where it went to overtime.</summary>
    public static GameListItem WithFlow(GameListItem row, GameFlow flow) => row with
    {
        Sparkline = GameAnalysis.Sparkline(flow, SparklineBuckets),
        Status = flow.Periods > 4 ? "Final/OT" : "Final",
    };
}
