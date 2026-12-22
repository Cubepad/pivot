using Pivot.Core.Data;

namespace Pivot.Core.Games;

/// <summary>A player's headline line in one game.</summary>
public sealed record TopPlayer(int PlayerId, string Name, int TeamId, int Pts, int? Reb, int? Ast, double? Score = null);

public static class GameLeaders
{
    /// <summary>A team's top scorers; ties go to rebounds plus assists, then the name. Players who didn't play are left out.</summary>
    public static IReadOnlyList<TopPlayer> Top(IEnumerable<BoxLine> box, int teamId, int count) => box
        .Where(b => b.Line.TeamId == teamId && b.Line.Played)
        .OrderByDescending(b => b.Line.Pts)
        .ThenByDescending(b => (b.Line.Reb ?? 0) + (b.Line.Ast ?? 0))
        .ThenBy(b => b.Name, StringComparer.Ordinal)
        .Take(count)
        .Select(b => new TopPlayer(b.Line.PlayerId, b.Name, teamId, b.Line.Pts, b.Line.Reb, b.Line.Ast, b.Score))
        .ToList();
}

/// <summary>What a game card's hover preview shows beyond the card itself. Parts not stored yet are null.</summary>
public sealed record GamePreview(GameFlow? Flow, FlowSummary? Summary, TopPlayer? Away, TopPlayer? Home)
{
    public static GamePreview Empty { get; } = new(null, null, null, null);
}

public static class GamePreviews
{
    /// <summary>Reads a preview from the local database only.</summary>
    public static GamePreview Load(PivotDb db, string gameId, int awayTeamId, int homeTeamId)
    {
        var flow = GameFlowJson.Deserialize(db.GetFlowJson(gameId));
        var box = db.GetBoxScore(gameId);
        return new GamePreview(flow, flow == null ? null : GameAnalysis.Summarize(flow),
            GameLeaders.Top(box, awayTeamId, 1).FirstOrDefault(), GameLeaders.Top(box, homeTeamId, 1).FirstOrDefault());
    }
}
