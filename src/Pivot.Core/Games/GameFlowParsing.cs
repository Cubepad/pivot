using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Games;

/// <summary>Turns play-by-play and box score responses into a game flow and starter flags. Pure: no I/O.</summary>
public static partial class GameFlowParsing
{
    /// <param name="Index">Position in the response, the tie-break when two rows share a clock.</param>
    private sealed record Raw(int Period, int Remaining, int? Home, int? Away, int Index);

    [GeneratedRegex(@"^PT(?:(\d+)M)?(?:(\d+(?:\.\d+)?)S)?$")]
    private static partial Regex IsoClock();

    /// <summary>playbyplayv3: <c>game.actions[]</c> with period, clock, scoreHome, scoreAway.</summary>
    /// <returns>False if the response isn't the shape we know (no <c>game</c> object, or no <c>actions</c> array), so it says
    /// nothing about the game. True otherwise, with <paramref name="flow"/> null when the actions hold no scores.</returns>
    public static bool TryFromV3(JsonElement root, out GameFlow? flow)
    {
        flow = null;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object
            || !game.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            return false;

        var raws = new List<Raw>();
        foreach (var a in actions.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object) continue;
            var period = Int(a, "period");
            var remaining = a.TryGetProperty("clock", out var c) && c.ValueKind == JsonValueKind.String
                ? IsoSeconds(c.GetString()) : null;
            if (period is not > 0 || remaining is null) continue;

            var home = Int(a, "scoreHome");
            var away = Int(a, "scoreAway");
            if (home is null || away is null) { home = null; away = null; }
            raws.Add(new Raw(period.Value, remaining.Value, home, away, raws.Count));
        }

        flow = Build(raws);
        return true;
    }

    /// <summary>Like <see cref="TryFromV3"/>, but an unrecognised shape is also null.</summary>
    public static GameFlow? FromV3(JsonElement root) => TryFromV3(root, out var flow) ? flow : null;

    /// <summary>playbyplayv2: result set PlayByPlay with PERIOD, PCTIMESTRING ("7:42"), SCORE ("AWAY - HOME" or null).</summary>
    /// <returns>False if there is no table or it lacks one of those columns. True otherwise, with <paramref name="flow"/>
    /// null when no row has a score.</returns>
    public static bool TryFromV2(StatsTable? playByPlay, out GameFlow? flow)
    {
        flow = null;
        if (playByPlay == null || !new[] { "PERIOD", "PCTIMESTRING", "SCORE" }.All(playByPlay.Headers.Contains))
            return false;

        var raws = new List<Raw>();
        foreach (var row in playByPlay.Rows)
        {
            try
            {
                var period = playByPlay.Get<int?>(row, "PERIOD");
                var remaining = MinSec(playByPlay.Get<string?>(row, "PCTIMESTRING"));
                if (period is not > 0 || remaining is null) continue;

                int? home = null, away = null;
                var parts = playByPlay.Get<string?>(row, "SCORE")?.Split('-');
                if (parts is { Length: 2 }
                    && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var visitor)
                    && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var host))
                { away = visitor; home = host; }

                raws.Add(new Raw(period.Value, remaining.Value, home, away, raws.Count));
            }
            catch (NbaApiException) { /* malformed row: skip */ }
        }

        flow = Build(raws);
        return true;
    }

    /// <summary>Like <see cref="TryFromV2"/>, but an unrecognised shape is also null.</summary>
    public static GameFlow? FromV2(StatsTable playByPlay) => TryFromV2(playByPlay, out var flow) ? flow : null;

    /// <summary>boxscoretraditionalv3: homeTeam/awayTeam players; a non-empty <c>position</c> marks a starter.</summary>
    public static IReadOnlyList<StarterInfo> StartersFromV3(JsonElement root)
    {
        var list = new List<StarterInfo>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("boxScoreTraditional", out var box) || box.ValueKind != JsonValueKind.Object)
            return list;

        foreach (var side in new[] { "homeTeam", "awayTeam" })
        {
            if (!box.TryGetProperty(side, out var team) || team.ValueKind != JsonValueKind.Object) continue;
            var teamId = Int(team, "teamId");
            if (teamId is null || !team.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array) continue;

            foreach (var p in players.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                var id = Int(p, "personId");
                if (id is null) continue;
                var position = p.TryGetProperty("position", out var pos) && pos.ValueKind == JsonValueKind.String
                    ? pos.GetString()!.Trim() : "";
                list.Add(new StarterInfo(id.Value, teamId.Value, position.Length > 0, position));
            }
        }
        return list;
    }

    /// <summary>boxscoretraditionalv2: result set PlayerStats with PLAYER_ID, TEAM_ID, START_POSITION ("" or null is bench).</summary>
    public static IReadOnlyList<StarterInfo> StartersFromV2(StatsTable playerStats)
    {
        var list = new List<StarterInfo>();
        foreach (var row in playerStats.Rows)
        {
            try
            {
                var id = playerStats.Get<int?>(row, "PLAYER_ID");
                var teamId = playerStats.Get<int?>(row, "TEAM_ID");
                if (id is null || teamId is null) continue;
                var position = (playerStats.Get<string?>(row, "START_POSITION") ?? "").Trim();
                list.Add(new StarterInfo(id.Value, teamId.Value, position.Length > 0, position));
            }
            catch (NbaApiException) { /* malformed row: skip */ }
        }
        return list;
    }

    /// <summary>The score after each play of any source; null without a basket.</summary>
    internal static GameFlow? FromScores(IEnumerable<(int Period, int Remaining, int Home, int Away)> plays) =>
        Build(plays.Select((p, i) => new Raw(p.Period, p.Remaining, p.Home, p.Away, i)).ToList());

    /// <summary>Plays in game-clock order (event numbers are not reliably in time order); ties keep the response order.</summary>
    private static GameFlow? Build(List<Raw> raws)
    {
        if (raws.Count == 0) return null;
        var ordered = raws
            .OrderBy(r => r.Period)
            .ThenBy(r => Clock.Elapsed(r.Period, r.Remaining))
            .ThenBy(r => r.Index)
            .ToList();

        var points = new List<ScorePoint> { new(1, 0, Clock.Format(Clock.PeriodLength(1)), 0, 0) };
        int home = 0, away = 0;
        foreach (var r in ordered)
        {
            if (r.Home is not { } h || r.Away is not { } a) continue;
            if (h == home && a == away) continue;
            home = h;
            away = a;
            points.Add(new ScorePoint(r.Period, Clock.Elapsed(r.Period, r.Remaining), Clock.Format(r.Remaining), h, a));
        }

        if (points.Count == 1) return null; // no scores at all: nothing to draw

        var periods = ordered.Max(r => r.Period);
        if (periods < 4) periods = 4;
        return new GameFlow(points, periods);
    }

    /// <summary>"PT07M42.00S" → 462; seconds are floored.</summary>
    private static int? IsoSeconds(string? text)
    {
        if (text is null) return null;
        var m = IsoClock().Match(text);
        if (!m.Success || (!m.Groups[1].Success && !m.Groups[2].Success)) return null;
        var minutes = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var seconds = m.Groups[2].Success ? (int)Math.Floor(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : 0;
        return minutes * 60 + seconds;
    }

    /// <summary>"7:42" → 462.</summary>
    private static int? MinSec(string? text)
    {
        var parts = text?.Split(':');
        if (parts is not { Length: 2 }
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            || m < 0 || s < 0)
            return null;
        return m * 60 + (int)Math.Floor(s);
    }

    /// <summary>Reads a number or numeric string; blank, missing or non-numeric gives null.</summary>
    private static int? Int(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return v.TryGetInt32(out var n) ? n : null;
            case JsonValueKind.String:
                return int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null;
            default:
                return null;
        }
    }
}

