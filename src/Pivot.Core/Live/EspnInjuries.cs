using System.Globalization;
using System.Text.Json;
using Pivot.Core.Injuries;

namespace Pivot.Core.Live;

/// <summary>ESPN's list of everyone who is hurt or away, in one answer. Players are only named: every id is 0. Nothing is sent with the request.</summary>
public static class EspnInjuries
{
    private const string Url = "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/injuries";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Throws when ESPN can't be reached, refuses, or sends something else than its list.</summary>
    public static async Task<IReadOnlyList<Injury>> GetAsync(HttpClient http, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(body, default, limit.Token).ConfigureAwait(false);
        return Parse(doc.RootElement) ?? throw new JsonException("ESPN's injury list isn't one.");
    }

    /// <summary>Null when there is no list, which says nothing about who is hurt. A line that can't be read is left out.</summary>
    public static IReadOnlyList<Injury>? Parse(JsonElement root)
    {
        if (EspnScoreboard.Property(root, "injuries") is not { ValueKind: JsonValueKind.Array }) return null;
        var list = new List<Injury>();
        foreach (var team in EspnScoreboard.Items(root, "injuries"))
        {
            if (EspnScoreboard.TeamId(EspnScoreboard.Text(team, "id")) is not { } teamId) continue;
            foreach (var i in EspnScoreboard.Items(team, "injuries"))
            {
                if (EspnScoreboard.Property(i, "athlete") is not { } athlete || EspnScoreboard.Text(athlete, "displayName") is not { Length: > 0 } name
                    || EspnScoreboard.Text(i, "status") is not { Length: > 0 } status) continue;
                var details = EspnScoreboard.Property(i, "details") ?? default;
                string Word(string key) => EspnScoreboard.Text(details, key) is { } w && !w.Equals("Not Specified", StringComparison.OrdinalIgnoreCase) && !w.Equals("Other", StringComparison.OrdinalIgnoreCase) ? w.Trim() : "";
                // The status only says "Out": that it is for the season is in the note for fantasy players.
                if (EspnScoreboard.Property(details, "fantasyStatus") is { } fantasy && EspnScoreboard.Text(fantasy, "description") == "OFS") status = Injury.ForTheSeason;
                list.Add(new Injury(0, name, teamId, status, Word("type"), Word("detail"), Word("side"),
                    DateOnly.TryParseExact(EspnScoreboard.Text(details, "returnDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var back) ? back : null,
                    DateTimeOffset.TryParse(EspnScoreboard.Text(i, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null));
            }
        }
        return list;
    }
}
