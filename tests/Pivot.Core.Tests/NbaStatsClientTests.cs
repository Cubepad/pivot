using System.Net;
using System.Text.Json;
using Pivot.Core.Nba;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public class NbaStatsClientTests
{
    private const string OneTable =
        """{"resultSets":[{"name":"LeagueGameLog","headers":["GAME_ID","PTS"],"rowSet":[["0022500001",112]]}]}""";

    private sealed class FakeTime : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan t) => _ticks += t.Ticks;
    }

    private sealed class Rig
    {
        public FakeHandler Handler { get; } = new();
        public FakeTime Time { get; } = new();
        public List<TimeSpan> Delays { get; } = new();
        public bool AdvanceOnDelay { get; set; } = true;
        public NbaStatsClient Client { get; }

        public Rig()
        {
            Client = new NbaStatsClient(new HttpClient(Handler), TimeSpan.FromMilliseconds(700), (t, ct) =>
            {
                Delays.Add(t);
                if (AdvanceOnDelay) Time.Advance(t);
                return Task.CompletedTask;
            }, Time);
        }
    }

    private static readonly IReadOnlyDictionary<string, string> NoParams = new Dictionary<string, string>();

    [Fact]
    public async Task Sends_browser_like_headers()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable);
        var p = new Dictionary<string, string>
        {
            ["Season"] = "2025-26",
            ["SeasonType"] = "Regular Season",
            ["LeagueID"] = "00",
        };

        await rig.Client.GetAsync("leaguegamelog", p, CancellationToken.None);

        var req = Assert.Single(rig.Handler.Requests);
        Assert.Equal("https://stats.nba.com/stats/leaguegamelog?Season=2025-26&SeasonType=Regular%20Season&LeagueID=00",
            req.Url.AbsoluteUri);
        Assert.Contains("Chrome", req.Headers["User-Agent"]);
        Assert.Equal("https://www.nba.com/", req.Headers["Referer"]);
        Assert.Equal("https://www.nba.com", req.Headers["Origin"]);
        Assert.Contains("application/json", req.Headers["Accept"]);
    }

    [Fact]
    public async Task Parses_resultSets_into_tables()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable);

        var tables = await rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None);

        var t = Assert.Single(tables);
        Assert.Equal("LeagueGameLog", t.Name);
        Assert.Equal(new[] { "GAME_ID", "PTS" }, t.Headers);
        var row = Assert.Single(t.Rows);
        Assert.Equal(112, t.Get<int>(row, "PTS"));
        Assert.Equal("0022500001", t.Get<string>(row, "GAME_ID"));
    }

    [Fact]
    public async Task Parses_single_resultSet_object_form()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK,
            """{"resultSet":{"name":"CommonAllPlayers","headers":["FROM_YEAR","X"],"rowSet":[["1996",null]]}}""");

        var tables = await rig.Client.GetAsync("commonallplayers", NoParams, CancellationToken.None);

        var t = Assert.Single(tables);
        Assert.Equal("CommonAllPlayers", t.Name);
        var row = t.Rows[0];
        Assert.Equal(1996, t.Get<int>(row, "FROM_YEAR"));
        Assert.Null(t.Get<int?>(row, "X"));
        Assert.Throws<NbaApiException>(() => t.Get<int>(row, "X"));
    }

    [Fact]
    public async Task Get_converts_numbers_between_types()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK,
            """{"resultSets":[{"name":"T","headers":["A","B","C"],"rowSet":[[112.0,3.5,1]]}]}""");
        var t = (await rig.Client.GetAsync("t", NoParams, CancellationToken.None))[0];
        var row = t.Rows[0];

        Assert.Equal(112, t.Get<int>(row, "A"));
        Assert.Equal(112L, t.Get<long>(row, "A"));
        Assert.Equal(3.5, t.Get<double>(row, "B"));
        Assert.Equal("3.5", t.Get<string>(row, "B"));
        Assert.True(t.Get<bool>(row, "C"));
        Assert.Throws<NbaApiException>(() => t.Get<int>(row, "B"));
    }

    [Fact]
    public async Task Retries_429_with_backoff_then_succeeds()
    {
        var rig = new Rig();
        rig.Handler.Enqueue((HttpStatusCode)429, "").Enqueue((HttpStatusCode)429, "").Enqueue(HttpStatusCode.OK, OneTable);

        var tables = await rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None);

        Assert.Equal(112, tables[0].Get<int>(tables[0].Rows[0], "PTS"));
        Assert.Equal(3, rig.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4) }, rig.Delays);
    }

    [Fact]
    public async Task Throws_after_three_retries()
    {
        var rig = new Rig();
        for (var i = 0; i < 4; i++) rig.Handler.Enqueue(HttpStatusCode.ServiceUnavailable, "");

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None));

        Assert.Equal(503, ex.StatusCode);
        Assert.Equal(4, rig.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) }, rig.Delays);
    }

    [Fact]
    public async Task Forbidden_is_not_retried()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.Forbidden, "denied");

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None));

        Assert.Equal(403, ex.StatusCode);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public async Task Html_response_throws_NbaApiException()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, "<html>", "text/html");

        await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None));
    }

    [Fact]
    public async Task Missing_column_names_the_column()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable);
        var t = (await rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None))[0];

        var ex = Assert.Throws<NbaApiException>(() => t.Get<int>(t.Rows[0], "REB"));
        Assert.Contains("REB", ex.Message);
    }

    [Fact]
    public async Task Paces_requests()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable).Enqueue(HttpStatusCode.OK, OneTable);

        await rig.Client.GetAsync("a", NoParams, CancellationToken.None);
        await rig.Client.GetAsync("b", NoParams, CancellationToken.None);

        Assert.Equal(2, rig.Handler.Requests.Count);
        Assert.Contains(rig.Delays, d => d >= TimeSpan.FromMilliseconds(700));
    }

    [Fact]
    public async Task Retries_HttpRequestException_then_throws_with_null_status()
    {
        var rig = new Rig();
        for (var i = 0; i < 4; i++) rig.Handler.EnqueueException(new HttpRequestException("boom"));

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None));

        Assert.Null(ex.StatusCode);
        Assert.IsType<HttpRequestException>(ex.InnerException);
        Assert.Equal(4, rig.Handler.Requests.Count);
        Assert.Equal(3, rig.Delays.Count);
    }

    [Fact]
    public async Task Retries_timeout_when_caller_not_cancelled()
    {
        var rig = new Rig();
        rig.Handler.EnqueueException(new TaskCanceledException("timeout")).Enqueue(HttpStatusCode.OK, OneTable);

        var tables = await rig.Client.GetAsync("leaguegamelog", NoParams, CancellationToken.None);

        Assert.Single(tables);
        Assert.Equal(2, rig.Handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2) }, rig.Delays);
    }

    [Fact]
    public async Task Caller_cancellation_propagates_unwrapped_and_is_not_retried()
    {
        var rig = new Rig();
        using var cts = new CancellationTokenSource();
        // The gate is acquired; the caller cancels while the request is in flight.
        rig.Handler.EnqueueFactory(() =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var ex = await Record.ExceptionAsync(() => rig.Client.GetAsync("leaguegamelog", NoParams, cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ex);
        Assert.IsNotType<NbaApiException>(ex);
        Assert.Single(rig.Handler.Requests);
        Assert.Empty(rig.Delays);
    }

    [Fact]
    public async Task Gate_is_released_after_a_failure()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.Forbidden, "").Enqueue(HttpStatusCode.OK, OneTable);

        await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("a", NoParams, CancellationToken.None));
        var tables = await rig.Client.GetAsync("b", NoParams, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(tables);
    }

    [Fact]
    public async Task Pacing_waits_only_the_remaining_interval()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable).Enqueue(HttpStatusCode.OK, OneTable);

        await rig.Client.GetAsync("a", NoParams, CancellationToken.None);
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await rig.Client.GetAsync("b", NoParams, CancellationToken.None);

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(200) }, rig.Delays);
    }

    [Fact]
    public async Task Pacing_applies_to_retry_attempts()
    {
        var rig = new Rig { AdvanceOnDelay = false };
        rig.Handler.Enqueue(HttpStatusCode.ServiceUnavailable, "").Enqueue(HttpStatusCode.OK, OneTable);

        await rig.Client.GetAsync("a", NoParams, CancellationToken.None);

        // backoff, then the pacing wait before the retry attempt (clock never moved)
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(700) }, rig.Delays);
    }

    private const string V3Body = """{"game":{"gameId":"0022500001","actions":[{"scoreHome":"","scoreAway":"3"}]}}""";

    [Fact]
    public async Task Get_json_returns_root_for_v3_shape()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, V3Body);

        var root = await rig.Client.GetJsonAsync("playbyplayv3", new Dictionary<string, string> { ["GameID"] = "0022500001" }, CancellationToken.None);

        Assert.Equal("0022500001", root.GetProperty("game").GetProperty("gameId").GetString());
        Assert.Equal(1, root.GetProperty("game").GetProperty("actions").GetArrayLength());
        Assert.Equal("https://stats.nba.com/stats/playbyplayv3?GameID=0022500001", Assert.Single(rig.Handler.Requests).Url.AbsoluteUri);
    }

    [Fact]
    public async Task Get_json_shares_pacing_with_get_async()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable).Enqueue(HttpStatusCode.OK, V3Body).Enqueue(HttpStatusCode.OK, OneTable);

        await rig.Client.GetAsync("a", NoParams, CancellationToken.None);
        rig.Time.Advance(TimeSpan.FromMilliseconds(500));
        await rig.Client.GetJsonAsync("b", NoParams, CancellationToken.None);
        rig.Time.Advance(TimeSpan.FromMilliseconds(100));
        await rig.Client.GetAsync("c", NoParams, CancellationToken.None);

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(600) }, rig.Delays);
    }

    [Fact]
    public async Task Get_json_retries_and_throws_like_get_async()
    {
        var rig = new Rig();
        rig.Handler.Enqueue((HttpStatusCode)429, "").Enqueue(HttpStatusCode.OK, V3Body);
        var root = await rig.Client.GetJsonAsync("x", NoParams, CancellationToken.None);
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2) }, rig.Delays);

        var rig2 = new Rig();
        for (var i = 0; i < 4; i++) rig2.Handler.Enqueue(HttpStatusCode.ServiceUnavailable, "");
        var ex = await Assert.ThrowsAsync<NbaApiException>(() => rig2.Client.GetJsonAsync("x", NoParams, CancellationToken.None));
        Assert.Equal(503, ex.StatusCode);
        Assert.Equal(4, rig2.Handler.Requests.Count);

        var rig3 = new Rig();
        rig3.Handler.Enqueue(HttpStatusCode.Forbidden, "");
        var ex3 = await Assert.ThrowsAsync<NbaApiException>(() => rig3.Client.GetJsonAsync("x", NoParams, CancellationToken.None));
        Assert.Equal(403, ex3.StatusCode);
        Assert.Single(rig3.Handler.Requests);

        var rig4 = new Rig();
        rig4.Handler.Enqueue(HttpStatusCode.OK, "{not json");
        var ex4 = await Assert.ThrowsAsync<NbaApiException>(() => rig4.Client.GetJsonAsync("x", NoParams, CancellationToken.None));
        Assert.Contains("invalid JSON", ex4.Message);
    }

    [Fact]
    public async Task Get_json_rejects_html()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, "<html>", "text/html");

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetJsonAsync("playbyplayv3", NoParams, CancellationToken.None));
        Assert.Contains("HTML instead of JSON", ex.Message);
    }
    [Fact]
    public async Task Single_attempt_does_not_retry_a_503()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.ServiceUnavailable, "").Enqueue(HttpStatusCode.OK, OneTable);

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetAsync("x", NoParams, CancellationToken.None, RequestOptions.OnDemand));

        Assert.Equal(503, ex.StatusCode);
        Assert.False(ex.IsConnectionFailure);
        Assert.Single(rig.Handler.Requests);
        Assert.Empty(rig.Delays);
    }

    [Fact]
    public async Task Single_attempt_json_does_not_retry_a_network_error()
    {
        var rig = new Rig();
        rig.Handler.EnqueueException(new HttpRequestException("no route")).Enqueue(HttpStatusCode.OK, V3Body);

        var ex = await Assert.ThrowsAsync<NbaApiException>(() =>
            rig.Client.GetJsonAsync("x", NoParams, CancellationToken.None, RequestOptions.OnDemand));

        Assert.Null(ex.StatusCode);
        Assert.True(ex.IsConnectionFailure);
        Assert.Single(rig.Handler.Requests);
        Assert.Empty(rig.Delays);
    }

    [Fact]
    public async Task Single_attempt_still_paces()
    {
        var rig = new Rig();
        rig.Handler.Enqueue(HttpStatusCode.OK, OneTable).Enqueue(HttpStatusCode.OK, V3Body);

        await rig.Client.GetAsync("a", NoParams, CancellationToken.None);
        await rig.Client.GetJsonAsync("b", NoParams, CancellationToken.None, RequestOptions.OnDemand);

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(700) }, rig.Delays);
    }

    [Fact]
    public async Task Request_timeout_option_maps_to_a_connection_failure()
    {
        var rig = new Rig();
        rig.Handler.EnqueueHang();

        var ex = await Assert.ThrowsAsync<NbaApiException>(() => rig.Client.GetJsonAsync("x", NoParams,
            CancellationToken.None, new RequestOptions(MaxAttempts: 1, Timeout: TimeSpan.FromMilliseconds(50))));

        Assert.Null(ex.StatusCode);
        Assert.True(ex.IsConnectionFailure);
        Assert.Contains("timed out", ex.Message);
        Assert.Single(rig.Handler.Requests);
    }

    [Fact]
    public void On_demand_is_one_attempt_with_a_short_wait_and_default_keeps_retries()
    {
        Assert.Equal(1, RequestOptions.OnDemand.MaxAttempts);
        Assert.Equal(TimeSpan.FromSeconds(10), RequestOptions.OnDemand.Timeout);
        Assert.Equal(4, RequestOptions.Default.MaxAttempts);
        Assert.Null(RequestOptions.Default.Timeout);
    }

    [Fact]
    public void Response_problems_are_not_connection_failures()
    {
        Assert.False(new NbaApiException("x returned HTML instead of JSON").IsConnectionFailure);
        Assert.False(new NbaApiException("x returned invalid JSON", null, new JsonException()).IsConnectionFailure);
        Assert.False(new NbaApiException("HTTP 500", 500).IsConnectionFailure);
        Assert.True(new NbaApiException("timed out", null, new TaskCanceledException()).IsConnectionFailure);
        Assert.True(new NbaApiException("network", null, new HttpRequestException()).IsConnectionFailure);
    }
}
