using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Sync;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class SyncServiceTests : IDisposable
{
    private DateOnly _today = new(2026, 12, 17);
    private readonly Clock _clock = new() { Now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero) };
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-sync-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();

    public SyncServiceTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = new PivotDb(_cs);
        db.Migrate();
        _client.MapJson("scheduleleaguev2", "scheduleleaguev2.json");
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private SyncService Service() => new(_client, () => new PivotDb(_cs), () => _today, _clock);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private void SetState(string season, string type, DateTimeOffset completedAt)
    {
        using var db = new PivotDb(_cs);
        db.SetSyncState(new SeasonSyncState(season, type, completedAt, null));
    }

    private int LogCalls(string season, string type) =>
        _client.Calls.Count(c => c.Endpoint == "leaguegamelog" && c.Season == season && c.SeasonType == type);

    private Task Run(List<SyncProgress>? reports = null, CancellationToken ct = default) =>
        Service().RunAsync(reports == null ? null : new ListProgress(reports), ct);

    private SeasonSyncState? State(string season, string type)
    {
        using var db = new PivotDb(_cs);
        return db.GetSyncState(season, type);
    }

    private long Count(string table)
    {
        using var db = new PivotDb(_cs);
        return (long)db.Scalar($"SELECT COUNT(*) FROM {table}")!;
    }

    private sealed class ListProgress(List<SyncProgress> list) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value) => list.Add(value);
    }

    [Fact]
    public async Task Syncs_newest_season_first()
    {
        await Run();

        var first = _client.Calls.First(c => c.Endpoint == "leaguegamelog");
        Assert.Equal("2026-27", first.Season);
        Assert.Equal("commonallplayers", _client.Calls[0].Endpoint);
        Assert.NotNull(State("1946-47", "Playoffs")?.CompletedAt);
        Assert.True(Count("players") > 0);
    }

    [Fact]
    public async Task Skips_completed_past_seasons()
    {
        await Run();
        _client.Calls.Clear();

        await Run();

        var logSeasons = _client.Calls.Where(c => c.Endpoint is "leaguegamelog" or "scheduleleaguev2").Select(c => c.Season).Distinct().ToList();
        Assert.Equal(["2026-27"], logSeasons);
        Assert.Equal(4, _client.Calls.Count(c => c.Season == "2026-27" && c.Endpoint == "leaguegamelog" && c.SeasonType != "IST"));
    }

    [Fact]
    public async Task Failure_in_one_season_does_not_stop_others()
    {
        // Logs only: standings succeed between the two failures, so the run never sees 3 in a row.
        _client.ThrowWhen = c => c.Endpoint == "leaguegamelog" && c.Season == "2010-11"
            ? new NbaApiException("Forbidden", 403) : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        foreach (var type in new[] { "Regular Season", "Playoffs" })
        {
            var bad = State("2010-11", type)!;
            Assert.Contains("403", bad.LastError);
            Assert.Null(bad.CompletedAt);
            Assert.NotNull(State("2009-10", type)?.CompletedAt);
            Assert.Contains(reports, r => r.Season == "2010-11" && r.SeasonType == type && r.Error?.Contains("403") == true);
        }
        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
        Assert.Equal(new SyncProgress("2026-27", "Regular Season", 0, 162, null), reports.First(r => r.Season == "2026-27"));
    }

    [Fact]
    public async Task Cancelled_mid_season_leaves_season_incomplete()
    {
        using var cts = new CancellationTokenSource();
        _client.OnCall = c =>
        {
            if (c.Endpoint == "leaguegamelog" && c.Season == "2026-27" && c.Parameters["PlayerOrTeam"] == "P")
                cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(ct: cts.Token));

        Assert.Null(State("2026-27", "Regular Season")?.CompletedAt);
        Assert.Equal(0, Count("player_game_lines"));
        Assert.Equal(0, Count("team_game_lines"));
    }

    [Fact]
    public async Task Never_throws_when_offline()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Contains(reports, r => r.Season == "players" && r.Error == "offline");
        Assert.Contains(reports, r => r.Season == "2026-27" && r.Error == "offline");
        Assert.Equal(0, Count("games"));
        // players, the 2026-27 schedule, 2026-27 logs: three units, one call each, then give up.
        Assert.Equal(3, _client.Calls.Count);
        Assert.Equal(new SyncProgress("", "", 1, 162, Unreachable), reports[^1]);
        Assert.DoesNotContain(reports, r => r.Season == "" && r.Error == null);
    }

    private const string Unreachable = "NBA.com unreachable — will retry next launch";

    [Fact]
    public async Task Reports_players_step_before_fetching_players()
    {
        var reports = new List<SyncProgress>();
        var reportedBeforeFetch = -1;
        _client.OnCall = c => { if (c.Endpoint == "commonallplayers") reportedBeforeFetch = reports.Count; };

        await Run(reports);

        Assert.Equal(1, reportedBeforeFetch);
        Assert.Equal(new SyncProgress("players", "", 0, 162, null), reports[0]);
    }

    [Fact]
    public async Task Two_transport_failures_then_success_keeps_going()
    {
        var n = 0;
        _client.ThrowWhen = _ => ++n <= 2 ? new NbaApiException("HTTP 503 from x", 503) : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
        Assert.NotNull(State("1946-47", "Playoffs")?.CompletedAt);
    }

    [Fact]
    public async Task Transport_failures_separated_by_successes_never_stop_the_run()
    {
        _client.ThrowWhen = c => c.Endpoint == "leaguegamelog" && c.SeasonType == "Regular Season"
            ? new HttpRequestException("reset") : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
        Assert.Equal(81, reports.Count(r => r.SeasonType == "Regular Season" && r.Error == "reset"));
    }

    [Fact]
    public async Task Data_errors_never_stop_the_run()
    {
        _client.ThrowWhen = c => c.Endpoint != "commonallplayers" ? new FormatException("bad number") : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
        Assert.DoesNotContain(reports, r => r.Error == Unreachable);
    }

    [Theory]
    [InlineData(429, true)]
    [InlineData(403, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(404, false)]
    public void Http_status_transport_classification(int status, bool expected) =>
        Assert.Equal(expected, SyncService.IsTransport(new NbaApiException($"HTTP {status}", status)));

    [Fact]
    public void Network_errors_and_timeouts_are_transport_but_bad_data_is_not()
    {
        Assert.True(SyncService.IsTransport(new HttpRequestException("offline")));
        Assert.True(SyncService.IsTransport(new NbaApiException("network", null, new HttpRequestException("x"))));
        Assert.True(SyncService.IsTransport(new NbaApiException("timed out", null, new TaskCanceledException())));
        Assert.True(SyncService.IsTransport(new TaskCanceledException("timeout")));
        Assert.False(SyncService.IsTransport(new NbaApiException("Column 'PTS' not found in LeagueGameLog")));
        Assert.False(SyncService.IsTransport(new NbaApiException("x returned invalid JSON", null, new System.Text.Json.JsonException())));
        Assert.False(SyncService.IsTransport(new FormatException("bad")));
        Assert.False(SyncService.IsTransport(new InvalidOperationException("db locked")));
    }

    [Fact]
    public async Task Failed_refresh_keeps_earlier_completion()
    {
        await Run();
        var before = State("2026-27", "Regular Season")!.CompletedAt;
        Assert.NotNull(before);
        _client.ThrowForSeason["2026-27"] = new NbaApiException("Forbidden", 403);

        await Run();

        var after = State("2026-27", "Regular Season")!;
        Assert.Equal(before, after.CompletedAt);
        Assert.Contains("403", after.LastError);
    }

    [Fact]
    public async Task Bad_data_is_recorded_like_an_api_error()
    {
        _client.FixtureOverride = f => f == "leaguegamelog_player.json"
            ? new StatsTable("LeagueGameLog", ["GAME_ID"], [[System.Text.Json.JsonDocument.Parse("\"0022500001\"").RootElement]])
            : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        var s = State("2026-27", "Playoffs")!;
        Assert.Null(s.CompletedAt);
        Assert.False(string.IsNullOrEmpty(s.LastError));
        Assert.Contains(reports, r => r.Season == "2026-27" && r.Error == s.LastError);
        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
    }

    [Fact]
    public async Task Never_throws_when_database_cannot_be_opened()
    {
        var reports = new List<SyncProgress>();
        var svc = new SyncService(_client, () => throw new InvalidOperationException("db locked"), () => _today);

        await svc.RunAsync(new ListProgress(reports), CancellationToken.None);

        Assert.Contains(reports, r => r.Error == "db locked");
    }

    [Fact]
    public async Task Never_throws_when_reading_sync_state_fails()
    {
        var reports = new List<SyncProgress>();
        var n = 0;
        var svc = new SyncService(_client, () =>
        {
            var db = new PivotDb(_cs);
            if (++n == 1) db.Dispose(); // reads on a disposed connection throw
            return db;
        }, () => _today);

        await svc.RunAsync(new ListProgress(reports), CancellationToken.None);

        Assert.Contains(reports, r => r.Error != null);
    }

    [Fact]
    public async Task Past_season_completed_before_its_offseason_is_refetched()
    {
        SetState("2024-25", "Regular Season", new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero));
        SetState("2024-25", "Playoffs", new DateTimeOffset(2025, 6, 30, 23, 59, 0, TimeSpan.Zero));

        await Run();

        Assert.Equal(2, LogCalls("2024-25", "Regular Season"));
        Assert.Equal(2, LogCalls("2024-25", "Playoffs"));
    }

    [Fact]
    public async Task Past_season_completed_after_its_offseason_starts_is_skipped()
    {
        SetState("2024-25", "Regular Season", new DateTimeOffset(2025, 7, 1, 0, 0, 0, TimeSpan.Zero));
        SetState("2024-25", "Playoffs", new DateTimeOffset(2025, 8, 15, 0, 0, 0, TimeSpan.Zero));

        await Run();

        Assert.Equal(0, LogCalls("2024-25", "Regular Season"));
        Assert.Equal(0, LogCalls("2024-25", "Playoffs"));
    }

    [Fact]
    public async Task Empty_current_playoffs_complete_with_no_lines_then_refetch_after_rollover()
    {
        _today = new DateOnly(2026, 5, 1);
        _clock.Now = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        _client.FixtureOnlyForSeason = "2025-26";
        _client.EmptyWhen = c => c.Endpoint == "leaguegamelog" && c.SeasonType == "Playoffs";

        await Run();

        Assert.NotNull(State("2025-26", "Playoffs")?.CompletedAt);
        using (var db = new PivotDb(_cs))
            Assert.Equal(0L, (long)db.Scalar("SELECT COUNT(*) FROM games WHERE season_type = 'Playoffs'")!);

        _today = new DateOnly(2026, 12, 17);
        _clock.Now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        _client.EmptyWhen = null;
        _client.Calls.Clear();

        await Run();

        Assert.Equal(2, LogCalls("2025-26", "Playoffs"));
        Assert.Equal(0, LogCalls("2024-25", "Playoffs"));
    }

    private int StandingsCalls(string season) =>
        _client.Calls.Count(c => c.Endpoint == "leaguestandingsv3" && c.Season == season);

    [Fact]
    public async Task Standings_failure_keeps_the_seasons_game_lines()
    {
        await Run();
        var standingsBefore = State("2026-27", "Standings")!.CompletedAt;
        Assert.NotNull(standingsBefore);
        _client.ThrowWhen = c => c.Endpoint == "leaguestandingsv3" && c.Season == "2026-27"
            ? new NbaApiException("Server error", 500) : null;
        _clock.Now = _clock.Now.AddHours(1);
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Equal(_clock.Now, State("2026-27", "Regular Season")!.CompletedAt);
        Assert.Null(State("2026-27", "Regular Season")!.LastError);
        var standings = State("2026-27", "Standings")!;
        Assert.Equal(standingsBefore, standings.CompletedAt);
        Assert.Contains("500", standings.LastError);
        Assert.True(Count("team_game_lines") > 0);
        Assert.True(Count("player_game_lines") > 0);
        Assert.Contains(reports, r => r == new SyncProgress("2026-27", "Standings", 1, 162, "HTTP 500"));
        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
    }

    [Fact]
    public async Task First_standings_failure_leaves_logs_committed()
    {
        _client.ThrowWhen = c => c.Endpoint == "leaguestandingsv3" && c.Season == "2026-27"
            ? new FormatException("bad standings") : null;

        await Run();

        Assert.NotNull(State("2026-27", "Regular Season")!.CompletedAt);
        Assert.Null(State("2026-27", "Standings")!.CompletedAt);
        Assert.True(Count("team_game_lines") > 0);
    }

    [Fact]
    public async Task Standings_have_their_own_skip_state()
    {
        var final = new DateTimeOffset(2025, 8, 1, 0, 0, 0, TimeSpan.Zero);
        SetState("2024-25", "Regular Season", final);
        SetState("2024-25", "Playoffs", final);
        SetState("2023-24", "Regular Season", final);
        SetState("2023-24", "Playoffs", final);
        SetState("2023-24", "Standings", final);

        await Run();

        Assert.Equal(0, LogCalls("2024-25", "Regular Season"));
        Assert.Equal(1, StandingsCalls("2024-25"));
        Assert.Equal(0, StandingsCalls("2023-24"));
        Assert.NotNull(State("2024-25", "Standings")?.CompletedAt);
        Assert.Equal(1, StandingsCalls("2026-27"));
    }

    [Fact]
    public async Task Positions_are_fetched_with_the_players_at_most_once_a_day_and_a_failure_is_retried()
    {
        int Calls() => _client.Calls.Count(c => c.Endpoint == "playerindex");
        long Stored() { using var db = new PivotDb(_cs); return (long)db.Scalar("SELECT COUNT(*) FROM players WHERE position <> ''")!; }
        int id;
        await Run(); // the fake has no index yet: nothing stored, so it is due again
        using (var db = new PivotDb(_cs)) id = Convert.ToInt32(db.Scalar("SELECT MIN(player_id) FROM players"));
        Assert.Equal((1, 0L), (Calls(), Stored()));

        var row = new[] { System.Text.Json.JsonSerializer.SerializeToElement(id), System.Text.Json.JsonSerializer.SerializeToElement("F-C") };
        var none = new[] { System.Text.Json.JsonSerializer.SerializeToElement(id + 1), System.Text.Json.JsonSerializer.SerializeToElement((string?)null) };
        _client.TablesWhen = c => c.Endpoint == "playerindex" ? [new StatsTable("PlayerIndex", ["PERSON_ID", "POSITION"], [row, none])] : null;
        await Run();
        Assert.Equal((2, 1L), (Calls(), Stored()));
        await Run();
        Assert.Equal(2, Calls());
        _clock.Now += TimeSpan.FromHours(25);
        await Run();
        Assert.Equal((3, 1L), (Calls(), Stored()));
    }

    private int ScheduleCalls() => _client.Calls.Count(c => c.Endpoint == "scheduleleaguev2");

    [Fact]
    public async Task Fetches_the_current_seasons_schedule_once_and_stores_unplayed_games()
    {
        await Run();

        var call = Assert.Single(_client.Calls, c => c.Endpoint == "scheduleleaguev2" && c.Season == "2026-27");
        Assert.Equal("2026-27", call.Season);
        Assert.Equal("00", call.Parameters["LeagueID"]);
        using var db = new PivotDb(_cs);
        var sunday = db.GetGamesOn(new DateOnly(2026, 12, 20));
        Assert.Equal(10, sunday.Count);
        Assert.All(sunday, g => Assert.Null(g.HomePts));
        Assert.Equal(2, sunday.Single(g => g.GameId == "0022600400").Status);
        Assert.NotNull(State("2026-27", "Schedule")?.CompletedAt);
    }

    [Fact]
    public async Task Schedule_comes_before_the_logs_so_logged_scores_win()
    {
        // The schedule still calls the logged game 0022500001 live, on another day.
        _client.MapJsonText("scheduleleaguev2",
            "{\"leagueSchedule\":{\"gameDates\":[{\"games\":[{\"gameId\":\"0022500001\",\"gameStatus\":2," +
            "\"gameDateEst\":\"2025-10-25T00:00:00Z\",\"gameDateTimeUTC\":\"2025-10-25T23:30:00Z\"," +
            "\"homeTeam\":{\"teamId\":1610612760},\"awayTeam\":{\"teamId\":1610612742}}]}]}}");

        await Run();

        var schedule = _client.Calls.FindIndex(c => c.Endpoint == "scheduleleaguev2");
        var firstLog = _client.Calls.FindIndex(c => c.Endpoint == "leaguegamelog");
        Assert.True(schedule >= 0 && schedule < firstLog);
        using var db = new PivotDb(_cs);
        var g = db.GetGame("0022500001")!;
        Assert.Equal((120, 108), (g.HomePts, g.AwayPts));
        Assert.Equal(new DateOnly(2025, 10, 21), g.Date);

        // A later run's schedule never moves or clears the played game.
        db.Dispose();
        await Run();
        using var again = new PivotDb(_cs);
        var after = again.GetGame("0022500001")!;
        Assert.Equal((120, 108, new DateOnly(2025, 10, 21)), (after.HomePts, after.AwayPts, after.Date));
    }

    private string ScheduleJsonOf(IEnumerable<GameSummary> games) =>
        "{\"leagueSchedule\":{\"gameDates\":[{\"games\":[" + string.Join(",", games.Select(g =>
            $"{{\"gameId\":\"{g.GameId}\",\"gameStatus\":1,\"gameDateEst\":\"{g.Date:yyyy-MM-dd}T00:00:00Z\"," +
            $"\"homeTeam\":{{\"teamId\":{g.HomeTeamId}}},\"awayTeam\":{{\"teamId\":{g.AwayTeamId}}}}}")) + "]}]}}";

    private List<GameSummary> Scheduled(PivotDb db) =>
        db.GetGamesOn(new DateOnly(2026, 12, 19)).Concat(db.GetGamesOn(new DateOnly(2026, 12, 20))).ToList();

    [Fact]
    public async Task A_refetched_schedule_drops_unscored_games_it_no_longer_lists()
    {
        await Run();
        List<GameSummary> all;
        using (var db = new PivotDb(_cs))
        {
            all = Scheduled(db);
            Assert.Equal(14, all.Count);
            db.SaveFlowJson(all[13].GameId, "{}", DateTimeOffset.UtcNow);
        }
        var dropped = all[13].GameId;

        // The league now lists 13 of the 14 games (still more than half).
        _client.MapJsonText("scheduleleaguev2", ScheduleJsonOf(all.Take(13)));
        await Run();

        using var after = new PivotDb(_cs);
        Assert.Equal(13, Scheduled(after).Count);
        Assert.Null(after.GetGame(dropped));
        Assert.Equal(0L, after.Scalar($"SELECT COUNT(*) FROM pbp_cache WHERE game_id = '{dropped}'"));
        Assert.NotNull(after.GetGame("0022500001")); // a played game of the logs is never removed
    }

    [Fact]
    public async Task A_partial_schedule_fetch_skips_the_clean_up_and_says_so()
    {
        await Run();
        List<GameSummary> all;
        using (var db = new PivotDb(_cs)) all = Scheduled(db);

        // One game out of 14: less than half of what is stored, so the response is treated as truncated.
        _client.MapJsonText("scheduleleaguev2", ScheduleJsonOf(all.Take(1)));
        var log = new List<string>();
        await new SyncService(_client, () => new PivotDb(_cs), () => _today, _clock, log.Add).RunAsync(null, CancellationToken.None);

        using var after = new PivotDb(_cs);
        Assert.Equal(14, Scheduled(after).Count);
        Assert.Contains(log, m => m.Contains("clean-up skipped") && m.Contains("2026-27"));
    }

    [Fact]
    public async Task An_empty_schedule_fetch_removes_nothing()
    {
        await Run();
        _client.MapJsonText("scheduleleaguev2", "{\"leagueSchedule\":{\"gameDates\":[]}}");
        await Run();

        using var db = new PivotDb(_cs);
        Assert.Equal(10, db.GetGamesOn(new DateOnly(2026, 12, 20)).Count);
    }

    [Fact]
    public async Task Schedule_fills_missing_team_names_but_keeps_those_the_logs_wrote()
    {
        await Run();

        using var db = new PivotDb(_cs);
        var bkn = db.GetTeamSeason(1610612751, "2026-27");
        Assert.NotNull(bkn);
        Assert.Equal("BKN", bkn!.Abbreviation);
        // The logs' name (written later in the run, or earlier) is never replaced by the schedule's.
        db.UpsertTeamSeasons(new[] { new TeamSeason(1610612751, "2026-27", "", "Log Nets", "BKN") });
        db.Dispose();
        await Run();
        using var again = new PivotDb(_cs);
        Assert.Equal("Log Nets", again.GetTeamSeason(1610612751, "2026-27")!.Name);
    }

    [Fact]
    public async Task Schedule_failure_is_reported_and_the_run_goes_on()
    {
        _client.ThrowWhen = c => c.Endpoint == "scheduleleaguev2" ? new NbaApiException("Server error", 503) : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Contains(reports, r => r == new SyncProgress("2026-27", "Schedule", 0, 162, "HTTP 503"));
        Assert.Contains("503", State("2026-27", "Schedule")!.LastError);
        Assert.NotNull(State("1946-47", "Playoffs")?.CompletedAt);
        Assert.Equal(new SyncProgress("", "", 162, 162, null), reports[^1]);
    }

    [Fact]
    public async Task Schedule_transport_failure_counts_toward_the_unreachable_streak()
    {
        // players and the schedule fail; the first log call then makes three in a row.
        _client.ThrowWhen = c => c.Endpoint is "commonallplayers" or "scheduleleaguev2" or "leaguegamelog"
            ? new HttpRequestException("offline") : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Equal(1, ScheduleCalls());
        Assert.Equal(1, _client.Calls.Count(c => c.Endpoint == "leaguegamelog"));
        Assert.Equal(Unreachable, reports[^1].Error);
    }

    [Fact]
    public async Task Bad_schedule_data_is_not_a_failure_and_stores_nothing()
    {
        _client.MapJsonText("scheduleleaguev2", "{\"leagueSchedule\":{\"gameDates\":\"nope\"}}");
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.DoesNotContain(reports, r => r.SeasonType == "Schedule");
        using var db = new PivotDb(_cs);
        Assert.Empty(db.GetGamesOn(new DateOnly(2026, 12, 20)));
    }

    // ---- NBA Cup ----

    /// <summary>The log fixture with its game renumbered as a Cup final, plus the original (a regular Cup game).</summary>
    private static StatsTable CupLog(string fixture)
    {
        var t = FakeStatsClient.Load(fixture);
        var id = t.Headers.ToList().IndexOf("GAME_ID");
        var final = t.Rows.Where(r => r[id].GetString() == "0022500001").Select(r =>
        {
            var copy = r.ToArray();
            copy[id] = System.Text.Json.JsonDocument.Parse("\"0062400001\"").RootElement.Clone();
            return copy;
        });
        return new StatsTable(t.Name, t.Headers, t.Rows.Concat(final).ToList());
    }

    private void MapCup(string season) => _client.TablesWhen = c =>
        c.Endpoint == "leaguegamelog" && c.SeasonType == "IST" && c.Season == season
            ? [CupLog(c.Parameters["PlayerOrTeam"] == "T" ? "leaguegamelog_team.json" : "leaguegamelog_player.json")] : null;

    [Fact]
    public async Task A_past_cup_season_stores_only_the_final_from_the_cup_log()
    {
        MapCup("2024-25");
        await Run();

        using var db = new PivotDb(_cs);
        var final = db.GetGame("0062400001")!;
        Assert.Equal((SeasonTypes.Cup, "2024-25", 120, 108), (final.SeasonType, final.Season, final.HomePts, final.AwayPts));
        Assert.NotEmpty(db.GetBoxScore("0062400001"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM games WHERE season_type = 'NBA Cup' AND home_pts IS NOT NULL"));
        Assert.NotEqual(SeasonTypes.Cup, db.GetGame("0022500001")!.SeasonType);
    }

    [Fact]
    public async Task Official_totals_are_fetched_once_for_the_seasons_whose_logs_lack_stats()
    {
        await Run();
        var calls = _client.Calls.Where(c => c.Endpoint == "leagueleaders").ToList();
        Assert.Equal(Seasons.All(_today).Where(s => string.CompareOrdinal(s, "1951-52") >= 0 && string.CompareOrdinal(s, "1982-83") <= 0),
            calls.Select(c => c.Season!).Distinct());
        Assert.All(calls.GroupBy(c => c.Season), g => Assert.Equal(["Regular Season", "Playoffs"], g.Select(c => c.SeasonType!)));
        Assert.NotNull(State("1951-52", "Totals")?.CompletedAt);

        _client.Calls.Clear();
        await Run();
        Assert.DoesNotContain(_client.Calls, c => c.Endpoint == "leagueleaders");
    }

    [Fact]
    public async Task Exact_minutes_are_fetched_once_for_past_seasons_and_for_new_games_of_the_current_one()
    {
        using var minutes = System.Text.Json.JsonDocument.Parse("""
            {"resultSets":[{"name":"PlayerGameLogs","headers":["GAME_ID","PLAYER_ID","TEAM_ID","MIN","PTS","FGM","FTM","REB","OREB","DREB","AST","STL","BLK","TOV","PF","FGA","FG3M","FG3A","FTA","PLUS_MINUS"],
            "rowSet":[["0022500001",1628983,1610612760,33.65,30,10,8,5,1,4,5,1,1,2,2,20,2,5,9,5],["0022500001",1630217,1610612760,31.4,1,0,1,5,1,4,5,1,1,2,2,20,2,5,9,5],["0012500001",1,2,20.5,3,1,1,5,1,4,5,1,1,2,2,20,2,5,9,5]]}]}
            """);
        var answer = NbaStatsClient.Parse("test", "application/json", minutes.RootElement.GetRawText());
        _client.TablesWhen = c => c.Endpoint == "playergamelogs" && c.Season == "2025-26" ? answer : null;
        await Run();
        var asked = _client.Calls.Where(c => c.Endpoint == "playergamelogs").Select(c => c.Season!).ToList();
        Assert.Contains("1996-97", asked);
        Assert.DoesNotContain("1995-96", asked);
        Assert.Equal(asked.Distinct(), asked);
        using (var db = new PivotDb(_cs)) Assert.Equal(33 * 60 + 39L, db.Scalar("SELECT seconds FROM player_game_lines WHERE game_id = '0022500001' AND player_id = 1628983"));
        Assert.NotNull(State("2025-26", "Minutes")?.CompletedAt);
        Assert.Null(State("2024-25", "Minutes")?.CompletedAt); // an empty answer isn't one

        _client.Calls.Clear();
        await Run();
        Assert.DoesNotContain(_client.Calls, c => c.Endpoint == "playergamelogs" && c.Season == "2025-26" && c.Parameters["DateFrom"] == "");
    }

    [Fact]
    public async Task Cup_logs_start_in_2023_24_and_every_past_schedule_is_fetched_once()
    {
        await Run();
        string[] past = ["2025-26", "2024-25", "2023-24"];
        Assert.Equal(past, _client.Calls.Where(c => c.SeasonType == "IST" && c.Season != "2026-27").Select(c => c.Season!).Distinct());
        Assert.Equal(Seasons.All(_today).Skip(1).Where(Seasons.HasPlayByPlay), _client.Calls.Where(c => c.Endpoint == "scheduleleaguev2" && c.Season != "2026-27").Select(c => c.Season!));

        _client.Calls.Clear();
        await Run();
        Assert.DoesNotContain(_client.Calls, c => c.SeasonType == "IST" && c.Season != "2026-27");
        Assert.Equal(1, ScheduleCalls());
    }

    [Fact]
    public async Task A_past_schedule_labels_stored_games_without_adding_any()
    {
        _client.MapJsonText("scheduleleaguev2", "{\"leagueSchedule\":{\"gameDates\":[{\"games\":[" + string.Join(",",
            new[] { "0022500001", "0022599999" }.Select(id => $"{{\"gameId\":\"{id}\",\"gameStatus\":3,\"gameLabel\":\"Emirates NBA Cup\",\"gameSubLabel\":\"West Group B\"," +
            "\"gameDateEst\":\"2025-10-21T00:00:00Z\",\"homeTeam\":{\"teamId\":1610612760},\"awayTeam\":{\"teamId\":1610612742}}")) + "]}]}}");
        // Only past seasons' schedules answer, so nothing comes in through the current season's schedule.
        _client.ThrowWhen = c => c.Endpoint == "scheduleleaguev2" && c.Season == "2026-27" ? new NbaApiException("bad data") : null;
        await Run();

        using var db = new PivotDb(_cs);
        var g = db.GetGame("0022500001")!;
        Assert.Equal(("Emirates NBA Cup", "West Group B", 120), (g.Label, g.SubLabel, g.HomePts));
        Assert.Null(db.GetGame("0022599999"));
    }

    [Fact]
    public async Task The_current_cup_log_is_fetched_only_while_a_stored_final_has_no_score()
    {
        // The schedule fixture's final is on 11 December, before today, and has no score yet.
        MapCup("2026-27");
        await Run();
        Assert.Equal(2, LogCalls("2026-27", "IST"));

        _client.Calls.Clear();
        _today = new DateOnly(2026, 12, 10); // the day before the final
        await Run();
        Assert.Equal(0, LogCalls("2026-27", "IST"));
    }

    [Fact]
    public async Task A_failed_label_fetch_keeps_labels_and_is_tried_again()
    {
        await Run();
        using (var db = new PivotDb(_cs))
        {
            db.SetScheduleDetails([new ScheduledGame("0022500001", "2024-25", "Regular Season", new DateOnly(2025, 10, 21), 1, 2, null, 3, "Emirates NBA Cup", "East Group A")]);
            db.SetSyncState(new SeasonSyncState("2024-25", "Schedule", null, null));
        }
        _client.ThrowWhen = c => c.Endpoint == "scheduleleaguev2" && c.Season == "2024-25" ? new NbaApiException("Server error", 503) : null;
        await Run();
        using (var db = new PivotDb(_cs)) Assert.Equal("Emirates NBA Cup", db.GetGame("0022500001")!.Label);
        Assert.Contains("503", State("2024-25", "Schedule")!.LastError);

        _client.ThrowWhen = null;
        _client.Calls.Clear();
        await Run();
        Assert.Contains(_client.Calls, c => c.Endpoint == "scheduleleaguev2" && c.Season == "2024-25");
    }
}