/// <summary>Compact JSON for storing a game flow: <c>{"periods":5,"points":[[period,elapsed,"clock",home,away],…]}</c>.</summary>
public static class GameFlowJson
{
    public static string Serialize(GameFlow flow)
    {
        var sb = new StringBuilder();
        sb.Append("{\"periods\":").Append(flow.Periods.ToString(CultureInfo.InvariantCulture)).Append(",\"points\":[");
        for (var i = 0; i < flow.Points.Count; i++)
        {
            var p = flow.Points[i];
            if (i > 0) sb.Append(',');
            sb.Append('[')
              .Append(p.Period.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Elapsed.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append('"' + JsonEncodedText.Encode(p.Clock).ToString() + '"').Append(',')
              .Append(p.Home.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(p.Away.ToString(CultureInfo.InvariantCulture)).Append(']');
        }
        return sb.Append("]}").ToString();
    }

    /// <summary>Returns null on any malformed input; never throws.</summary>
    public static GameFlow? Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("periods", out var periods) || !periods.TryGetInt32(out var nPeriods) || nPeriods < 1
                || !root.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array)
                return null;

            var points = new List<ScorePoint>();
            foreach (var p in pts.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 5) return null;
                var f = p.EnumerateArray().ToArray();
                if (!f[0].TryGetInt32(out var period) || !f[1].TryGetInt32(out var elapsed)
                    || f[2].ValueKind != JsonValueKind.String
                    || !f[3].TryGetInt32(out var home) || !f[4].TryGetInt32(out var away))
                    return null;
                points.Add(new ScorePoint(period, elapsed, f[2].GetString()!, home, away));
            }
            if (points.Count == 0) return null;
            return new GameFlow(points, nPeriods);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
