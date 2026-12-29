using System.Globalization;
using System.Net;
using System.Text.Json;
using Pivot.Core.Charts;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Teams;
using Pivot.Core.Shots;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class LiveBoxTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private static readonly DateTimeOffset Tip = new(2025, 2, 9, 0, 30, 0, TimeSpan.Zero);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-livebox-{Guid.NewGuid():N}.db");
    private readonly MovingTime _clock = new() { Now = Tip.AddHours(1) };
    private string _json = Summary();
    private Exception? _fails;
    private int _asked;
    private bool _on = true;

    private sealed class MovingTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public LiveBoxTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"), new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL")]);
        db.UpsertPlayers([new Player(1, "Luka Dončić", 2018, 2024), new Player(2, "Jaylen Brown", 2016, 2024), new Player(3, "Old Timer", 1990, 1999)]);
        db.UpsertSchedule([new ScheduledGame("G1", "2024-25", "Regular Season", new DateOnly(2025, 2, 8), Bos, Lal, Tip, GameStatus.Scheduled)]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private const string InPlay = """{"displayClock":"4:21","period":3,"type":{"name":"STATUS_IN_PROGRESS","state":"in","completed":false}}""";
    private const string Over = """{"type":{"name":"STATUS_FINAL","state":"post","completed":true}}""";

    private static string Summary(string status = InPlay, int away = 5, int home = 2) => $$$$"""
        {"header":{"id":"77","competitions":[{"status":{{{{status}}}},"competitors":[
          {"id":"2","homeAway":"home","score":"{{{{home}}}}"},{"id":"13","homeAway":"away","score":"{{{{away}}}}"}]}]},
         "boxscore":{"players":[
          {"team":{"id":"13"},"statistics":[{"names":["MIN","PTS","FG","3PT","FT","REB","AST","TO","STL","BLK","OREB","DREB","PF","+/-"],"athletes":[
            {"athlete":{"id":"900","displayName":"Luka Doncic Jr.","position":{"abbreviation":"PG"}},"starter":true,"didNotPlay":false,"stats":["24","5","2-3","1-2","0-0","7","4","1","2","0","1","6","3","+3"]},
            {"athlete":{"displayName":"Brand New"},"starter":false,"didNotPlay":false,"stats":["--","0","0-0","0-0","0-0","0","0","0","0","0","0","0","0","0"]},
            {"athlete":{"displayName":"Old Timer"},"starter":false,"didNotPlay":true,"stats":[]}]}]},
          {"team":{"id":"2"},"statistics":[{"names":["MIN","PTS","FG","PF","+/-"],"athletes":[
            {"athlete":{"displayName":"Jaylen Brown","position":{"abbreviation":"F"}},"starter":true,"didNotPlay":false,"stats":["25","2","1-4","2","-3"]}]}]}]},
         "plays":[
          {"period":{"number":1},"clock":{"displayValue":"12:00"},"homeScore":0,"awayScore":0},
          {"period":{"number":1},"clock":{"displayValue":"11:40"},"homeScore":0,"awayScore":3},
          {{{{Shot("900", 3, 12.6, "11:30", made: true)}}}},
          {{{{Shot("900", 2, 26, "11:00", made: false)}}}},
          {{{{Shot("900", 1, 25, "10:50", made: true)}}}},
          {{{{Shot("900", 3, 25, "1.2", made: false, up: 60)}}}},
          {{{{Shot("nobody", 2, 25, "10:40", made: true)}}}},
          {"period":{"number":2},"clock":{"displayValue":"30.4"},"homeScore":2,"awayScore":3},
          {"period":{"number":3},"clock":{"displayValue":"4:30"},"homeScore":2,"awayScore":5},
          {"period":{"number":3},"clock":{"displayValue":"4:21"},"homeScore":2,"awayScore":5}]}
        """;

    private static string Shot(string player, int worth, double across, string clock, bool made, int up = 10) => string.Create(CultureInfo.InvariantCulture,
        $$$$"""{"period":{"number":1},"clock":{"displayValue":"{{{{clock}}}}"},"homeScore":0,"awayScore":3,"shootingPlay":true,"scoringPlay":{{{{(made ? "true" : "false")}}}},"pointsAttempted":{{{{worth}}}},"team":{"id":"13"},"participants":[{"athlete":{"id":"{{{{player}}}}"}}],"coordinate":{"x":{{{{across}}}},"y":{{{{up}}}}}}""");

    private static LiveBox? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return EspnSummary.Parse(doc.RootElement);
    }

    private LiveBoxFeed Feed() => new((id, _) =>
    {
        Assert.Equal("77", id);
        _asked++;
        return _fails is null ? Task.FromResult(Parse(_json)) : Task.FromException<LiveBox?>(_fails);
    }, _clock);

    private async Task<(GameViewModel, LiveScores)> Follow()
    {
        var live = new LiveScores((_, _) => Task.FromResult<IReadOnlyList<ScoreboardGame>>([new ScoreboardGame(Lal, Bos, 3, 2, false, "Q3 4:40", "77")]),
            Open, () => Task.CompletedTask, time: _clock, enabled: () => _on);
        await live.TickAsync();
        var vm = new GameViewModel(Open, new GameDetailsService(new FakeStatsClient(), Open), zone: TimeZoneInfo.Utc, culture: CultureInfo.InvariantCulture, live: live, feed: Feed());
        vm.Load("G1");
        return (vm, live);
    }

    [Fact]
    public void Reads_the_score_the_players_and_the_plays()
    {
        var box = Parse(Summary())!;
        Assert.Equal(new ScoreboardGame(Lal, Bos, 5, 2, false, "Q3 4:21", "77"), box.Score);
        Assert.Equal(["Luka Doncic Jr.", "Brand New", "Jaylen Brown"], box.Players.Select(p => p.Name)); // not the one who didn't play
        var luka = box.Players[0];
        Assert.True(luka.Starter);
        Assert.Equal("G", luka.Position);
        Assert.Equal(new PlayerGameLine("", 0, Lal, 24, 5, 7, 1, 6, 4, 2, 0, 1, 3, 2, 3, 1, 2, 0, 0, 3), luka.Line);
        Assert.Null(box.Players[1].Line.Min);
        Assert.Null(box.Players[2].Line.Reb); // a column ESPN left out isn't a zero
        Assert.Equal(-3, box.Players[2].Line.PlusMinus);

        Assert.Equal([(0, 0), (3, 0), (3, 2), (5, 2)], box.Flow!.Points.Select(p => (p.Away, p.Home)));
        Assert.Equal(Clock.Elapsed(3, 261), box.Flow.Until);
    }

    /// <summary>The Lakers with five or so more players, of whom these many are marked as on the court.</summary>
    private static string OnCourt(int active, string status = InPlay) => Summary(status).Replace("""{"athlete":{"displayName":"Brand New"}""",
        string.Concat(Enumerable.Range(1, 6).Select(i => $$$"""{"active":{{{(i <= active - 1 ? "true" : "false")}}},"athlete":{"id":"{{{i}}}","displayName":"Extra {{{"ABCDEF"[i - 1]}}}"},"starter":false,"didNotPlay":false,"stats":["1","0","0-0","0-0","0-0","0","0","0","0","0","0","0","0","0"]},""")) +
        """{"active":false,"athlete":{"displayName":"Brand New"}""").Replace("""{"athlete":{"id":"900",""", """{"active":true,"athlete":{"id":"900",""");

    [Fact]
    public void The_five_on_the_court_are_marked_while_the_game_is_on()
    {
        Assert.Equal(["Luka Doncic Jr.", "Extra A", "Extra B", "Extra C", "Extra D"], Parse(OnCourt(5))!.Players.Where(p => p.OnCourt).Select(p => p.Name));
        Assert.DoesNotContain(Parse(OnCourt(4))!.Players, p => p.OnCourt); // not five: not known
        Assert.DoesNotContain(Parse(OnCourt(6))!.Players, p => p.OnCourt);
        Assert.DoesNotContain(Parse(OnCourt(5, Over))!.Players, p => p.OnCourt); // the last five of a finished game
        Assert.DoesNotContain(Parse(Summary())!.Players, p => p.OnCourt);
    }

    [Fact]
    public async Task The_box_score_follows_who_comes_on_and_goes_off()
    {
        _json = OnCourt(5);
        var (vm, _) = await Follow();
        await vm.FollowAsync();
        string[] On() => vm.Teams.SelectMany(t => t.Starters.Concat(t.Bench)).Where(r => r.OnCourt).Select(r => r.Name).Order().ToArray();
        Assert.Equal(["Extra A", "Extra B", "Extra C", "Extra D", "Luka Dončić"], On());

        _json = OnCourt(5).Replace("""{"active":true,"athlete":{"id":"900",""", """{"active":false,"athlete":{"id":"900",""")
            .Replace("""{"active":false,"athlete":{"id":"5",""", """{"active":true,"athlete":{"id":"5",""");
        _clock.Now += TimeSpan.FromMinutes(1);
        await vm.FollowAsync();
        Assert.Equal(["Extra A", "Extra B", "Extra C", "Extra D", "Extra E"], On());

        _json = OnCourt(5, Over);
        _clock.Now += TimeSpan.FromMinutes(1);
        await vm.FollowAsync();
        Assert.Empty(On());
    }

    [Fact]
    public void A_finished_game_takes_its_period_from_the_plays_and_an_unstarted_one_is_nothing()
    {
        var box = Parse(Summary(Over))!;
        Assert.True(box.Score.IsFinal);
        Assert.Equal("Final", box.Score.Text);
        Assert.Null(box.Flow!.Until);
        Assert.Null(Parse(Summary("""{"type":{"name":"STATUS_SCHEDULED","state":"pre","completed":false}}""")));
        Assert.Null(Parse("{}"));
        Assert.Null(Parse("[1]"));
        Assert.Null(Parse("""{"header":{"competitions":3},"plays":[1,null],"boxscore":[]}"""));
    }

    [Fact]
    public void A_basket_the_plays_dont_have_yet_is_added_at_the_current_clock()
    {
        var flow = Parse(Summary(away: 7).Replace("4:21\",\"period", "4:10\",\"period"))!.Flow!;
        Assert.Equal(new ScorePoint(3, Clock.Elapsed(3, 250), "4:10", 2, 7), flow.Points[^1]);
        Assert.Equal(Clock.Elapsed(3, 250), flow.Until);
        Assert.Equal((5, 2), Parse(Summary(Over, away: 7))!.Flow!.Points.Select(p => (p.Away, p.Home)).Last());
    }

    [Theory]
    [InlineData("Luka Dončić", "luka doncic")]
    [InlineData("P.J. Washington Jr.", "pj washington")]
    [InlineData("Shai Gilgeous-Alexander", "shai gilgeous alexander")]
    [InlineData("Trey Murphy III", "trey murphy")]
    [InlineData("De'Aaron Fox", "deaaron fox")]
    public void Names_are_compared_without_what_the_sources_write_differently(string name, string key) => Assert.Equal(key, EspnSummary.NameKey(name));

    [Theory]
    [InlineData("11:18", 678)]
    [InlineData("45.3", 45)]
    [InlineData("0.0", 0)]
    [InlineData("", null)]
    [InlineData("x:10", null)]
    public void Clocks_become_seconds(string text, int? seconds) => Assert.Equal(seconds, EspnSummary.Seconds(text));

    [Fact]
    public void The_chart_and_the_quarters_stop_where_the_game_has_got_to()
    {
        var flow = Parse(Summary())!.Flow!;
        var g = FlowLayout.Build(flow, 2880, 100);
        Assert.Equal(flow.Until!.Value, g.Steps[^1].X, 3);
        var line = GameAnalysis.Summarize(flow).LineScore;
        Assert.Equal(["Q1", "Q2", "Q3"], line.PeriodLabels);
        Assert.Equal([3, 0, 2], line.Away);
        // Between quarters the next one hasn't begun.
        Assert.Equal(["Q1"], GameAnalysis.Summarize(flow with { Until = 720 }).LineScore.PeriodLabels);
        Assert.Equal(4, GameAnalysis.Summarize(flow with { Until = null }).LineScore.PeriodLabels.Count);
    }

    [Fact]
    public void Shots_are_read_without_free_throws_and_heaves()
    {
        var shots = Parse(Summary())!.Shots;
        Assert.Equal(["900", "900", "nobody"], shots.Select(s => s.PlayerId));
        Assert.Equal(new Shot(0, Lal, -124, 100, true, true, ShotZone.AboveBreak, 1, 690), shots[0].Shot);
        Assert.Equal(new Shot(0, Lal, 10, 100, false, false, ShotZone.Paint, 1, 660), shots[1].Shot);
    }

    [Theory]
    [InlineData(-225, 10, true, ShotZone.LeftCorner)]
    [InlineData(225, 80, true, ShotZone.RightCorner)]
    [InlineData(0, 250, true, ShotZone.AboveBreak)]
    [InlineData(0, 500, true, ShotZone.Backcourt)]
    [InlineData(10, 20, false, ShotZone.AtRim)]
    [InlineData(-70, 100, false, ShotZone.Paint)]
    [InlineData(120, 60, false, ShotZone.MidRange)]
    public void A_place_has_a_zone(int x, int y, bool three, ShotZone zone) => Assert.Equal(zone, ShotZones.At(x, y, three));

    [Fact]
    public async Task The_players_come_last_so_the_page_can_go_back_to_where_it_was_scrolled()
    {
        var (vm, _) = await Follow();
        var ready = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Teams)) ready.Add(vm.TeamStats.Count > 0 && vm.TopPlayers.Count > 0 && vm.Flow != null && vm.Summary != null);
        };
        await vm.FollowAsync();
        Assert.Equal([true], ready);
    }

    [Fact]
    public async Task The_page_shows_the_box_score_of_a_game_that_is_on()
    {
        var (vm, _) = await Follow();
        Assert.Equal((true, null), (vm.FlowLoading, vm.FlowMessage)); // on the way: not a word about games that haven't started
        vm.ShowLive();
        Assert.True(vm.FlowLoading);
        await vm.FollowAsync();
        Assert.False(vm.FlowLoading);

        Assert.Equal("LAL 5 \u2013 BOS 2", vm.HeaderText); // newer than the scoreboard's 3
        Assert.EndsWith("Q3 4:21", vm.SubText);
        Assert.StartsWith("Live from ESPN, updated", vm.LiveNote);
        var lakers = vm.Teams[0];
        Assert.Equal((1, "Luka Dončić", "24", "2-3"), (lakers.Starters[0].PlayerId, lakers.Starters[0].Name, lakers.Starters[0].Min, lakers.Starters[0].Fg));
        Assert.InRange(lakers.Starters[0].Score!.Value, 5, 9); // so far
        Assert.Equal(lakers.Starters[0].Score, vm.TopPlayers[0][0].Score);
        Assert.Equal([1, 1], vm.LiveShots!.Shots.Select(s => s.PlayerId)); // Pivot's id; without the player the box score doesn't have
        var before = vm.LiveShots;
        vm.ShowLive();
        Assert.Same(before, vm.LiveShots); // nothing new, nothing to draw
        Assert.Equal("Brand New", lakers.Bench[0].Name);
        Assert.True(lakers.Bench[0].PlayerId < 0); // can't be opened
        Assert.Equal(5, lakers.Totals.Pts);
        Assert.Equal([1, 2], vm.TopPlayers.Select(t => t[0].PlayerId));
        Assert.NotNull(vm.Flow);
        Assert.Null(vm.FlowMessage);
        using var db = Open();
        Assert.Empty(db.GetBoxScore("G1")); // shown, never stored
    }

    [Fact]
    public async Task A_first_request_that_fails_says_so_until_one_succeeds()
    {
        _fails = new HttpRequestException("no network");
        var (vm, _) = await Follow();
        await vm.FollowAsync();
        Assert.Equal((false, GameViewModel.NoAnswer), (vm.FlowLoading, vm.FlowMessage));
        _fails = null;
        _clock.Now += TimeSpan.FromMinutes(1);
        await vm.FollowAsync();
        Assert.Equal((false, null, 2), (vm.FlowLoading, vm.FlowMessage, vm.Teams.Count));
    }

    [Fact]
    public async Task A_game_that_hasnt_started_has_nothing_to_wait_for()
    {
        var live = new LiveScores((_, _) => Task.FromResult<IReadOnlyList<ScoreboardGame>>([]), Open, () => Task.CompletedTask, time: _clock);
        var vm = new GameViewModel(Open, new GameDetailsService(new FakeStatsClient(), Open), live: live, feed: Feed());
        vm.Load("G1");
        Assert.Equal((false, GameViewModel.BeforeTipOff), (vm.FlowLoading, vm.FlowMessage));
        await vm.LastLoad!; // the preview
        Assert.NotNull(vm.Preview);
    }

    [Fact]
    public async Task A_sync_that_brings_no_result_keeps_the_box_score_and_one_that_does_replaces_it()
    {
        var (vm, _) = await Follow();
        await vm.FollowAsync();
        vm.Refresh();
        Assert.Equal(2, vm.Teams.Count);
        Assert.NotNull(vm.Flow);

        using (var db = Open())
        {
            db.UpsertGames([new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 2, 8), Bos, Lal, 100, 110)]);
            db.UpsertPlayerGameLines([new PlayerGameLine("G1", 1, Lal, 36, 40, 5, 1, 4, 5, 1, 1, 2, 2, 10, 20, 2, 6, 2, 3, 10)]);
        }
        vm.Refresh();
        await vm.LastLoad!;
        Assert.Null(vm.LiveShots);
        Assert.Equal("LAL 110 \u2013 BOS 100", vm.HeaderText);
        Assert.Equal("", vm.LiveNote);
        var luka = vm.Teams[0].Starters.Concat(vm.Teams[0].Bench).Single();
        Assert.Equal(40, luka.Pts);
        using (var db = Open()) Assert.Equal(db.GetScore("G1", 1), luka.Score); // NBA.com's box score settles it
        await vm.FollowAsync();
        Assert.Equal(1, _asked);
    }

    [Fact]
    public async Task Asks_at_most_every_ten_seconds_and_backs_off_after_failures()
    {
        var feed = Feed();
        Assert.True(await feed.TickAsync("77"));
        Assert.False(await feed.TickAsync("77"));
        Assert.Equal(1, _asked);
        _fails = new HttpRequestException("no network");
        _clock.Now += LiveBoxFeed.Interval;
        await feed.TickAsync("77"); // fails: 30 s
        _clock.Now += LiveBoxFeed.Interval;
        await feed.TickAsync("77");
        Assert.Equal(2, _asked);
        _clock.Now += LiveBoxFeed.Interval;
        _fails = new HttpRequestException("slow down", null, HttpStatusCode.TooManyRequests);
        await feed.TickAsync("77"); // fails: 60 s
        Assert.Equal(3, _asked);
        Assert.NotNull(feed.Box);
        Assert.False(feed.IsStale);
        _clock.Now += TimeSpan.FromMinutes(3);
        Assert.True(feed.IsStale);
        _fails = null;
        Assert.True(await feed.TickAsync("77"));
        Assert.False(feed.IsStale);
    }

    [Fact]
    public async Task After_the_final_whistle_it_stops_asking()
    {
        _json = Summary(Over);
        var feed = Feed();
        await feed.TickAsync("77");
        _clock.Now += TimeSpan.FromHours(1);
        await feed.TickAsync("77");
        Assert.Equal(1, _asked);
        Assert.False(feed.IsStale);
    }

    [Fact]
    public async Task An_old_answer_says_so_and_switching_live_scores_off_removes_it()
    {
        var (vm, live) = await Follow();
        await vm.FollowAsync();
        _fails = new HttpRequestException("no network");
        _clock.Now += TimeSpan.FromMinutes(4);
        await vm.FollowAsync();
        Assert.True(vm.LiveIsStale);
        Assert.StartsWith("Out of date", vm.LiveNote);
        Assert.Equal(2, vm.Teams.Count);

        _on = false;
        await live.TickAsync();
        vm.ShowLive();
        Assert.Empty(vm.Teams);
        Assert.Null(vm.Live);
        Assert.Equal("", vm.LiveNote);
        Assert.Equal(GameViewModel.NoBoxScoreMessage, vm.FlowMessage);
    }

    // ---- The score popup ----

    [Fact]
    public async Task The_popup_shows_the_score_and_the_top_scorers_so_far()
    {
        var (vm, _) = await Follow();
        var first = ScoreCard.From(vm)!;
        Assert.Equal(("Q3 4:40", true, 3, 2), (first.Status, first.IsLive, first.Away.Pts, first.Home.Pts)); // the scoreboard's, before the box score
        Assert.Equal("", first.Away.LeaderLine);

        await vm.FollowAsync();
        var card = ScoreCard.From(vm)!;
        Assert.Equal(("Q3 4:21", true, "LAL", 5, "BOS", 2), (card.Status, card.IsLive, card.Away.Abbr, card.Away.Pts, card.Home.Abbr, card.Home.Pts));
        Assert.Equal(("Luka Dončić", "5 pts \u00b7 7 reb \u00b7 4 ast"), (card.Away.Leader!.Name, card.Away.LeaderLine));
        Assert.Equal("2 pts", card.Home.LeaderLine); // the others weren't in the answer
        Assert.False(card.Away.Lost || card.Home.Lost || card.IsOver); // not over yet
        Assert.Equal((2, 0), card.Gained(first));

        _fails = new HttpRequestException("no network");
        _clock.Now += TimeSpan.FromMinutes(4);
        await vm.FollowAsync();
        var old = ScoreCard.From(vm)!;
        Assert.False(old.IsLive);
        Assert.EndsWith("out of date", old.Status);
    }

    [Fact]
    public async Task The_popup_says_when_a_game_starts_and_who_lost()
    {
        var vm = new GameViewModel(Open, new GameDetailsService(new FakeStatsClient(), Open), zone: TimeZoneInfo.Utc, culture: CultureInfo.InvariantCulture);
        Assert.Null(ScoreCard.From(vm));
        vm.Load("G1");
        var before = ScoreCard.From(vm)!;
        Assert.Equal(("Tip-off 00:30", false, null, null), (before.Status, before.IsLive, before.Away.Pts, before.Home.Pts));

        using (var db = Open()) db.UpsertGames([new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 2, 8), Bos, Lal, 100, 110)]);
        vm.Refresh();
        await vm.LastLoad!;
        var after = ScoreCard.From(vm)!;
        Assert.StartsWith("Final", after.Status);
        Assert.Equal((false, true, false), (after.IsLive, after.Home.Lost, after.Away.Lost));
        Assert.Equal((false, true), (before.IsOver, after.IsOver));
    }

    [Fact]
    public void The_popup_is_for_games_that_are_on_or_come_today()
    {
        Assert.Equal(new DateOnly(2025, 2, 8), ScorePopups.Day(Tip.AddHours(5))); // half past midnight in New York: still last night
        Assert.Equal(new DateOnly(2025, 2, 9), ScorePopups.Day(Tip.AddHours(12)));

        using var db = Open();
        var game = db.GetGame("G1")!;
        var live = new LiveGame("G1", false, 5, 2, "Q3 4:21", "77");
        Assert.True(ScorePopups.CanFollow(game, null, Tip.AddHours(-3)));
        Assert.False(ScorePopups.CanFollow(game, null, Tip.AddDays(-2)));
        Assert.True(ScorePopups.CanFollow(game, live, Tip.AddHours(12))); // whatever the day
        Assert.False(ScorePopups.CanFollow(game with { Status = GameStatus.Postponed }, null, Tip));
        Assert.False(ScorePopups.CanFollow(game with { HomePts = 100, AwayPts = 110 }, null, Tip));

        var card = GameRows.Build(db, game, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, Tip);
        Assert.True(ScorePopups.CanFollow(card, Tip.AddHours(-3)));
        Assert.False(ScorePopups.CanFollow(card, Tip.AddDays(-2)));
        Assert.True(ScorePopups.CanFollow(card with { Live = live }, Tip.AddDays(-2)));
        Assert.False(ScorePopups.CanFollow(card with { Played = true }, Tip));
    }

    [Fact]
    public void The_popups_menu_has_the_days_games_by_tip_off()
    {
        using var db = Open();
        var day = new DateOnly(2025, 2, 8);
        db.UpsertSchedule([
            new ScheduledGame("G0", "2024-25", "Regular Season", day, Lal, Bos, Tip.AddHours(2), GameStatus.Scheduled),
            new ScheduledGame("G2", "2024-25", "Regular Season", day.AddDays(1), Lal, Bos, Tip.AddDays(1), GameStatus.Scheduled)]);
        IReadOnlyList<ScoreChoice> Choices(params LiveGame[] live) =>
            ScorePopups.Choices(db, live.ToDictionary(g => g.GameId), Tip, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);

        Assert.Equal([new ScoreChoice("G1", "LAL 5 \u2013 BOS 2", "Q3 4:21"), new ScoreChoice("G0", "BOS \u2013 LAL", "02:30")],
            Choices(new LiveGame("G1", false, 5, 2, "Q3 4:21")));
        IReadOnlyList<HintGame> Hints(params LiveGame[] live) =>
            PopupHints.Games(db, live.ToDictionary(g => g.GameId), Tip, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);
        var on = new LiveGame("G1", false, 5, 2, "Q3 4:21");
        Assert.Equal([on, null], Hints(on).Select(g => g.Live));
        Assert.Equal(Tip.AddHours(2), Hints(on)[1].TipOff);
        Assert.False(Hints(on)[1].IsFavourite);
        FavouriteTeams.Set(db, Lal, true);
        Assert.True(Hints(on)[1].IsFavourite);

        db.UpsertGames([new Game("G1", "2024-25", "Regular Season", day, Bos, Lal, 100, 110)]);
        Assert.Equal(new ScoreChoice("G1", "LAL 110 \u2013 BOS 100", "Final"), Choices()[0]);
    }
}
