using System.Text.Json;
using Pivot.Core.Charts;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Nba;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>Rotations, win chances and excitement scores of finished games.</summary>
public sealed class GameFeedsTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private static readonly DateOnly Day = new(2026, 12, 20);

    private sealed class MovingTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-gamefeeds-{Guid.NewGuid():N}.db");
    private readonly MovingTime _clock = new();
    private readonly FakeStatsClient _client = new();
    private bool _enabled = true;
    private int _days, _games;
    private Exception? _fails;
    private WinChances? _answer = WinChances.Of([(0, 0.5), (600, 0.7), (2880, 1)]);
    private bool _swapped;

    public GameFeedsTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(Bos, "2026-27", "Boston", "Celtics", "BOS"), new TeamSeason(Lal, "2026-27", "Los Angeles", "Lakers", "LAL")]);
        db.UpsertPlayers([new Player(1, "Jaylen Brown", 2016, 2026), new Player(2, "Luka Dončić", 2018, 2026)]);
        db.UpsertGames([
            new Game("G1", "2026-27", "Regular Season", Day, Bos, Lal, 110, 100),
            new Game("G2", "2026-27", "Regular Season", Day.AddDays(8), Bos, Lal, null, null),
            new Game("OLD", "2015-16", "Regular Season", new DateOnly(2016, 1, 5), Bos, Lal, 90, 100),
            new Game("OLDEST", "1985-86", "Regular Season", new DateOnly(1986, 1, 5), Bos, Lal, 90, 100),
        ]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _file, _file + "-wal", _file + "-shm" })
            try { File.Delete(f); }
            catch (IOException) { /* a page left behind is still reading its preview or play-by-play */ }
    }

    private PivotDb Open() => new($"Data Source={_file};Pooling=False");

    // ---- Rotations ----

    private static StatsTable Table(string name, string rows) => new(name,
        ["GAME_ID", "TEAM_ID", "PERSON_ID", "IN_TIME_REAL", "OUT_TIME_REAL", "PLAYER_PTS", "PT_DIFF", "USG_PCT"],
        JsonDocument.Parse(rows).RootElement.EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.Clone()).ToArray()).ToList());

    private static IReadOnlyList<StatsTable> Rotation() =>
    [
        Table("AwayTeam", $"""[["G1",{Lal},2,0.0,7200.0,9,-4.0,0.3],["G1",{Lal},2,7200.0,9000.0,2,1.0,0.3],["G1",{Lal},2,20000.0,28800.0,7,2.0,0.3]]"""),
        Table("HomeTeam", $"""[["G1",{Bos},1,0.0,28800.0,31,10.0,0.3],["G1",{Bos},1,5.0,5.0,0,0.0,0.0]]"""),
    ];

    [Fact]
    public void Stints_come_in_seconds_without_empty_ones()
    {
        var stints = Rotations.From(Rotation());
        Assert.Equal([new Stint(1, Bos, 0, 2880, 31, 10), new Stint(2, Lal, 0, 720, 9, -4), new Stint(2, Lal, 720, 900, 2, 1), new Stint(2, Lal, 2000, 2880, 7, 2)], stints);
        Assert.Equal(stints, RotationBlob.Read(RotationBlob.Write(stints)));
        Assert.Null(RotationBlob.Read([1, 2, 3]));
        Assert.Equal(4, Rotations.Periods(stints));
        Assert.Equal(6, Rotations.Periods([new Stint(1, Bos, 0, 2880 + 600, 0, 0)]));
    }

    [Fact]
    public void A_teams_rows_follow_its_box_score_and_join_stretches_without_a_break()
    {
        static BoxRow Row(int id, string name, string min) => new(id, name, "", min, 0, 0, 0, 0, 0, 0, 0, "", "", "", "");
        var team = new BoxTeam(Lal, "LAL", "Lakers", false, [Row(2, "Luka Dončić", "30")], [Row(3, "Bench Player", "4"), Row(4, "Never Played", "")], true, Row(0, "Totals", ""));
        var rows = Rotations.Rows(team, Rotations.From(Rotation()));
        Assert.Equal(["L. Dončić", "B. Player"], rows.Select(r => r.ShortName));
        Assert.Equal([new Stint(2, Lal, 0, 900, 11, -3), new Stint(2, Lal, 2000, 2880, 7, 2)], rows[0].Stints);
        Assert.Equal((1780, 0), (rows[0].Seconds, rows[1].Seconds));
    }

    [Theory]
    [InlineData(0, false, "Q1 12:00")]
    [InlineData(720, false, "Q2 12:00")]
    [InlineData(720, true, "Q1 0:00")]
    [InlineData(2880, true, "Q4 0:00")]
    [InlineData(2881, false, "OT1 4:59")]
    [InlineData(3180, true, "OT1 0:00")]
    public void A_moment_reads_as_the_game_clock(int elapsed, bool end, string text) => Assert.Equal(text, Rotations.At(elapsed, end));

    [Fact]
    public async Task Rotations_are_fetched_once_and_only_for_finished_games_with_plays()
    {
        _client.TablesWhen = c => c.Endpoint == "gamerotation" ? Rotation() : null;
        var service = new RotationService(_client, Open, _clock);
        Assert.Equal(4, (await service.GetAsync("G1"))!.Count);
        Assert.Equal(4, (await service.GetAsync("G1"))!.Count);
        Assert.Empty((await service.GetAsync("G2"))!);
        Assert.Empty((await service.GetAsync("OLDEST"))!);
        Assert.Equal("G1", Assert.Single(_client.Calls).Parameters["GameID"]);
    }

    [Fact]
    public async Task Rotations_that_cannot_be_fetched_are_unknown_and_asked_for_again()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        var service = new RotationService(_client, Open, _clock);
        Assert.Null(await service.GetAsync("G1"));
        _client.AlwaysThrow = null;
        _client.TablesWhen = _ => Rotation();
        Assert.Equal(4, (await service.GetAsync("G1"))!.Count);
    }

    // ---- Win chances ----

    [Fact]
    public void Chances_are_put_in_the_order_of_the_game()
    {
        // The third play was added to ESPN's list late: it belongs before the second.
        var chances = WinChances.Of([(0, 0.5), (700, 0.8), (300, 0.6), (null, 0.1), (700, 0.75), (900, 0.75)])!;
        Assert.Equal([new WinPoint(0, 0.5), new WinPoint(300, 0.6), new WinPoint(700, 0.75)], chances.Points);
        Assert.Equal(0.1 + 0.2 + 0.05, chances.Swing, 6);
        Assert.Equal((0.5, 0.75), (chances.Lowest(home: true).Home, chances.Lowest(home: false).Home));
        Assert.Equal([0.5, 0.4, 0.25], chances.Swapped().Points.Select(p => p.Home));
        Assert.Equal(chances.Points, WinChanceBlob.Read(WinChanceBlob.Write(chances.Points)));
        Assert.Null(WinChanceBlob.Read([9]));
        Assert.Null(WinChances.Of([(0, 0.5)]));
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.004, "<1%")]
    [InlineData(0.624, "62%")]
    [InlineData(0.996, ">99%")]
    [InlineData(1, "100%")]
    public void A_chance_is_never_certain_before_it_is(double chance, string text) => Assert.Equal(text, WinChances.Text(chance));

    [Fact]
    public void Excitement_grows_with_the_swing_from_1_to_99()
    {
        Assert.Equal((1, 50, 99), (Excitement.Score(0), Excitement.Score(7.44), Excitement.Score(40)));
        var scores = Enumerable.Range(0, 200).Select(i => Excitement.Score(i / 10.0)).ToList();
        Assert.Equal(scores.Order(), scores);
        Assert.All(scores, s => Assert.InRange(s, 1, 99));
    }

    [Fact]
    public void The_summary_gives_the_chance_after_each_play()
    {
        using var doc = JsonDocument.Parse("""
            {"header":{"id":"77","competitions":[{"status":{"type":{"name":"STATUS_FINAL","state":"post","completed":true}},"competitors":[
              {"id":"2","homeAway":"home","score":"110"},{"id":"13","homeAway":"away","score":"100"}]}]},
             "plays":[{"id":"a","period":{"number":1},"clock":{"displayValue":"12:00"},"homeScore":0,"awayScore":0},
                      {"id":"b","period":{"number":4},"clock":{"displayValue":"0.0"},"homeScore":110,"awayScore":100}],
             "winprobability":[{"homeWinPercentage":0.55,"playId":"a"},{"homeWinPercentage":0.2,"playId":"gone"},{"playId":"b"},{"homeWinPercentage":1,"playId":"b"}]}
            """);
        var chances = EspnSummary.Parse(doc.RootElement)!.Chances!;
        Assert.Equal([new WinPoint(0, 0.55), new WinPoint(2880, 1)], chances.Points);
        using var none = JsonDocument.Parse(doc.RootElement.GetRawText().Replace("winprobability", "other"));
        Assert.Null(EspnSummary.Parse(none.RootElement)!.Chances);
    }

    private WinChanceService Service() => new(
        (day, _) =>
        {
            Interlocked.Increment(ref _days);
            if (_fails is not null) throw _fails;
            Assert.Equal(Day, day);
            var (home, away) = _swapped ? (Lal, Bos) : (Bos, Lal);
            return Task.FromResult<IReadOnlyList<ScoreboardGame>>([new ScoreboardGame(away, home, 100, 110, true, "Final", "77")]);
        },
        (id, _) =>
        {
            Interlocked.Increment(ref _games);
            Assert.Equal("77", id);
            return Task.FromResult<LiveBox?>(new LiveBox(new ScoreboardGame(Lal, Bos, 100, 110, true, "Final", "77"), [], null, [], [], _answer));
        }, Open, () => _enabled, _clock);

    [Fact]
    public async Task Win_chances_are_fetched_once_and_give_the_game_its_excitement()
    {
        var service = Service();
        Assert.Equal(_answer!.Points, (await service.GetAsync("G1"))!.Points);
        _enabled = false; // what is stored shows either way
        Assert.Equal(_answer.Swing, (await service.GetAsync("G1"))!.Swing);
        Assert.Equal((1, 1), (_days, _games));
        using var db = Open();
        Assert.Equal(Excitement.Score(_answer.Swing), db.GetExcitement("G1"));
        var row = GameRows.Build(db, db.GetGame("G1")!, TimeZoneInfo.Utc, System.Globalization.CultureInfo.InvariantCulture, _clock.Now);
        Assert.Equal(Excitement.Score(_answer.Swing), row.Excitement);
        Assert.Contains("excitement", GameRows.AccessibleName(row));
        Assert.Empty(GameRows.WithoutExcitement([row]));
    }

    [Fact]
    public async Task Only_finished_games_since_2017_are_asked_about_and_only_when_allowed()
    {
        var service = Service();
        Assert.Null(await service.GetAsync("G2"));
        Assert.Null(await service.GetAsync("OLD"));
        _enabled = false;
        Assert.Null(await service.GetAsync("G1"));
        Assert.Equal((0, 0), (_days, _games));
    }

    [Fact]
    public async Task A_game_with_the_teams_the_other_way_round_is_turned()
    {
        _swapped = true;
        var chances = await Service().GetAsync("G1");
        Assert.Equal([0.5, 0.3, 0], chances!.Points.Select(p => Math.Round(p.Home, 3)));
    }

    [Fact]
    public async Task A_game_without_chances_is_asked_about_again_later()
    {
        _answer = null;
        var service = Service();
        Assert.Null(await service.GetAsync("G1"));
        Assert.Null(await service.GetAsync("G1"));
        Assert.Equal(1, _games);
        _clock.Now += TimeSpan.FromHours(2); // it was played yesterday
        await service.GetAsync("G1");
        Assert.Equal(2, _games);
        _clock.Now += TimeSpan.FromDays(10); // believed for longer once the game is old
        await service.GetAsync("G1");
        Assert.Equal(2, _games);
    }

    [Fact]
    public async Task After_a_failure_ESPN_gets_a_minutes_rest()
    {
        _fails = new HttpRequestException("offline");
        var service = Service();
        Assert.Null(await service.GetAsync("G1"));
        _fails = null;
        Assert.Null(await service.GetAsync("G1"));
        Assert.Equal(1, _days);
        _clock.Now += TimeSpan.FromMinutes(2);
        Assert.NotNull(await service.GetAsync("G1"));
        Assert.Equal((2, 1), (_days, _games));
    }

    [Fact]
    public async Task The_games_page_fills_in_the_excitement_of_its_day()
    {
        var vm = new GamesViewModel(Open, () => Day, chances: Service());
        vm.Load();
        Assert.Null(Assert.Single(vm.Games).Excitement);
        await vm.LastFill;
        Assert.Equal(Excitement.Score(_answer!.Swing), Assert.Single(vm.Games).Excitement);
    }

    [Fact]
    public async Task A_finished_games_page_has_its_chances_and_rotation()
    {
        _client.MapJson("playbyplayv3", "playbyplayv3.json").MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");
        _client.TablesWhen = c => c.Endpoint == "gamerotation" ? Rotation() : null;
        var vm = new GameViewModel(Open, new GameDetailsService(_client, Open), chances: Service(), rotations: new RotationService(_client, Open));
        vm.Load("G1");
        Assert.True(vm.StintsLoading);
        await vm.LastLoad!;
        Assert.False(vm.StintsLoading);
        Assert.Equal(4, vm.Stints!.Count);
        Assert.Equal(Excitement.Score(_answer!.Swing), vm.Excitement);
        vm.Load("G2");
        Assert.Equal((null, null, null), (vm.Chances, vm.Stints, vm.Excitement));
    }

    [Fact]
    public void The_chance_chart_puts_the_home_teams_win_on_top()
    {
        var g = FlowLayout.Build(WinChances.Of([(0, 0.5), (720, 0.75), (2880, 1)])!, 4, null, 400, 200);
        Assert.Equal([(0.0, 100.0), (100, 100), (100, 50), (400, 50), (400, 0), (400, 0)], g.Steps);
        Assert.Equal((100.0, 4), (g.ZeroY, g.PeriodMarks.Count));
    }

    [Fact]
    public void A_dropped_game_takes_its_feeds_along()
    {
        using var db = Open();
        db.UpsertSchedule([new ScheduledGame("S1", "2026-27", "Regular Season", Day.AddDays(20), Bos, Lal, _clock.Now.AddDays(20), GameStatus.Scheduled)]);
        db.SaveWinChances("S1", _answer, _clock.Now);
        db.SaveRotation("S1", [new Stint(1, Bos, 0, 5, 0, 0)], _clock.Now);
        db.DeleteStaleSchedule("2026-27", []);
        Assert.Null(db.GetWinChances("S1"));
        Assert.Null(db.GetRotation("S1"));
    }
}
