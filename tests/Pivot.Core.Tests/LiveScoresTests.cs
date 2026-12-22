using System.Globalization;
using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Nba;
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
        var live = new LiveScores(_client, Open, () => { _syncs++; return Task.CompletedTask; }, time: _clock);
        live.Changed += (_, _) => _changes++;
        return live;
    }

    private static string G(string id, int status, int period, string clock, int away, int home, string text = "") =>
        $$"""{"gameId":"{{id}}","gameStatus":{{status}},"gameStatusText":"{{text}}","period":{{period}},"gameClock":"{{clock}}","awayTeam":{"score":{{away}} },"homeTeam":{"score":{{home}} } }""";

    private void Board(params string[] games) =>
        _client.MapJsonText("scoreboardv3", $$"""{"scoreboard":{"games":[{{string.Join(",", games)}}] } }""");

    private int Requests => _client.JsonCallCount("scoreboardv3");

    private async Task Tick(LiveScores live, TimeSpan after)
    {
        _clock.Now += after;
        await live.TickAsync();
    }

    // ---- Reading the scoreboard ----

    [Theory]
    [InlineData(2, 3, "PT04M21.00S", "Q3 4:21", "Q3 4:21")]
    [InlineData(2, 1, "PT12M00.00S", "", "Q1 12:00")]
    [InlineData(2, 4, "PT00M05.30S", "", "Q4 0:05")]
    [InlineData(2, 5, "PT02M11.00S", "", "OT1 2:11")]
    [InlineData(2, 2, "", "Half", "Half-time")]
    [InlineData(2, 2, "PT00M00.00S", "", "Half-time")]
    [InlineData(2, 3, "PT12M00.00S", "Halftime  ", "Half-time")]
    [InlineData(2, 1, "", "End of 1st Qtr", "End of Q1")]
    [InlineData(2, 2, "nonsense", "", "Q2")]
    [InlineData(3, 4, "", "Final", "Final")]
    [InlineData(3, 6, "", "Final/OT2", "Final/OT")]
    public void Says_where_a_game_stands(int status, int period, string clock, string text, string expected)
    {
        using var doc = JsonDocument.Parse($$"""{"scoreboard":{"games":[{{G("A", status, period, clock, 50, 48, text)}}] } }""");
        var game = Assert.Single(LiveScoreboard.Parse(doc.RootElement));
        Assert.Equal(new LiveGame("A", status == 3, 50, 48, expected), game);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"scoreboard":null}""")]
    [InlineData("""{"scoreboard":{"games":[1,{},{"gameId":"A","gameStatus":2,"period":1},{"gameId":"B","gameStatus":2,"period":1,"awayTeam":null,"homeTeam":{"score":"x"}}]}}""")]
    [InlineData("""{"scoreboard":{"games":[{"gameId":"A","gameStatus":1,"period":0,"awayTeam":{"score":0},"homeTeam":{"score":0}}]}}""")]
    public void Odd_answers_and_games_not_started_give_nothing(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Empty(LiveScoreboard.Parse(doc.RootElement));
    }

    // ---- When it asks ----

    [Fact]
    public async Task One_request_covers_the_days_games()
    {
        _clock.Now = Tip.AddHours(3.5); // both have tipped off
        Board(G("G1", 2, 4, "PT01M00.00S", 90, 88), G("G2", 2, 1, "PT06M00.00S", 12, 10), G("Other", 2, 1, "PT06M00.00S", 1, 2));
        var live = Live();
        await live.TickAsync();
        Assert.Equal(1, Requests);
        Assert.Equal("2025-02-08", _client.Calls.Single().Parameters["GameDate"]);
        Assert.Equal(1, _client.Calls.Single().Options!.MaxAttempts);
        Assert.Equal(["G1", "G2"], live.Games.Keys.Order());
        Assert.Equal(1, _changes);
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
        Board(G("G1", 2, 1, "PT06M00.00S", 12, 10));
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
        _client.AlwaysThrow = new NbaApiException("no", status);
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
        Board(G("G1", 2, 1, "PT06M00.00S", 12, 10));
        var live = Live();
        await live.TickAsync();
        _client.AlwaysThrow = new NbaApiException("offline");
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
        Board(G("G1", 2, 4, "PT00M10.00S", 90, 88));
        var live = Live();
        await live.TickAsync();
        Assert.Equal(0, _syncs);

        Board(G("G1", 3, 4, "", 92, 88));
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
        Board(G("G1", 3, 4, "", 92, 88));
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
        Board(G("G1", 2, 3, "PT04M21.00S", 70, 65));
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

        Board(G("G1", 3, 4, "", 101, 99));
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
        Board(G("G1", 2, 2, "", 50, 48, "Half"));
        var live = Live();
        await live.TickAsync();
        var vm = new HomeViewModel(Open, null, new GameDetailsService(_client, Open, _clock), () => Day, TimeZoneInfo.Utc,
            CultureInfo.InvariantCulture, _clock, live);
        await vm.Load();
        Assert.Equal((50, "Half-time"), (vm.Today[0].ShownAwayPts, vm.Today[0].ShownStatus));

        Board(G("G1", 2, 3, "PT11M00.00S", 52, 48));
        await Tick(live, LiveScores.Interval);
        vm.ShowLive();
        Assert.Equal((52, "Q3 11:00"), (vm.Today[0].ShownAwayPts, vm.Today[0].ShownStatus));
    }

    [Fact]
    public async Task The_game_page_shows_the_live_score_and_loads_the_result_after_a_sync()
    {
        Board(G("G1", 2, 3, "PT04M21.00S", 70, 65));
        var live = Live();
        var vm = new GameViewModel(Open, new GameDetailsService(_client, Open, _clock), zone: TimeZoneInfo.Utc,
            culture: CultureInfo.InvariantCulture, live: live);
        vm.Load("G1");
        await live.TickAsync();
        vm.ShowLive();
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
