using System.Globalization;
using System.Net;
using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class LiveScoresTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private static readonly DateOnly Day = new(2025, 2, 8);
    private static readonly DateTimeOffset Tip = new(2025, 2, 9, 0, 30, 0, TimeSpan.Zero);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-live-{Guid.NewGuid():N}.db");
    private readonly FakeStatsClient _client = new();
    private readonly MovingTime _clock = new() { Now = Tip.AddHours(1) };
    private int _syncs, _changes;
    private readonly List<DateOnly> _asked = [];
    private IReadOnlyList<ScoreboardGame> _board = [];
    private Exception? _fails;
    private bool _on = true, _fetch = true;

    private sealed class MovingTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public LiveScoresTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertSchedule([Scheduled("G1", Tip), Scheduled("G2", Tip.AddHours(3))]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private static ScheduledGame Scheduled(string id, DateTimeOffset start, int status = GameStatus.Scheduled) =>
        new(id, "2024-25", "Regular Season", Day, Bos, Lal, start, status);

    private void Store(string id, int home, int away)
    {
        using var db = Open();
        db.UpsertGames(new[] { new Game(id, "2024-25", "Regular Season", Day, Bos, Lal, home, away) });
    }

    private LiveScores Live()
    {
        var live = new LiveScores((day, _) =>
        {
            _asked.Add(day);
            return _fails is null ? Task.FromResult(_board) : Task.FromException<IReadOnlyList<ScoreboardGame>>(_fails);
        }, Open, () => { _syncs++; return Task.CompletedTask; }, time: _clock, enabled: () => _on, fetchResults: () => _fetch);
        live.Changed += (_, _) => _changes++;
        return live;
    }

    private static ScoreboardGame G(bool final, string text, int away, int home, int awayTeam = Lal, int homeTeam = Bos) =>
        new(awayTeam, homeTeam, away, home, final, text);

    private void Board(params ScoreboardGame[] games) => _board = games;

    private int Requests => _asked.Count;

    private async Task Tick(LiveScores live, TimeSpan after)
    {
        _clock.Now += after;
        await live.TickAsync();
    }

    [Fact]
    public async Task Switched_off_it_asks_nothing_and_clears_the_scores()
    {
        var live = Live();
        Board(G(false, "Q2 5:00", 40, 42));
        await live.TickAsync();
        Assert.Single(live.Games);
        Assert.Equal(_clock.Now, live.CheckedAt);
        _on = false;
        await Tick(live, LiveScores.Interval);
        Assert.Empty(live.Games);
        Assert.Equal((1, 2), (Requests, _changes));
        _on = true;
        await Tick(live, LiveScores.Interval);
        Assert.Single(live.Games);
    }

    [Fact]
    public async Task A_finished_game_starts_no_sync_when_that_is_switched_off()
    {
        var live = Live();
        Board(G(true, "Final", 100, 99));
        _fetch = false;
        await live.TickAsync();
        Assert.Equal(0, _syncs);
        _fetch = true;
        await Tick(live, LiveScores.Interval);
        Assert.Equal(1, _syncs);
    }

    [Fact]
    public async Task Results_are_awaited_from_the_end_of_a_game_until_they_are_stored()
    {
        var live = Live();
        Board(G(false, "Q4 1:00", 98, 99));
        await live.TickAsync();
        Assert.False(live.AwaitsResults);
        Board(G(true, "Final", 100, 99));
        await Tick(live, LiveScores.Interval);
        Assert.True(live.AwaitsResults);
        _fetch = false;
        Assert.False(live.AwaitsResults); // nobody asks for them
        _fetch = true;
        Store("G1", 99, 100);
        await Tick(live, LiveScores.Interval);
        Assert.False(live.AwaitsResults);
    }

    [Fact]
    public async Task The_status_shows_a_running_update_then_live_games_then_the_age_of_the_stats()
    {
        var live = Live();
        var running = new TaskCompletionSource();
        var shell = new ShellViewModel((_, _) => running.Task, openDb: Open, time: _clock);
        shell.Follow(live);
        Assert.Equal(("Not synced yet", "", false), (shell.StatusText, shell.LiveDetail, shell.ShowsLive));
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Board(G(false, "Q2 5:00", 40, 42));
        await live.TickAsync();
        Assert.Equal("Live \u00b7 1 game", shell.StatusText);
        Assert.StartsWith("1 game on now, checked ", shell.LiveDetail);
        Assert.Contains(nameof(ShellViewModel.StatusText), changed);

        var sync = shell.StartSyncAsync();
        Assert.Equal(("Updating stats\u2026", false), (shell.StatusText, shell.ShowsLive));
        running.SetResult();
        await sync;
        Assert.Equal("Live \u00b7 1 game", shell.StatusText);
        Assert.EndsWith("\nStats updated just now", shell.StatusDetail);

        Board(G(true, "Final", 100, 99));
        await Tick(live, LiveScores.Interval);
        Assert.Equal("Stats updated just now", shell.StatusText);
    }

    // ---- Reading ESPN's scoreboard ----

    private static string Event(string state, bool completed, int period, string clock, string away = "66", string home = "68",
        string name = "STATUS_IN_PROGRESS", string homeId = "13") =>
        $$"""
        {"status":{"clock":{{clock}},"period":{{period}},"type":{"name":"{{name}}","state":"{{state}}","completed":{{(completed ? "true" : "false")}} } },
         "competitions":[{"competitors":[{"id":"{{homeId}}","homeAway":"home","score":"{{home}}"},{"id":"11","homeAway":"away","score":"{{away}}"}]}]}
        """;

    private static IReadOnlyList<ScoreboardGame> Read(string events)
    {
        using var doc = JsonDocument.Parse("{\"events\":[" + events + "]}");
        return EspnScoreboard.Parse(doc.RootElement);
    }

    [Theory]
    [InlineData("in", false, 3, "396.0", "STATUS_IN_PROGRESS", "Q3 6:36")]
    [InlineData("in", false, 1, "720", "STATUS_IN_PROGRESS", "Q1 12:00")]
    [InlineData("in", false, 4, "5.3", "STATUS_IN_PROGRESS", "Q4 0:05")]
    [InlineData("in", false, 5, "131.0", "STATUS_IN_PROGRESS", "OT1 2:11")]
    [InlineData("in", false, 2, "0.0", "STATUS_HALFTIME", "Half-time")]
    [InlineData("in", false, 2, "0.0", "STATUS_END_PERIOD", "Half-time")]
    [InlineData("in", false, 1, "0.0", "STATUS_END_PERIOD", "End of Q1")]
    [InlineData("in", false, 2, "null", "STATUS_IN_PROGRESS", "Q2")]
    [InlineData("post", true, 4, "0.0", "STATUS_FINAL", "Final")]
    [InlineData("post", true, 6, "0.0", "STATUS_FINAL", "Final/OT")]
    public void Says_where_a_game_stands(string state, bool completed, int period, string clock, string name, string expected) =>
        Assert.Equal(new ScoreboardGame(1610612754, Lal, 66, 68, completed, expected),
            Assert.Single(Read(Event(state, completed, period, clock, name: name))));

    [Fact]
    public void Games_not_started_postponed_or_unreadable_are_left_out()
    {
        Assert.Empty(Read(Event("pre", false, 0, "0.0", "0", "0", "STATUS_SCHEDULED")));
        Assert.Empty(Read(Event("post", false, 0, "0.0", "0", "0", "STATUS_POSTPONED")));
        Assert.Empty(Read(Event("in", false, 1, "60.0", homeId: "132374"))); // not an NBA team (an All-Star side)
        Assert.Empty(Read(Event("in", false, 1, "60.0", home: "")));
        Assert.Empty(Read("""1,{},{"status":null},{"status":{"period":1,"type":{"state":"in"}},"competitions":[]}"""));
        foreach (var json in new[] { "[]", "{}", """{"events":null}""" })
        {
            using var doc = JsonDocument.Parse(json);
            Assert.Empty(EspnScoreboard.Parse(doc.RootElement));
        }
    }

    [Fact]
    public void Knows_all_thirty_teams()
    {
        var events = string.Join(",", Enumerable.Range(1, 30).Where(i => i != 11).Select(i => Event("in", false, 1, "60.0", homeId: $"{i}")));
        var teams = Read(events).Select(g => g.HomeTeamId).Append(1610612754).Order();
        Assert.Equal(Enumerable.Range(1610612737, 30), teams);
    }

    private sealed class Answers(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Asks_for_one_day_and_fails_on_a_refusal_or_a_page_that_is_not_json()
    {
        var good = new Answers(HttpStatusCode.OK, "{\"events\":[" + Event("in", false, 3, "396.0") + "]}");
        Assert.Single(await EspnScoreboard.GetAsync(new HttpClient(good), Day, default));
        Assert.EndsWith("/nba/scoreboard?dates=20250208", good.Asked!.ToString());

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() =>
            EspnScoreboard.GetAsync(new HttpClient(new Answers(HttpStatusCode.Forbidden, "")), Day, default));
        Assert.True(EspnScoreboard.IsRefusal(refused));
        await Assert.ThrowsAnyAsync<JsonException>(() =>
            EspnScoreboard.GetAsync(new HttpClient(new Answers(HttpStatusCode.OK, "<html>")), Day, default));
    }

    // ---- When it asks ----

    [Fact]
    public async Task One_request_covers_the_days_games()
    {
        const int Den = 1610612743, Lac = 1610612746;
        using (var db = Open())
            db.UpsertSchedule([new ScheduledGame("G3", "2024-25", "Regular Season", Day, Lac, Den, Tip.AddHours(0.5), GameStatus.Scheduled)]);
        Board(G(false, "Q1 6:00", 12, 10, Den, Lac), G(false, "Q4 1:00", 90, 88), G(false, "Q1 6:00", 1, 2, 1610612754, 1610612740));
        var live = Live();
        await live.TickAsync();
        Assert.Equal([Day], _asked);
        Assert.Equal([new LiveGame("G1", false, 90, 88, "Q4 1:00"), new LiveGame("G3", false, 12, 10, "Q1 6:00")],
            live.Games.Values.OrderBy(g => g.GameId));
        Assert.Equal(1, _changes);
    }

    [Fact]
    public async Task Points_go_by_team_when_the_sources_disagree_on_the_home_side()
    {
        Board(G(false, "Q1 6:00", away: 12, home: 10, awayTeam: Bos, homeTeam: Lal));
        var live = Live();
        await live.TickAsync();
        Assert.Equal(new LiveGame("G1", false, 10, 12, "Q1 6:00"), live.Games["G1"]);
    }

    [Fact]
    public async Task Asks_nothing_before_tip_off_after_the_results_or_long_after_a_game()
    {
        Board();
        _clock.Now = Tip.AddMinutes(-1);
        await Live().TickAsync();
        _clock.Now = Tip.AddHours(10);
        await Live().TickAsync();
        Store("G1", 100, 90);
        _clock.Now = Tip.AddHours(1);
        await Live().TickAsync();
        Assert.Equal(0, Requests);
    }

    [Fact]
    public async Task A_postponed_game_is_not_followed()
    {
        using (var db = Open()) db.UpsertSchedule([Scheduled("G1", Tip, GameStatus.Postponed)]);
        await Live().TickAsync();
        Assert.Equal(0, Requests);
    }

    [Fact]
    public async Task Ticks_close_together_ask_once_and_an_unchanged_score_raises_nothing()
    {
        Board(G(false, "Q1 6:00", 12, 10));
        var live = Live();
        await live.TickAsync();
        await Tick(live, TimeSpan.FromSeconds(5));
        Assert.Equal(1, Requests);
        await Tick(live, LiveScores.Interval);
        Assert.Equal(2, Requests);
        Assert.Equal(1, _changes);
    }

    [Theory]
    [InlineData(500, 60, 120)]
    [InlineData(429, 300, 600)]
    [InlineData(403, 300, 600)]
    public async Task Failures_wait_longer_each_time(int status, int first, int second)
    {
        _fails = new HttpRequestException("no", null, (HttpStatusCode)status);
        var live = Live();
        await live.TickAsync();
        await Tick(live, TimeSpan.FromSeconds(first - 1));
        Assert.Equal(1, Requests);
        await Tick(live, TimeSpan.FromSeconds(1));
        Assert.Equal(2, Requests);
        await Tick(live, TimeSpan.FromSeconds(second - 1));
        Assert.Equal(2, Requests);
        await Tick(live, TimeSpan.FromSeconds(1));
        Assert.Equal(3, Requests);
    }

    [Fact]
    public async Task A_score_that_can_no_longer_be_refreshed_goes_after_three_minutes()
    {
        Board(G(false, "Q1 6:00", 12, 10));
        var live = Live();
        await live.TickAsync();
        _fails = new HttpRequestException("offline");
        await Tick(live, TimeSpan.FromMinutes(1));
        Assert.Single(live.Games);
        await Tick(live, TimeSpan.FromMinutes(2.5));
        Assert.Empty(live.Games);
        Assert.Equal(2, _changes);
    }

    // ---- The end of a game ----

    [Fact]
    public async Task A_finished_game_asks_for_its_result_at_growing_gaps_until_it_is_stored()
    {
        Board(G(false, "Q4 0:10", 90, 88));
        var live = Live();
        await live.TickAsync();
        Assert.Equal(0, _syncs);

        Board(G(true, "Final", 92, 88));
        await Tick(live, LiveScores.Interval);
        Assert.Equal(1, _syncs);
        Assert.True(live.Games["G1"].IsFinal);
        await Tick(live, TimeSpan.FromSeconds(90));
        Assert.Equal(1, _syncs);
        await Tick(live, TimeSpan.FromSeconds(30));
        Assert.Equal(2, _syncs);
        await Tick(live, TimeSpan.FromMinutes(3));
        Assert.Equal(2, _syncs);
        await Tick(live, TimeSpan.FromMinutes(1));
        Assert.Equal(3, _syncs);
        Assert.Equal(2, Requests); // nothing left to follow: only the result is waited for
        Assert.Single(live.Games);

        Store("G1", 88, 92);
        await Tick(live, TimeSpan.FromMinutes(30));
        Assert.Equal(3, _syncs);
        Assert.Empty(live.Games);
    }

    [Fact]
    public async Task Live_scores_are_never_stored()
    {
        Board(G(true, "Final", 92, 88));
        await Live().TickAsync();
        using var db = Open();
        var game = db.GetGame("G1")!;
        Assert.Null(game.HomePts);
        Assert.Null(game.AwayPts);
    }

    // ---- On the pages ----

    [Fact]
    public async Task The_games_page_shows_live_scores_and_then_the_result()
    {
        Board(G(false, "Q3 4:21", 70, 65));
        var live = Live();
        var vm = new GamesViewModel(Open, () => Day, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, time: _clock, live: live);
        vm.Load();
        Assert.Null(vm.Games[0].ShownAwayPts);
        await live.TickAsync();
        vm.ShowLive();

        var row = vm.Games[0];
        Assert.Equal((70, 65, "Q3 4:21"), (row.ShownAwayPts, row.ShownHomePts, row.ShownStatus));
        Assert.True(row.IsUnderWay);
        Assert.False(row.Played);
        Assert.False(GameRows.CanPreview(row));
        Assert.Null(row.Winner); // leading isn't winning
        Assert.Equal("Lakers 70 at Celtics 65, live, Q3 4:21", GameRows.AccessibleName(row));
        Assert.Null(vm.Games[1].Live);

        vm.Refresh(); // a sync in between keeps the live score
        Assert.Equal(70, vm.Games[0].ShownAwayPts);
        var same = vm.Games;
        vm.ShowLive();
        Assert.Same(same, vm.Games);

        Board(G(true, "Final", 101, 99));
        await Tick(live, LiveScores.Interval);
        vm.ShowLive();
        Assert.Equal((GameSide.Away, "Final", false), (vm.Games[0].Winner, vm.Games[0].ShownStatus, vm.Games[0].IsUnderWay));

        Store("G1", 100, 101); // the synced result wins over the scoreboard's
        vm.Refresh();
        Assert.Equal((100, true), (vm.Games[0].ShownHomePts, vm.Games[0].Played));
        Assert.Null(vm.Games[0].Live);
    }

    [Fact]
    public async Task Home_shows_live_scores()
    {
        Board(G(false, "Half-time", 50, 48));
        var live = Live();
        await live.TickAsync();
        var vm = new HomeViewModel(Open, null, new GameDetailsService(_client, Open, _clock), () => Day, TimeZoneInfo.Utc,
            CultureInfo.InvariantCulture, _clock, live);
        await vm.Load();
        Assert.Equal((50, "Half-time"), (vm.Today[0].ShownAwayPts, vm.Today[0].ShownStatus));

        Board(G(false, "Q3 11:00", 52, 48));
        await Tick(live, LiveScores.Interval);
        vm.ShowLive();
        Assert.Equal((52, "Q3 11:00"), (vm.Today[0].ShownAwayPts, vm.Today[0].ShownStatus));
    }

    [Fact]
    public async Task The_game_page_shows_the_live_score_and_loads_the_result_after_a_sync()
    {
        Board(G(false, "Q3 4:21", 70, 65));
        var live = Live();
        var vm = new GameViewModel(Open, new GameDetailsService(_client, Open, _clock), zone: TimeZoneInfo.Utc,
            culture: CultureInfo.InvariantCulture, live: live);
        vm.Load("G1");
        await vm.LastLoad!;
        await live.TickAsync();
        vm.ShowLive();
        Assert.Null(vm.Preview);
        Assert.Equal("LAL 70 \u2013 BOS 65", vm.HeaderText);
        Assert.EndsWith("Q3 4:21", vm.SubText);
        Assert.Empty(vm.Teams);

        Store("G1", 99, 101);
        vm.Refresh();
        await vm.LastLoad!;
        Assert.Null(vm.Live);
        Assert.Equal("LAL 101 \u2013 BOS 99", vm.HeaderText);
        Assert.Equal(2, vm.Teams.Count);
    }
}
