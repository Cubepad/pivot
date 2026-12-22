using System.Globalization;
using System.Net;
using System.Text.Json;
using Pivot.Core.Games;

namespace Pivot.Core.Live;

/// <summary>A game on ESPN's scoreboard, with NBA.com's team ids.</summary>
public sealed record ScoreboardGame(int AwayTeamId, int HomeTeamId, int AwayPts, int HomePts, bool IsFinal, string Text);

/// <summary>
/// ESPN's public NBA scoreboard: a whole day in one answer, seconds behind play. NBA.com's own scoreboard trails by minutes,
/// so it is only used for results. Nothing but the date is sent.
/// </summary>
public static class EspnScoreboard
{
    private const string Url = "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/scoreboard?dates=";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>ESPN's team ids to NBA.com's.</summary>
    private static readonly Dictionary<string, int> Teams = new()
    {
        ["1"] = 1610612737, ["2"] = 1610612738, ["3"] = 1610612740, ["4"] = 1610612741, ["5"] = 1610612739, // ATL BOS NOP CHI CLE
        ["6"] = 1610612742, ["7"] = 1610612743, ["8"] = 1610612765, ["9"] = 1610612744, ["10"] = 1610612745, // DAL DEN DET GSW HOU
        ["11"] = 1610612754, ["12"] = 1610612746, ["13"] = 1610612747, ["14"] = 1610612748, ["15"] = 1610612749, // IND LAC LAL MIA MIL
        ["16"] = 1610612750, ["17"] = 1610612751, ["18"] = 1610612752, ["19"] = 1610612753, ["20"] = 1610612755, // MIN BKN NYK ORL PHI
        ["21"] = 1610612756, ["22"] = 1610612757, ["23"] = 1610612758, ["24"] = 1610612759, ["25"] = 1610612760, // PHX POR SAC SAS OKC
        ["26"] = 1610612762, ["27"] = 1610612764, ["28"] = 1610612761, ["29"] = 1610612763, ["30"] = 1610612766, // UTA WAS TOR MEM CHA
    };

    /// <summary>The games of an Eastern day that have tipped off. Throws when ESPN can't be reached, refuses, or sends no JSON.</summary>
    public static async Task<IReadOnlyList<ScoreboardGame>> GetAsync(HttpClient http, DateOnly day, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        using var response = await http.GetAsync(Url + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
        return Parse(doc.RootElement);
    }

    /// <summary>A game that hasn't started, was called off, or can't be read is left out; nothing here throws for odd data.</summary>
    public static IReadOnlyList<ScoreboardGame> Parse(JsonElement root)
    {
        var result = new List<ScoreboardGame>();
        foreach (var e in Items(root, "events"))
            if (Game(e) is { } game) result.Add(game);
        return result;
    }

    /// <summary>403 and 429: ESPN is asking for fewer requests.</summary>
    public static bool IsRefusal(Exception ex) =>
        ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests };

    private static ScoreboardGame? Game(JsonElement e)
    {
        if (Property(e, "status") is not { } status || Property(status, "type") is not { } type) return null;
        var final = Property(type, "completed") is { ValueKind: JsonValueKind.True };
        if (!final && Text(type, "state") != "in") return null; // "post" without "completed" is a postponed game
        if (Number(status, "period") is not { } p || p < 1) return null;
        var period = (int)p;

        (int Team, int Pts)? home = null, away = null;
        foreach (var c in Items(Items(e, "competitions").FirstOrDefault(), "competitors"))
        {
            if (!Teams.TryGetValue(Text(c, "id") ?? "", out var team)
                || !int.TryParse(Text(c, "score"), NumberStyles.None, CultureInfo.InvariantCulture, out var pts)) return null;
            if (Text(c, "homeAway") == "home") home = (team, pts);
            else away = (team, pts);
        }
        if (home is not { } h || away is not { } a) return null;

        string text;
        if (final) text = period > 4 ? "Final/OT" : "Final";
        else if (Text(type, "name") == "STATUS_HALFTIME") text = "Half-time";
        else if (Number(status, "clock") is not { } clock) text = Clock.PeriodLabel(period);
        else if (clock > 0) text = $"{Clock.PeriodLabel(period)} {Clock.Format((int)clock)}";
        else text = period == 2 ? "Half-time" : $"End of {Clock.PeriodLabel(period)}";
        return new ScoreboardGame(a.Team, h.Team, a.Pts, h.Pts, final, text);
    }

    private static JsonElement? Property(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    private static string? Text(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static double? Number(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var n) ? n : null;
}
