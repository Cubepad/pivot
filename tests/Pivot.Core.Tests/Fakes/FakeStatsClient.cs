using System.Text.Json;
using Pivot.Core.Nba;

namespace Pivot.Core.Tests.Fakes;

/// <summary>Returns fixture tables by endpoint. Records calls; can fail per season, always, or run a callback.</summary>
public sealed class FakeStatsClient : INbaStatsClient
{
    public record Call(string Endpoint, IReadOnlyDictionary<string, string> Parameters, RequestOptions? Options = null)
    {
        public string? Season => Parameters.GetValueOrDefault("Season");
        public string? SeasonType => Parameters.GetValueOrDefault("SeasonType");
    }

    private static readonly StatsTable Empty = new("LeagueGameLog", [], []);

    public List<Call> Calls { get; } = [];
    public Exception? AlwaysThrow { get; set; }
    public Dictionary<string, Exception> ThrowForSeason { get; } = new();
    /// <summary>When set, only this season gets fixture log data; other seasons get empty tables.</summary>
    public string? FixtureOnlyForSeason { get; set; }
    public Action<Call>? OnCall { get; set; }
    public Func<string, StatsTable?>? FixtureOverride { get; set; }
    /// <summary>Returns an exception to throw for a call, or null to answer normally.</summary>
    public Func<Call, Exception?>? ThrowWhen { get; set; }
    /// <summary>Calls matching this get a result set with no rows.</summary>
    public Func<Call, bool>? EmptyWhen { get; set; }
    /// <summary>Returns the result sets to answer a GetAsync call with, or null to answer normally.</summary>
    public Func<Call, IReadOnlyList<StatsTable>?>? TablesWhen { get; set; }

    private readonly Dictionary<string, string> _json = new();
    private readonly Dictionary<string, int> _jsonCalls = new();
    /// <summary>When set, GetJsonAsync awaits this before answering (a gate knob).</summary>
    public Task? JsonGate { get; set; }
    /// <summary>When set, GetJsonAsync awaits this delay before answering.</summary>
    public TimeSpan JsonDelay { get; set; }

    /// <summary>Maps an endpoint to a JSON fixture file (under Fixtures) for GetJsonAsync.</summary>
    public FakeStatsClient MapJson(string endpoint, string fixtureFile)
        => MapJsonText(endpoint, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureFile)));

    /// <summary>Maps an endpoint to in-memory JSON for GetJsonAsync.</summary>
    public FakeStatsClient MapJsonText(string endpoint, string json)
    {
        _json[endpoint] = json;
        return this;
    }

    /// <summary>Number of GetJsonAsync calls made for the endpoint.</summary>
    public int JsonCallCount(string endpoint) { lock (Calls) return _jsonCalls.GetValueOrDefault(endpoint); }

    public async Task<JsonElement> GetJsonAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
        RequestOptions? options = null)
    {
        var call = new Call(endpoint, new Dictionary<string, string>(parameters), options);
        lock (Calls)
        {
            Calls.Add(call);
            _jsonCalls[endpoint] = _jsonCalls.GetValueOrDefault(endpoint) + 1;
        }
        OnCall?.Invoke(call);
        ct.ThrowIfCancellationRequested();
        if (JsonGate != null) await JsonGate;
        if (JsonDelay > TimeSpan.Zero) await Task.Delay(JsonDelay, ct);
        if (AlwaysThrow != null) throw AlwaysThrow;
        if (ThrowWhen?.Invoke(call) is { } thrown) throw thrown;
        if (!_json.TryGetValue(endpoint, out var json))
            throw new NbaApiException($"FakeStatsClient: no JSON mapped for {endpoint}");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    public Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
        RequestOptions? options = null)
    {
        var call = new Call(endpoint, new Dictionary<string, string>(parameters), options);
        lock (Calls) Calls.Add(call); // bio fetches run in parallel on the thread pool
        OnCall?.Invoke(call);
        ct.ThrowIfCancellationRequested();
        if (AlwaysThrow != null) throw AlwaysThrow;
        if (call.Season != null && ThrowForSeason.TryGetValue(call.Season, out var ex)) throw ex;
        if (ThrowWhen?.Invoke(call) is { } thrown) throw thrown;
        if (TablesWhen?.Invoke(call) is { } tables) return Task.FromResult(tables);
        if (EmptyWhen?.Invoke(call) == true)
            return Task.FromResult<IReadOnlyList<StatsTable>>([Empty]);

        var fixture = endpoint switch
        {
            "leaguegamelog" => parameters["PlayerOrTeam"] == "T" ? "leaguegamelog_team.json" : "leaguegamelog_player.json",
            "commonallplayers" => "commonallplayers.json",
            "leaguestandingsv3" => "leaguestandingsv3.json",
            "commonplayerinfo" => "commonplayerinfo.json",
            "playbyplayv2" => "playbyplayv2.json",
            "boxscoretraditionalv2" => "boxscoretraditionalv2.json",
            _ => "empty_resultset.json",
        };
        if (endpoint != "commonallplayers" && FixtureOnlyForSeason != null && call.Season != FixtureOnlyForSeason)
            return Task.FromResult<IReadOnlyList<StatsTable>>([]);
        if (endpoint is "playbyplayv2" or "boxscoretraditionalv2") // multi-result-set fixtures: return them all
            return Task.FromResult<IReadOnlyList<StatsTable>>(NbaStatsClient.Parse("test", "application/json",
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture))));
        var table = FixtureOverride?.Invoke(fixture) ?? Load(fixture);
        return Task.FromResult<IReadOnlyList<StatsTable>>([table]);
    }

    public static StatsTable Load(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
        return NbaStatsClient.Parse("test", "application/json", File.ReadAllText(path)).Single();
    }
}
