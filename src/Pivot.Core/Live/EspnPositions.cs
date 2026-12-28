using System.Text.Json;

namespace Pivot.Core.Live;

/// <summary>Every player with a game this season and the one position ESPN has them at, in one answer. NBA.com lists many at two.</summary>
public static class EspnPositions
{
    private const string Url = "https://site.web.api.espn.com/apis/common/v3/sports/basketball/nba/statistics/byathlete?isqualified=false&limit=1000";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>"G", "F" or "C" by <see cref="EspnSummary.NameKey"/>. Throws when ESPN can't be reached, refuses, or sends no JSON.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> GetAsync(HttpClient http, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(body, default, limit.Token).ConfigureAwait(false);
        return Parse(doc.RootElement);
    }

    /// <summary>Two players of the same name are left out, as is a position Pivot doesn't know; nothing here throws for odd data.</summary>
    public static IReadOnlyDictionary<string, string> Parse(JsonElement root) => EspnScoreboard.Items(root, "athletes")
        .Select(a => EspnScoreboard.Property(a, "athlete")).OfType<JsonElement>()
        .Select(a => (Name: EspnScoreboard.Text(a, "displayName"), Position: EspnScoreboard.Property(a, "position") is { } p ? EspnScoreboard.Text(p, "abbreviation") : null))
        .Where(a => a.Name is { Length: > 0 })
        .GroupBy(a => EspnSummary.NameKey(a.Name!)).Where(g => g.Count() == 1 && g.First().Position is { Length: > 0 } p && p[^1] is 'G' or 'F' or 'C')
        .ToDictionary(g => g.Key, g => g.First().Position![^1..]); // "PG" is a G too
}
