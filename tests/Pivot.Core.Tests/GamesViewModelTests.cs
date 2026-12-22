using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class GamesViewModelTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-gsvm-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public GamesViewModelTests() { _cs = $"Data Source={_path};Pooling=False"; }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new(_cs);

    private void Seed(bool games = true)
    {
        using var db = Open();
        db.Migrate();
        if (!games) return;
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertGames(new[]
        {
            new Game("A1", "2024-25", "Regular Season", new DateOnly(2025, 2, 4), Bos, Lal, 108, 112),
            new Game("A2", "2024-25", "Regular Season", new DateOnly(2025, 2, 4), Lal, Bos, null, null),
            new Game("B1", "2024-25", "Regular Season", new DateOnly(2025, 2, 8), Bos, Lal, 100, 90),
        });
    }

    private GamesViewModel Vm(DateOnly today)
    {
        var vm = new GamesViewModel(Open, () => today);
        vm.Load();
        return vm;
    }

    [Fact]
    public void Constructing_reads_nothing_and_a_failed_load_throws_to_the_caller()
    {
        var opened = 0;
        var vm = new GamesViewModel(() => { opened++; throw new InvalidOperationException("database is locked"); },
            () => new DateOnly(2025, 2, 20));

        Assert.Equal(0, opened); // the page constructs this inside Frame.Navigate: no database there
        Assert.Equal(new DateOnly(2025, 2, 20), vm.Date);
        Assert.Empty(vm.Games);
        Assert.Null(vm.Message);

        var ex = Assert.Throws<InvalidOperationException>(vm.Load);
        Assert.Equal("database is locked", ex.Message);
        Assert.Equal(new DateOnly(2025, 2, 20), vm.Date);
    }

    [Fact]
    public void Load_after_construction_shows_the_default_day()
    {
        Seed();
        var vm = new GamesViewModel(Open, () => new DateOnly(2025, 2, 20));
        Assert.Empty(vm.Games);
        vm.Load();
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);
        Assert.Single(vm.Games);
    }

    [Fact]
    public void Games_default_to_latest_date_and_step_over_empty_days()
    {
        Seed();
        var vm = Vm(new DateOnly(2025, 2, 20));
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);
        Assert.Single(vm.Games);
        Assert.True(vm.HasPrevious);
        Assert.False(vm.HasNext);
        Assert.Null(vm.Message);

        vm.Previous(); // skips the empty days between
        Assert.Equal(new DateOnly(2025, 2, 4), vm.Date);
        Assert.Equal(new[] { "A1", "A2" }, vm.Games.Select(g => g.GameId));
        Assert.False(vm.HasPrevious);
        Assert.True(vm.HasNext);
        Assert.Equal("Not final", vm.Games[1].Status);
        Assert.Equal("Final", vm.Games[0].Status);
        Assert.Equal("LAL", vm.Games[0].AwayAbbr);
        Assert.Equal(112, vm.Games[0].AwayPts);
        Assert.Equal(Lal, vm.Games[0].AwayTeamId); // the sparkline's colours need the teams and season
        Assert.Equal(Bos, vm.Games[0].HomeTeamId);
        Assert.Equal("2024-25", vm.Games[0].Season);

        vm.Next();
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);

        vm.GoTo(new DateOnly(2025, 2, 6));
        Assert.Empty(vm.Games);
        Assert.Equal("No games on this day", vm.Message);
        Assert.True(vm.HasPrevious);
        Assert.True(vm.HasNext);
    }

    [Fact]
    public void Week_counts_the_games_of_each_day_from_monday_to_sunday()
    {
        Seed();
        var vm = Vm(new DateOnly(2025, 2, 9)); // a Sunday without games: the default day is Saturday the 8th
        Assert.Equal(new DateOnly(2025, 2, 3), vm.Week[0].Date);
        Assert.Equal(new[] { 0, 2, 0, 0, 0, 1, 0 }, vm.Week.Select(d => d.Games));
        Assert.Equal(new DateOnly(2025, 2, 8), Assert.Single(vm.Week, d => d.IsShown).Date);
        Assert.Equal(new DateOnly(2025, 2, 9), Assert.Single(vm.Week, d => d.IsToday).Date);
        Assert.False(vm.HasPreviousWeek);
        Assert.False(vm.HasNextWeek);

        vm.GoTo(new DateOnly(2025, 2, 4));
        Assert.Equal(new DateOnly(2025, 2, 4), Assert.Single(vm.Week, d => d.IsShown).Date);
    }

    [Fact]
    public void Stepping_a_week_lands_on_a_day_with_games_and_skips_empty_weeks()
    {
        Seed();
        using (var db = Open())
            db.UpsertGames(new[]
            {
                new Game("C1", "2024-25", "Regular Season", new DateOnly(2025, 2, 10), Bos, Lal, null, null),
                new Game("C2", "2024-25", "Regular Season", new DateOnly(2025, 2, 14), Bos, Lal, null, null),
                new Game("D1", "2024-25", "Regular Season", new DateOnly(2025, 3, 5), Bos, Lal, null, null),
            });
        var vm = Vm(new DateOnly(2025, 2, 8));

        vm.NextWeek(); // Saturday the 15th has none; Friday is the nearest that does
        Assert.Equal(new DateOnly(2025, 2, 14), vm.Date);
        Assert.True(vm.HasPreviousWeek);
        vm.NextWeek(); // two empty weeks
        Assert.Equal(new DateOnly(2025, 3, 5), vm.Date);
        Assert.False(vm.HasNextWeek);
        vm.NextWeek(); // nothing further
        Assert.Equal(new DateOnly(2025, 3, 5), vm.Date);
        vm.PreviousWeek();
        Assert.Equal(new DateOnly(2025, 2, 14), vm.Date);
        vm.PreviousWeek();
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);
    }

    [Fact]
    public void Week_is_empty_until_something_is_synced()
    {
        Seed(games: false);
        Assert.Empty(Vm(new DateOnly(2025, 2, 8)).Week);
    }

    [Fact]
    public void No_games_synced_at_all()
    {
        Seed(games: false);
        var vm = Vm(new DateOnly(2025, 2, 20));
        Assert.Equal(new DateOnly(2025, 2, 20), vm.Date);
        Assert.Empty(vm.Games);
        Assert.Equal("No games synced yet", vm.Message);
        Assert.False(vm.HasPrevious);
        Assert.False(vm.HasNext);
    }

    [Fact]
    public void Refresh_after_first_sync_moves_to_the_latest_game_day()
    {
        Seed(games: false);
        var vm = Vm(new DateOnly(2025, 2, 20));
        Assert.Equal("No games synced yet", vm.Message);

        Seed(); // the first sync lands
        vm.Refresh();
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);
        Assert.Single(vm.Games);
        Assert.True(vm.HasPrevious);
        Assert.Null(vm.Message);
    }

    [Fact]
    public void Refresh_keeps_the_chosen_day_and_shows_new_results()
    {
        Seed();
        var vm = Vm(new DateOnly(2025, 2, 20));
        vm.GoTo(new DateOnly(2025, 2, 4));
        Assert.Equal("Not final", vm.Games[1].Status);

        using (var db = Open())
            db.UpsertGames(new[] { new Game("A2", "2024-25", "Regular Season", new DateOnly(2025, 2, 4), Lal, Bos, 99, 101) });
        vm.Refresh();
        Assert.Equal(new DateOnly(2025, 2, 4), vm.Date);
        Assert.Equal("Final", vm.Games[1].Status);
        Assert.Equal(101, vm.Games[1].AwayPts);
    }

    [Fact]
    public void Refresh_on_an_empty_day_that_gains_games_stays_there()
    {
        Seed();
        var vm = Vm(new DateOnly(2025, 2, 20));
        vm.GoTo(new DateOnly(2025, 2, 10));
        Assert.Empty(vm.Games);

        using (var db = Open())
            db.UpsertGames(new[] { new Game("C1", "2024-25", "Regular Season", new DateOnly(2025, 2, 10), Bos, Lal, 95, 94) });
        vm.Refresh();
        Assert.Equal(new DateOnly(2025, 2, 10), vm.Date);
        Assert.Equal("C1", Assert.Single(vm.Games).GameId);
    }

    [Fact]
    public void Refresh_keeps_a_picked_empty_day()
    {
        Seed();
        var vm = Vm(new DateOnly(2025, 2, 20));
        vm.GoTo(new DateOnly(2025, 2, 6));
        Assert.Equal("No games on this day", vm.Message);

        using (var db = Open())
            db.UpsertGames(new[] { new Game("D1", "2024-25", "Regular Season", new DateOnly(2025, 2, 12), Bos, Lal, 101, 99) });
        vm.Refresh();
        Assert.Equal(new DateOnly(2025, 2, 6), vm.Date);
        Assert.Equal("No games on this day", vm.Message);
    }

    [Fact]
    public void Sparkline_only_when_cached()
    {
        Seed();
        var pts = new List<ScorePoint> { new(1, 0, "12:00", 0, 0), new(1, 100, "10:20", 2, 0), new(5, 3000, "0:00", 108, 112) };
        using (var db = Open()) db.SaveFlowJson("A1", GameFlowJson.Serialize(new GameFlow(pts, 5)), DateTimeOffset.UtcNow);
        var vm = Vm(new DateOnly(2025, 2, 20));
        vm.GoTo(new DateOnly(2025, 2, 4));
        var cached = vm.Games.Single(g => g.GameId == "A1");
        Assert.NotNull(cached.Sparkline);
        Assert.Equal(24, cached.Sparkline!.Count);
        Assert.Equal("Final/OT", cached.Status);
        Assert.Null(vm.Games.Single(g => g.GameId == "A2").Sparkline);
        vm.GoTo(new DateOnly(2025, 2, 8));
        Assert.Null(vm.Games[0].Sparkline);
        Assert.Equal("Final", vm.Games[0].Status);
    }

    // ---- Scheduled games (league schedule) ----

    private static readonly TimeZoneInfo Eastern =
        TimeZoneInfo.CreateCustomTimeZone("Test Eastern", TimeSpan.FromHours(-5), "Test Eastern", "Test Eastern");
    private static readonly DateOnly Today = new(2025, 2, 20);

    private void SeedSchedule()
    {
        Seed();
        using var db = Open();
        db.UpsertSchedule(new[]
        {
            new ScheduledGame("T1", "2024-25", "Regular Season", Today, Bos, Lal, new DateTimeOffset(2025, 2, 20, 20, 0, 0, TimeSpan.Zero), 2),
            new ScheduledGame("T2", "2024-25", "Regular Season", Today, Lal, Bos, new DateTimeOffset(2025, 2, 21, 0, 30, 0, TimeSpan.Zero), 1),
            new ScheduledGame("T3", "2024-25", "Regular Season", Today, Bos, Lal, new DateTimeOffset(2025, 2, 20, 17, 0, 0, TimeSpan.Zero), 3),
            new ScheduledGame("T4", "2024-25", "Regular Season", Today, Lal, Bos, null, 1),
            new ScheduledGame("F1", "2024-25", "Regular Season", new DateOnly(2025, 3, 2), Bos, Lal, null, 1),
            new ScheduledGame("B1", "2024-25", "Regular Season", new DateOnly(2025, 2, 8), Bos, Lal, null, 3), // already logged
        });
    }

    private GamesViewModel ScheduleVm(DateOnly today, System.Globalization.CultureInfo? culture = null)
    {
        var vm = new GamesViewModel(Open, () => today, Eastern, culture ?? System.Globalization.CultureInfo.InvariantCulture);
        vm.Load();
        return vm;
    }

    [Fact]
    public void Opens_on_today_when_today_has_scheduled_games()
    {
        SeedSchedule();
        var vm = ScheduleVm(Today);
        Assert.Equal(Today, vm.Date);
        Assert.Equal(new[] { "T1", "T2", "T3", "T4" }, vm.Games.Select(g => g.GameId));
        Assert.Null(vm.Message);
        Assert.True(vm.HasNext); // the rest of the schedule
    }

    [Fact]
    public void Unplayed_games_show_live_final_tip_off_time_or_scheduled()
    {
        SeedSchedule();
        var byId = ScheduleVm(Today).Games.ToDictionary(g => g.GameId);
        Assert.Equal("Live", byId["T1"].Status);
        Assert.Equal("19:30", byId["T2"].Status); // 00:30 UTC on the 21st is 7:30 pm Eastern on the 20th
        Assert.Equal("Final", byId["T3"].Status); // final on NBA.com, score not synced yet
        Assert.Equal("Scheduled", byId["T4"].Status);
        Assert.All(byId.Values, g => Assert.Null(g.HomePts));
        Assert.All(byId.Values, g => Assert.False(g.Played));
    }

    [Fact]
    public void Tip_off_time_uses_the_cultures_short_time_pattern()
    {
        SeedSchedule();
        var us = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var t2 = ScheduleVm(Today, us).Games.Single(g => g.GameId == "T2");
        Assert.Equal(new DateTime(2025, 2, 20, 19, 30, 0).ToString("t", us), t2.Status);
    }

    [Fact]
    public void Logged_games_keep_their_final_wording_after_the_schedule()
    {
        SeedSchedule();
        var vm = ScheduleVm(Today);
        vm.GoTo(new DateOnly(2025, 2, 8));
        var b1 = Assert.Single(vm.Games);
        Assert.Equal(("Final", 90, 100, true), (b1.Status, b1.AwayPts, b1.HomePts, b1.Played));
        vm.GoTo(new DateOnly(2025, 2, 4));
        Assert.Equal("Not final", vm.Games.Single(g => g.GameId == "A2").Status); // only ever seen in a log, no score
    }

    [Fact]
    public void Next_reaches_future_game_days_and_empty_days_say_so()
    {
        SeedSchedule();
        var vm = ScheduleVm(Today);
        vm.Next();
        Assert.Equal(new DateOnly(2025, 3, 2), vm.Date);
        Assert.Equal("F1", Assert.Single(vm.Games).GameId);
        Assert.False(vm.HasNext);
        vm.Previous();
        Assert.Equal(Today, vm.Date);
        vm.GoTo(new DateOnly(2025, 2, 25));
        Assert.Equal("No games on this day", vm.Message);
    }

    [Fact]
    public void Without_games_today_opens_on_the_latest_earlier_game_day()
    {
        SeedSchedule();
        var vm = ScheduleVm(new DateOnly(2025, 2, 25));
        Assert.Equal(Today, vm.Date);
    }

    [Fact]
    public void Refresh_moves_to_today_once_the_first_schedule_sync_brings_todays_games()
    {
        Seed(); // logs only: the latest game day is 8 Feb
        var vm = ScheduleVm(Today);
        Assert.Equal(new DateOnly(2025, 2, 8), vm.Date);

        SeedSchedule(); // the sync lands today's schedule
        vm.Refresh();
        Assert.Equal(Today, vm.Date);
        Assert.Equal(4, vm.Games.Count);
    }

    [Fact]
    public void Refresh_keeps_a_day_the_user_moved_to_even_when_today_gains_games()
    {
        Seed();
        var vm = ScheduleVm(Today);
        vm.Previous();
        Assert.Equal(new DateOnly(2025, 2, 4), vm.Date);

        SeedSchedule();
        vm.Refresh();
        Assert.Equal(new DateOnly(2025, 2, 4), vm.Date);
    }

    [Fact]
    public void Postponed_game_says_postponed_instead_of_its_tip_off_time()
    {
        SeedSchedule();
        using (var db = Open())
            db.UpsertSchedule(new[] { new ScheduledGame("T2", "2024-25", "Regular Season", Today, Lal, Bos,
                new DateTimeOffset(2025, 2, 21, 0, 30, 0, TimeSpan.Zero), GameStatus.Postponed) });
        var t2 = ScheduleVm(Today).Games.Single(g => g.GameId == "T2");
        Assert.Equal("Postponed", t2.Status);
    }

    // --- flows on demand ---

    private FakeStatsClient FlowClient() => new FakeStatsClient()
        .MapJson("playbyplayv3", "playbyplayv3.json").MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");

    private GamesViewModel FlowVm(FakeStatsClient client)
    {
        Seed();
        var vm = new GamesViewModel(Open, () => new DateOnly(2025, 2, 20),
            details: new GameDetailsService(client, Open));
        vm.Load(); // B1, the latest day, played
        return vm;
    }

    [Fact]
    public async Task RequestFlow_fills_the_item_and_returns_true()
    {
        var client = FlowClient();
        var vm = FlowVm(client);
        Assert.Null(vm.Games.Single().Sparkline);

        Assert.True(await vm.RequestFlow("B1"));
        Assert.Equal(24, vm.Games.Single().Sparkline!.Count);
    }

    [Fact]
    public async Task RequestFlow_for_unplayed_or_unknown_returns_false_without_fetching()
    {
        var client = FlowClient();
        var vm = FlowVm(client);
        vm.GoTo(new DateOnly(2025, 2, 4));
        Assert.False(await vm.RequestFlow("A2")); // no score yet
        Assert.False(await vm.RequestFlow("NOPE"));
        Assert.Equal(0, client.JsonCallCount("playbyplayv3"));
    }

    [Fact]
    public async Task RequestFlow_marks_unavailable_when_nba_has_none()
    {
        var client = FlowClient().MapJsonText("playbyplayv3", """{"game":{"actions":[]}}""");
        client.TablesWhen = c => c.Endpoint == "playbyplayv2"
            ? [new Pivot.Core.Nba.StatsTable("PlayByPlay", ["EVENTNUM", "PERIOD", "PCTIMESTRING", "SCORE"],
                [[Js("1"), Js("1"), Js("\"12:00\""), Js("null")]])]
            : null;
        var vm = FlowVm(client);

        Assert.False(await vm.RequestFlow("B1"));
        var item = vm.Games.Single();
        Assert.True(item.FlowUnavailable);
        Assert.Null(item.Sparkline);
    }

    private static System.Text.Json.JsonElement Js(string text) => System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public async Task RequestFlow_already_cached_returns_true_without_fetching()
    {
        var client = FlowClient();
        var vm = FlowVm(client);
        Assert.True(await vm.RequestFlow("B1"));
        var calls = client.JsonCallCount("playbyplayv3");

        Assert.True(await vm.RequestFlow("B1"));
        Assert.Equal(calls, client.JsonCallCount("playbyplayv3"));
    }
}
