using System.Text.Json;
using System.Xml;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.Live;

/// <summary>
/// A game as NBA.com's scoreboard has it right now: under way, or just over and not synced yet. Shown only, never stored:
/// results and stats come from the sync. <paramref name="Text"/> is where the game stands ("Q3 4:21", "Half-time", "Final").
/// </summary>
public sealed record LiveGame(string GameId, bool IsFinal, int AwayPts, int HomePts, string Text);

/// <summary>Reads scoreboardv3, one day's games in one answer.</summary>
public static class LiveScoreboard
{
    /// <summary>The day's games that have tipped off. One that hasn't, or that can't be read, is left out; nothing here throws for odd data.</summary>
    public static IReadOnlyList<LiveGame> Parse(JsonElement root)
    {
        var result = new List<LiveGame>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("scoreboard", out var board) || board.ValueKind != JsonValueKind.Object
            || !board.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array) return result;
        foreach (var g in games.EnumerateArray())
            if (Game(g) is { } game) result.Add(game);
        return result;
    }

    private static LiveGame? Game(JsonElement g)
    {
        if (g.ValueKind != JsonValueKind.Object || Text(g, "gameId") is not { Length: > 0 } id
            || Number(g, "gameStatus") is not { } status || status is not (GameStatus.Live or GameStatus.Final)
            || Number(g, "period") is not { } period || period < 1
            || Score(g, "awayTeam") is not { } away || Score(g, "homeTeam") is not { } home) return null;
        var final = status == GameStatus.Final;
        return new LiveGame(id, final, away, home,
            final ? (period > 4 ? "Final/OT" : "Final") : Where(period, Text(g, "gameClock"), Text(g, "gameStatusText")));
    }

    private static string Where(int period, string? clock, string? statusText)
    {
        if (statusText?.TrimStart().StartsWith("Half", StringComparison.OrdinalIgnoreCase) == true) return "Half-time";
        var left = TimeSpan.Zero;
        try { if (!string.IsNullOrWhiteSpace(clock)) left = XmlConvert.ToTimeSpan(clock.Trim()); }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return Clock.PeriodLabel(period); }
        if (left > TimeSpan.Zero)
            return $"{Clock.PeriodLabel(period)} {Clock.Format((int)left.TotalSeconds)}";
        return period == 2 ? "Half-time" : $"End of {Clock.PeriodLabel(period)}";
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static int? Score(JsonElement g, string team) =>
        g.TryGetProperty(team, out var t) && t.ValueKind == JsonValueKind.Object ? Number(t, "score") : null;
}
