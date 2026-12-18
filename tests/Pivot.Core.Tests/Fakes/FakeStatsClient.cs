using Pivot.Core.Nba;

namespace Pivot.Core.Tests.Fakes;

/// <summary>Returns fixture tables by endpoint. Records calls; can fail per season, always, or run a callback.</summary>
public sealed class FakeStatsClient : INbaStatsClient
{
    public record Call(string Endpoint, IReadOnlyDictionary<string, string> Parameters)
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

    public Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        var call = new Call(endpoint, new Dictionary<string, string>(parameters));
        lock (Calls) Calls.Add(call); // bio fetches run in parallel on the thread pool
        OnCall?.Invoke(call);
        ct.ThrowIfCancellationRequested();
        if (AlwaysThrow != null) throw AlwaysThrow;
        if (call.Season != null && ThrowForSeason.TryGetValue(call.Season, out var ex)) throw ex;
        if (ThrowWhen?.Invoke(call) is { } thrown) throw thrown;
        if (EmptyWhen?.Invoke(call) == true)
            return Task.FromResult<IReadOnlyList<StatsTable>>([Empty]);

        var fixture = endpoint switch
        {
            "leaguegamelog" => parameters["PlayerOrTeam"] == "T" ? "leaguegamelog_team.json" : "leaguegamelog_player.json",
            "commonallplayers" => "commonallplayers.json",
            "leaguestandingsv3" => "leaguestandingsv3.json",
            "commonplayerinfo" => "commonplayerinfo.json",
            _ => "empty_resultset.json",
        };
        if (endpoint != "commonallplayers" && FixtureOnlyForSeason != null && call.Season != FixtureOnlyForSeason)
            return Task.FromResult<IReadOnlyList<StatsTable>>([]);
        var table = FixtureOverride?.Invoke(fixture) ?? Load(fixture);
        return Task.FromResult<IReadOnlyList<StatsTable>>([table]);
    }

    public static StatsTable Load(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
        return NbaStatsClient.Parse("test", "application/json", File.ReadAllText(path)).Single();
    }
}
