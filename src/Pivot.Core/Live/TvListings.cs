using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Pivot.Core.Live;

/// <summary>Who shows a game, in ESPN's (American) listings.</summary>
/// <param name="TeamId">The team whose local channel it is; 0 for one that shows the game everywhere.</param>
public sealed record TvChannel(string Name, int TeamId);

/// <summary>
/// The channels of the games to come, from ESPN's scoreboard: one request a day looked at, kept for half an hour. One instance.
/// Nothing but the date is sent, and nothing here throws.
/// </summary>
public sealed class TvListings(Func<DateOnly, CancellationToken, Task<JsonDocument>> fetch, Func<bool> enabled, TimeProvider? time = null)
{
    private const string Url = "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/scoreboard?dates=";
    private const string LeaguePass = "NBA League Pass";
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<DateOnly, (DateTimeOffset At, Task<IReadOnlyDictionary<(int, int), IReadOnlyList<TvChannel>>> Games)> _days = new();

    public static async Task<JsonDocument> GetAsync(HttpClient http, DateOnly day, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await http.GetAsync(Url + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
    }

    /// <summary>The game's channels, the national ones first; empty when nobody says or ESPN can't be asked.</summary>
    public async Task<IReadOnlyList<TvChannel>> ForAsync(DateOnly day, int awayTeamId, int homeTeamId)
    {
        if (!enabled()) return [];
        var now = _time.GetUtcNow();
        if (!_days.TryGetValue(day, out var known) || now - known.At > Fresh || known.Games is { IsCompletedSuccessfully: true, Result.Count: 0 })
            _days[day] = known = (now, FetchAsync(day));
        var games = await known.Games.ConfigureAwait(false);
        // On a neutral court the two sources can disagree on who is at home.
        return games.GetValueOrDefault((awayTeamId, homeTeamId)) ?? games.GetValueOrDefault((homeTeamId, awayTeamId)) ?? [];
    }

    private async Task<IReadOnlyDictionary<(int, int), IReadOnlyList<TvChannel>>> FetchAsync(DateOnly day)
    {
        try
        {
            using var doc = await fetch(day, CancellationToken.None).ConfigureAwait(false);
            return Parse(doc.RootElement);
        }
        catch (Exception) { return new Dictionary<(int, int), IReadOnlyList<TvChannel>>(); }
    }

    /// <summary>Each game's channels by its away and home team.</summary>
    public static IReadOnlyDictionary<(int Away, int Home), IReadOnlyList<TvChannel>> Parse(JsonElement root)
    {
        var games = new Dictionary<(int, int), IReadOnlyList<TvChannel>>();
        foreach (var e in EspnScoreboard.Items(root, "events"))
            foreach (var c in EspnScoreboard.Items(e, "competitions").Take(1))
            {
                int home = 0, away = 0;
                foreach (var side in EspnScoreboard.Items(c, "competitors"))
                {
                    var id = EspnScoreboard.TeamId(EspnScoreboard.Text(side, "id")) ?? 0;
                    if (EspnScoreboard.Text(side, "homeAway") == "home") home = id;
                    else away = id;
                }
                if (home == 0 || away == 0) continue;
                var channels = new List<TvChannel>();
                foreach (var b in EspnScoreboard.Items(c, "broadcasts"))
                {
                    var team = EspnScoreboard.Text(b, "market") switch { "home" => home, "away" => away, _ => 0 };
                    foreach (var n in EspnScoreboard.Items(b, "names"))
                        if (n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } name) channels.Add(new TvChannel(name, name == LeaguePass ? 0 : team)); // listed as the away team's, but it has every game
                }
                games[(away, home)] = channels.Distinct().OrderBy(ch => ch.TeamId == 0 ? 0 : 1).ToList();
            }
        return games;
    }

    /// <summary>"NBA TV · MNMT (WAS)"; empty without a channel.</summary>
    public static string Text(IReadOnlyList<TvChannel> channels, Func<int, string> abbreviation) =>
        string.Join(" · ", channels.Select(c => c.TeamId == 0 ? c.Name : $"{c.Name} ({abbreviation(c.TeamId)})"));
}
