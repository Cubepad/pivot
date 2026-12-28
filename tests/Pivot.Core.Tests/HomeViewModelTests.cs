using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Teams;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class HomeViewModelTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private static readonly DateOnly Today = new(2025, 2, 10);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-home-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();
    private DateOnly _today = Today;

    public HomeViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        _client.MapJson("playbyplayv3", "playbyplayv3.json").MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new(_cs);

    private TimeProvider _clock = TimeProvider.System;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private HomeViewModel Vm(GameDetailsService? details = null) => new(Open, null, details ?? new GameDetailsService(_client, Open, _clock), () => _today,
        TimeZoneInfo.Utc, System.Globalization.CultureInfo.InvariantCulture, _clock);

    private void SeedTeams()
    {
        using var db = Open();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL"),
        });
    }

    private void SeedGames(params Game[] games)
    {
        SeedTeams();
        using var db = Open();
        db.UpsertGames(games);
    }

    private static Game G(string id, DateOnly date, int? away = 100, int? home = 90) =>
        new(id, "2024-25", "Regular Season", date, Bos, Lal, away, home);

    private int FlowCalls => _client.JsonCallCount("playbyplayv3");

    [Fact]
    public async Task Milestones_come_with_the_page_and_change_with_the_games()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)));
        using (var db = Open())
        {
            db.UpsertPlayers([new Player(7, "Near", 2024, 2025)]);
            db.UpsertPlayerGameLines([new PlayerGameLine("R1", 7, Bos, 30, 4990, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)]);
        }
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var cache = new Pivot.Core.Players.MilestoneCache();
        HomeViewModel New() => new(Open, null, new GameDetailsService(_client, Open, _clock), () => _today, TimeZoneInfo.Utc,
            System.Globalization.CultureInfo.InvariantCulture, _clock, milestones: cache);
        var vm = New();
        await vm.Load();
        Assert.Equal("10 points from 5,000", Assert.Single(vm.Milestones).Text);
        var again = New();
        await again.Load();
        Assert.Same(vm.Milestones, again.Milestones); // not worked out twice
    }

    [Fact]
    public async Task On_this_day_has_the_best_of_earlier_years_one_a_player()
    {
        SeedGames(G("Y1", Today.AddYears(-1)), G("Y2", Today.AddYears(-3)), G("NEAR", Today.AddYears(-2).AddDays(1)), G("NOW", Today));
        static PlayerGameLine Pl(string game, int player, int pts) => new(game, player, Bos, 36, pts, 8, 1, 7, 6, 2, 1, 2, 2, pts / 2, pts / 2 + 6, 0, 2, 0, 0, 5);
        using (var db = Open())
        {
            db.UpsertPlayers([.. Enumerable.Range(1, 6).Select(i => new Player(i, $"P{i}", 2015, 2025))]);
            db.UpsertPlayerGameLines([Pl("Y1", 1, 40), Pl("Y2", 1, 30), Pl("Y2", 2, 36), Pl("Y1", 3, 24), Pl("Y1", 4, 6), Pl("NEAR", 5, 60), Pl("NOW", 6, 60)]);
        }
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();
        Assert.Equal([("Y1", 1), ("Y2", 2), ("Y1", 3)], vm.OnThisDay.Select(p => (p.GameId, p.PlayerId)));

        _today = new DateOnly(2025, 8, 1);
        await vm.Load();
        Assert.Empty(vm.OnThisDay);
        _today = new DateOnly(2024, 2, 29); // only leap years have the day
        await vm.Load();
        Assert.Empty(vm.OnThisDay);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Results_are_the_latest_day_with_finished_games()
    {
        SeedGames(G("OLD", new DateOnly(2025, 2, 5)), G("R1", new DateOnly(2025, 2, 8)), G("R2", new DateOnly(2025, 2, 8)),
            G("T1", Today, null, null));
        var vm = Vm();
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        await vm.Load();

        Assert.Equal(new DateOnly(2025, 2, 8), vm.ResultsDate);
        Assert.Equal(["R1", "R2"], vm.Results.Select(r => r.GameId).ToArray());
        Assert.All(vm.Results, r => Assert.Equal("Final", r.Status));
        Assert.False(vm.ResultsEmpty);
    }

    [Fact]
    public async Task Today_lists_scheduled_games_with_times()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)));
        using (var db = Open())
            db.UpsertSchedule(new[] { new ScheduledGame("T1", "2024-25", "Regular Season", Today, Bos, Lal,
                new DateTimeOffset(2025, 2, 10, 19, 30, 0, TimeSpan.Zero), GameStatus.Scheduled) });
        var vm = Vm();
        await vm.Load();

        var t = Assert.Single(vm.Today);
        Assert.Equal("T1", t.GameId);
        Assert.False(t.Played);
        Assert.Equal(new DateTime(2025, 2, 10, 19, 30, 0).ToString("t", System.Globalization.CultureInfo.InvariantCulture), t.Status);
        Assert.Equal(["R1"], vm.Results.Select(r => r.GameId).ToArray());
    }

    [Fact]
    public async Task Fresh_database_shows_every_empty_text()
    {
        var vm = Vm();
        await vm.Load();

        Assert.Null(vm.ResultsDate);
        Assert.Empty(vm.Results);
        Assert.Empty(vm.Today);
        Assert.Empty(vm.YourPlayers);
        Assert.False(vm.HasFavouritePlayers);
        Assert.Empty(vm.Standings);
        Assert.Empty(vm.YourTeams);
        Assert.False(vm.HasFavourites);
        Assert.True(vm.ResultsEmpty);
        Assert.True(vm.StandingsEmpty);
        Assert.Equal("No recent games", HomeViewModel.NoResultsText);
        Assert.Equal("Standings appear after the first sync", HomeViewModel.NoStandingsText);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Standings_snapshot_is_top_ten_per_conference()
    {
        SeedTeams();
        using (var db = Open())
        {
            db.ReplaceStandings("2023-24", new[] { new StandingRow("2023-24", Lal, "East", 1, 1, 1, .5, 0, "", "", "", "") });
            var rows = new List<StandingRow>();
            for (var i = 1; i <= 12; i++)
            {
                rows.Add(new StandingRow("2024-25", 100 + i, "East", i, 60 - i, 20 + i, .7, i, "30-10", "20-10", "7-3", "W2"));
                rows.Add(new StandingRow("2024-25", 200 + i, "West", i, 55 - i, 25 + i, .6, i, "30-10", "20-10", "7-3", "L1"));
            }
            db.ReplaceStandings("2024-25", rows);
        }
        var vm = Vm();
        await vm.Load();

        var east = vm.Standings[0].Rows;
        var west = vm.Standings[1].Rows;
        Assert.Equal(Enumerable.Range(1, 10), east.Select(r => r.Rank).ToArray());
        Assert.Equal(Enumerable.Range(1, 10), west.Select(r => r.Rank).ToArray());
        Assert.All(east, r => Assert.Equal("2024-25", r.Season));
        Assert.Equal(101, east[0].TeamId);
        Assert.Equal(201, west[0].TeamId);
        Assert.False(vm.StandingsEmpty);
    }

    [Fact]
    public async Task Your_players_show_latest_games_of_the_past_three_days()
    {
        SeedGames(G("GONE", new DateOnly(2025, 2, 6)), G("OLD", new DateOnly(2025, 2, 7)), G("NEW", new DateOnly(2025, 2, 8)), G("DNP", new DateOnly(2025, 2, 9)));
        using (var db = Open())
        {
            db.UpsertPlayers([new Player(1, "Ann One", 2000, 2025), new Player(2, "Bob Two", 2000, 2025), new Player(3, "Cal New", 2024, 2025), new Player(4, "Dee Hurt", 2000, 2025)]);
            PlayerGameLine Line(string game, int player, int pts, double min) => new(game, player, Bos, min, pts, 5, 1, 4, 3, 0, 0, 1, 1, 5, 9, 1, 2, 2, 2, 4);
            db.UpsertPlayerGameLines([Line("OLD", 1, 30, 30), Line("NEW", 1, 22, 33), Line("DNP", 1, 0, 0), Line("OLD", 2, 11, 20), Line("GONE", 4, 40, 40), Line("DNP", 4, 0, 0)]);
            foreach (var id in new[] { 2, 4, 1, 3, 99 }) Pivot.Core.Players.FavouritePlayers.Set(db, id, true);
        }
        var vm = Vm();
        await vm.Load();

        Assert.Equal([("Bob Two", "OLD", 11), ("Ann One", "NEW", 22)], vm.YourPlayers.Select(p => (p.Name, p.GameId, p.Pts)));
        Assert.True(vm.HasFavouritePlayers);
        Assert.False(vm.HasFavourites); // that is about teams

        using (var db = Open())
            foreach (var id in new[] { 1, 2 }) Pivot.Core.Players.FavouritePlayers.Set(db, id, false);
        await vm.Load();
        Assert.Equal((0, true), (vm.YourPlayers.Count, vm.HasFavouritePlayers)); // nobody lately: not the same as no favourites
    }

    [Fact]
    public async Task Missing_flows_are_fetched_one_at_a_time_and_fill_rows()
    {
        var day = new DateOnly(2025, 2, 8);
        SeedGames(G("R1", day), G("R2", day), G("R3", day));
        var vm = Vm();
        var seenFilledAtCall = new List<int>();
        _client.OnCall = c =>
        {
            if (c.Endpoint != "playbyplayv3") return;
            lock (seenFilledAtCall) seenFilledAtCall.Add(vm.Results.Count(r => r.Sparkline != null));
        };
        await vm.Load();

        Assert.Equal(3, FlowCalls);
        Assert.All(vm.Results, r => Assert.NotNull(r.Sparkline));
        // Each fetch began only after the previous game's row was filled: strictly one at a time.
        Assert.Equal([0, 1, 2], seenFilledAtCall.ToArray());
    }

    [Fact]
    public async Task Flow_pass_is_capped_at_fifteen_games()
    {
        var day = new DateOnly(2025, 2, 8);
        SeedGames(Enumerable.Range(1, 17).Select(i => G($"R{i:00}", day)).ToArray());
        var vm = Vm();
        await vm.Load();

        Assert.Equal(15, FlowCalls);
        Assert.Equal(15, vm.Results.Count(r => r.Sparkline != null));
    }

    [Fact]
    public async Task Unplayed_and_unavailable_games_are_never_fetched()
    {
        var day = new DateOnly(2025, 2, 8);
        SeedGames(G("OK", day), G("GONE", day), G("LATER", day, null, null), G("T1", Today, null, null));
        using (var db = Open()) db.MarkFlowUnavailable("GONE", DateTimeOffset.UtcNow);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(1, FlowCalls);
        Assert.Equal("OK", _client.Calls.Single(c => c.Endpoint == "playbyplayv3").Parameters["GameID"]);
        Assert.Null(vm.Results.Single(r => r.GameId == "GONE").Sparkline);
    }

    [Fact]
    public async Task Unavailable_mark_expires_after_the_services_window()
    {
        var day = new DateOnly(2025, 2, 8);
        SeedGames(G("GONE", day));
        using (var db = Open()) db.MarkFlowUnavailable("GONE", new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero));

        _clock = new FixedTime(new DateTimeOffset(2025, 2, 10, 0, 0, 0, TimeSpan.Zero));
        await Vm().Load();
        Assert.Equal(0, FlowCalls); // marked 9 days ago: still believed

        _clock = new FixedTime(new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero));
        await Vm().Load();
        Assert.Equal(1, FlowCalls); // marked 59 days ago: asked again
    }

    [Fact]
    public async Task Pass_stops_at_the_first_failed_fetch()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)), G("R2", new DateOnly(2025, 2, 8)), G("R3", new DateOnly(2025, 2, 8)));
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();

        Assert.Equal(1, FlowCalls);
        Assert.Equal(3, vm.Results.Count);
    }

    [Fact]
    public async Task Empty_texts_wait_for_the_first_load()
    {
        var vm = Vm();
        Assert.False(vm.IsLoaded);
        await vm.Load();
        Assert.True(vm.IsLoaded);
    }

    [Fact]
    public async Task Newer_load_cancels_the_flow_pass()
    {
        var day = new DateOnly(2025, 2, 8);
        SeedGames(G("R1", day), G("R2", day), G("R3", day));
        var gate = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _client.JsonGate = gate.Task;
        _client.OnCall = c => { if (c.Endpoint == "playbyplayv3") started.TrySetResult(); };
        var svc = new GameDetailsService(_client, Open, _clock);
        var vm = Vm(svc);

        var first = vm.Load();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _today = new DateOnly(2025, 1, 1); // the newer load finds no games, so it has nothing to fetch
        var second = vm.Load();

        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10)); // the first stops without waiting on the gate
        gate.SetResult();
        // Joins the shared in-flight fetch, so the background work is over before the asserts and Dispose.
        await svc.GetAsync("R1", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, FlowCalls);
        Assert.Empty(vm.Results);
        Assert.Null(vm.ResultsDate);
    }

    [Fact]
    public async Task Cancel_stops_the_pass_and_drops_late_results()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)), G("R2", new DateOnly(2025, 2, 8)));
        var gate = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _client.JsonGate = gate.Task;
        _client.OnCall = c => { if (c.Endpoint == "playbyplayv3") started.TrySetResult(); };
        var svc = new GameDetailsService(_client, Open, _clock);
        var vm = Vm(svc);

        var load = vm.Load();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.Cancel();
        await load.WaitAsync(TimeSpan.FromSeconds(10));
        gate.SetResult();
        await svc.GetAsync("R1", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, FlowCalls);
        Assert.All(vm.Results, r => Assert.Null(r.Sparkline));
    }

    [Fact]
    public async Task RequestFlow_fills_a_result()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)));
        var vm = Vm();
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        await vm.Load();
        Assert.Null(vm.Results.Single().Sparkline);

        _client.AlwaysThrow = null;
        Assert.True(await vm.RequestFlow("R1"));
        Assert.Equal(24, vm.Results.Single().Sparkline!.Count);
    }

    [Fact]
    public async Task RequestFlow_after_Cancel_changes_nothing()
    {
        SeedGames(G("R1", new DateOnly(2025, 2, 8)));
        var vm = Vm();
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        await vm.Load();
        _client.AlwaysThrow = null;

        var pending = vm.RequestFlow("R1");
        vm.Cancel();
        Assert.False(await pending);
        Assert.Null(vm.Results.Single().Sparkline);

        // The shared fetch ignores the caller's token and still caches; let it finish before the db file goes.
        for (var i = 0; i < 100; i++)
        {
            using var db = Open();
            var st = db.GetDetailsState("R1");
            if (st.FlowCached && st.StartersCached) break;
            await Task.Delay(50);
        }
        await Task.Delay(100);
        Assert.Null(vm.Results.Single().Sparkline); // and its late result still changed nothing
    }

    // ---- Your teams, favourites, standings, headline ----

    private static readonly DateTimeOffset Noon = new(2025, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Sat8 = new(2025, 2, 8);

    private void FixNow() => _clock = new FixedTime(Noon);

    private void Favourite(params int[] ids)
    {
        using var db = Open();
        foreach (var id in ids) FavouriteTeams.Set(db, id, true);
    }

    private void Fin(string id, DateOnly date, int home, int away, int hp = 100, int ap = 90)
    {
        using var db = Open();
        db.UpsertGames([new Game(id, "2024-25", "Regular Season", date, home, away, hp, ap)]);
    }

    private void Sched(string id, DateOnly date, int home, int away, DateTimeOffset? start, int status = GameStatus.Scheduled)
    {
        using var db = Open();
        db.UpsertSchedule([new ScheduledGame(id, "2024-25", "Regular Season", date, home, away, start, status)]);
    }

    private static void Seed30Standings(PivotDb db)
    {
        var rows = new List<StandingRow>();
        for (var i = 1; i <= 15; i++)
        {
            rows.Add(new StandingRow("2024-25", 100 + i, "East", i, 60 - i, 20 + i, .7, i, "", "", "", ""));
            rows.Add(new StandingRow("2024-25", 200 + i, "West", i, 55 - i, 25 + i, .6, i, "", "", "", ""));
        }
        db.ReplaceStandings("2024-25", rows);
    }

    [Fact]
    public async Task No_favourites_shows_top_ten_east_and_west()
    {
        using (var db = Open()) Seed30Standings(db);
        var vm = Vm();
        await vm.Load();

        Assert.False(vm.HasFavourites);
        Assert.Empty(vm.YourTeams);
        Assert.Equal(["East", "West"], vm.Standings.Select(t => t.Conference).ToArray());
        Assert.All(vm.Standings, t => Assert.Equal(10, t.Rows.Count));
    }

    [Fact]
    public async Task Your_teams_uses_next_game_within_24_hours()
    {
        FixNow();
        Fin("Y", new DateOnly(2025, 2, 9), Bos, Lal);
        Sched("NEXT", Today, Bos, Lal, Noon.AddHours(5));
        Favourite(Bos);
        var vm = Vm();
        await vm.Load();

        var next = Assert.Single(vm.YourTeams);
        Assert.Equal(("NEXT", "Today"), (next.GameId, next.Day));
        Assert.Empty(vm.Today); // it isn't repeated there
        Assert.True(vm.HasFavourites);
        Assert.True(next.AwayFavourite ^ next.HomeFavourite); // Boston only
        Assert.Equal(["Y"], vm.Results.Select(g => g.GameId).ToArray());

        Sched("EARLY", new DateOnly(2025, 2, 11), 41, 42, Noon.AddHours(20));
        Favourite(41);
        await vm.Load();
        Assert.Equal([("NEXT", "Today"), ("EARLY", "Tue 11 Feb")], vm.YourTeams.Select(g => (g.GameId, g.Day)));
    }

    [Fact]
    public async Task Your_teams_uses_last_result_when_next_game_is_later()
    {
        FixNow();
        Fin("Y", new DateOnly(2025, 2, 9), Bos, Lal);
        Sched("LATER", new DateOnly(2025, 2, 11), Bos, Lal, Noon.AddHours(30));
        Favourite(Bos);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["Y"], vm.YourTeams.Select(g => g.GameId).ToArray());
    }

    [Fact]
    public async Task Your_teams_live_game_counts()
    {
        FixNow();
        Fin("Y", new DateOnly(2025, 2, 9), Bos, Lal);
        Sched("LIVE", Today, Bos, Lal, Noon.AddHours(-4), GameStatus.Live);
        Favourite(Bos);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["LIVE"], vm.YourTeams.Select(g => g.GameId).ToArray());
        Assert.Empty(vm.Today);
    }

    [Fact]
    public async Task Today_has_the_games_under_way_first_then_those_to_come_then_the_finished_ones()
    {
        FixNow();
        Fin("DONE", Today, 41, 42);
        Fin("DONE2", Today, Bos, 43);
        Sched("LATER", Today, 45, 46, Noon.AddHours(6));
        Sched("SOON", Today, 47, 48, Noon.AddHours(2));
        Sched("MINE", Today, 49, Lal, Noon.AddHours(8));
        Sched("OFF", Today, 61, 62, Noon.AddHours(1), GameStatus.Postponed);
        Sched("ON", Today, 51, 52, Noon.AddHours(-1), GameStatus.Live);
        Sched("TOMORROW", new DateOnly(2025, 2, 11), 44, Bos, Noon.AddHours(23));
        Sched("LATE", new DateOnly(2025, 2, 9), 53, 54, Noon.AddHours(-2), GameStatus.Live); // began before midnight
        Sched("LOST", new DateOnly(2025, 2, 9), 55, 56, Noon.AddHours(-9), GameStatus.Live); // never got its result
        Fin("Y", new DateOnly(2025, 2, 9), 57, 58);
        Favourite(Bos, Lal);
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["TOMORROW", "MINE"], vm.YourTeams.Select(g => g.GameId).ToArray());
        Assert.Equal(["LATE", "ON", "SOON", "LATER", "DONE2", "OFF", "DONE"], vm.Today.Select(g => g.GameId).ToArray());
        Assert.Equal(new DateOnly(2025, 2, 9), vm.ResultsDate); // today's results are under Today
        Assert.Equal(["LOST", "Y"], vm.Results.Select(g => g.GameId).ToArray());
        Assert.Equal("7 games today", vm.Headline);
        Assert.Same(vm.Today, HomeViewModel.First(vm.Today)); // no button for a single game
        // Six at first: what is on and the favourites' games always, then the rest in order.
        List<GameListItem> nine = [.. vm.Today.Where(g => g.GameId != "DONE2"), .. vm.Today.Skip(5), vm.Today[4]];
        Assert.Equal(["LATE", "ON", "SOON", "LATER", "OFF", "DONE2"], HomeViewModel.First(nine).Select(g => g.GameId).ToArray());
    }

    [Fact]
    public async Task Your_teams_offseason_shows_last_game_of_latest_season()
    {
        FixNow();
        Fin("OLD", new DateOnly(2024, 6, 1), Bos, Lal);
        Fin("LAST", new DateOnly(2024, 6, 20), Bos, Lal);
        Favourite(Bos);
        var vm = Vm();
        await vm.Load();

        var card = Assert.Single(vm.YourTeams);
        Assert.Equal("LAST", card.GameId);
        Assert.EndsWith(" · Thu 20 Jun", card.Status); // the fetched flow's status text keeps the day
    }

    [Fact]
    public async Task Favourite_without_games_gets_no_card()
    {
        FixNow();
        Favourite(999);
        var vm = Vm();
        await vm.Load();

        Assert.Empty(vm.YourTeams);
        Assert.Null(vm.ErrorMessage);
        Assert.True(vm.IsLoaded);
    }

    [Fact]
    public async Task Two_favourites_in_one_game_share_a_card()
    {
        FixNow();
        Fin("G", Sat8, Bos, Lal);
        Favourite(Lal, Bos);
        var vm = Vm();
        await vm.Load();

        var card = Assert.Single(vm.YourTeams);
        Assert.True(card.AwayFavourite && card.HomeFavourite);
    }

    [Fact]
    public async Task Cards_follow_favourites_order()
    {
        FixNow();
        Fin("A", Sat8, 11, 12);
        Fin("B", Sat8, 21, 22);
        Favourite(21, 11);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["B", "A"], vm.YourTeams.Select(g => g.GameId).ToArray());
    }

    [Fact]
    public async Task Your_teams_games_are_not_repeated()
    {
        FixNow();
        Sched("T1", Today, Bos, Lal, Noon.AddHours(3));
        Sched("T2", Today, 51, 52, Noon.AddHours(4));
        Fin("R1", Sat8, 41, 42);
        Fin("R2", Sat8, 51, 52);
        Favourite(Bos, 41);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["T1", "R1"], vm.YourTeams.Select(g => g.GameId).ToArray());
        Assert.Equal(["R2"], vm.Results.Select(g => g.GameId).ToArray());
        Assert.Equal(["T2"], vm.Today.Select(g => g.GameId).ToArray());
    }

    [Fact]
    public async Task Favourite_games_sort_first_and_are_marked()
    {
        FixNow();
        Sched("T1", Today, Bos, Lal, Noon.AddHours(3));
        Fin("R1", Sat8, 51, 52);
        Fin("R2", Sat8, Bos, 53);
        Fin("R3", Sat8, 61, 62);
        Fin("R4", Sat8, 54, Bos);
        Favourite(Bos);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["R2", "R4", "R1", "R3"], vm.Results.Select(g => g.GameId).ToArray());
        Assert.Equal([true, true, false, false], vm.Results.Select(g => g.IsFavourites).ToArray());
    }

    [Fact]
    public async Task Your_teams_status_carries_the_day_when_not_today()
    {
        FixNow();
        Fin("R1", Sat8, 41, 42);
        Sched("LIVE", Today, 51, 52, Noon.AddHours(-1), GameStatus.Live);
        Favourite(41, 51);
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();

        Assert.Equal("Final · Sat 8 Feb", vm.YourTeams[0].Status);
        Assert.DoesNotContain("·", vm.YourTeams[1].Status);
        Assert.Equal(["Sat 8 Feb", "Today"], vm.YourTeams.Select(g => g.Day).ToArray());
        Assert.Equal("Final", GameRows.StatusWithoutDay(vm.YourTeams[0]));
        Assert.Equal("Live", GameRows.StatusWithoutDay(vm.YourTeams[1]));
        Assert.Equal("", vm.YourTeams[1].TipOff);
    }

    [Fact]
    public async Task Your_teams_cards_carry_the_tip_off_and_each_teams_place()
    {
        FixNow();
        using (var db = Open()) Seed30Standings(db);
        Sched("NEXT", Today, 103, 213, Noon.AddHours(5));
        Sched("OTHER", Today, 104, 214, Noon.AddHours(5));
        Favourite(103);
        var vm = Vm();
        await vm.Load();

        var card = Assert.Single(vm.YourTeams);
        Assert.NotEqual("", card.TipOff);
        Assert.Equal(card.Status, card.TipOff);
        Assert.Contains("3rd in the East", card.AwayRecord + card.HomeRecord);
        Assert.Contains("13th in the West", card.AwayRecord + card.HomeRecord);
        Assert.All(vm.Results.Concat(vm.Today), g => Assert.Equal("", g.Day + g.AwayRecord + g.HomeRecord));
    }

    [Fact]
    public async Task Standings_show_both_conferences_and_add_favourites_below_the_top_ten()
    {
        using (var db = Open()) Seed30Standings(db);
        Favourite(103); // in the East's top ten: nothing to add
        Favourite(213);
        Favourite(215);
        var vm = Vm();
        await vm.Load();

        Assert.Equal(["East", "West"], vm.Standings.Select(t => t.Conference).ToArray());
        Assert.Equal(Enumerable.Range(1, 10), vm.Standings[0].Rows.Select(r => r.Rank));
        Assert.Equal([.. Enumerable.Range(1, 10), 13, 15], vm.Standings[1].Rows.Select(r => r.Rank).ToArray());
        Assert.Equal([103, 213, 215], vm.Favourites.ToArray());
    }

    [Fact]
    public async Task Headline_texts()
    {
        FixNow();
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();
        Assert.Equal("No games synced yet", vm.Headline);
        Assert.Equal("Monday 10 February", vm.DateText);

        Fin("R1", Sat8, 41, 42);
        await vm.Load();
        Assert.Equal("No games today · latest results 8 Feb", vm.Headline);

        Sched("T1", Today, 51, 52, Noon.AddHours(3));
        await vm.Load();
        Assert.Equal("1 game today", vm.Headline);

        Sched("T2", Today, 53, 54, Noon.AddHours(4));
        Sched("T3", Today, 55, 56, Noon.AddHours(5));
        await vm.Load();
        Assert.Equal("3 games today", vm.Headline);
    }

    [Fact]
    public async Task Flow_targets_start_with_your_teams()
    {
        FixNow();
        Fin("F1", Sat8, 41, 42);
        var day = new DateOnly(2025, 2, 9);
        for (var i = 1; i <= 15; i++) Fin($"R{i:00}", day, 100 + i, 200 + i);
        Favourite(41);
        var vm = Vm();
        await vm.Load();

        using var db = Open();
        Assert.NotNull(db.GetFlowJson("F1"));
        Assert.Equal(15, FlowCalls);
        Assert.Null(db.GetFlowJson("R15"));
        Assert.NotNull(vm.YourTeams[0].Sparkline);
    }

    [Fact]
    public async Task RequestFlow_fills_a_your_teams_card()
    {
        FixNow();
        Fin("F1", Sat8, 41, 42);
        Favourite(41);
        _client.AlwaysThrow = new Pivot.Core.Nba.NbaApiException("offline");
        var vm = Vm();
        await vm.Load();
        Assert.Null(vm.YourTeams.Single().Sparkline);

        _client.AlwaysThrow = null;
        Assert.True(await vm.RequestFlow("F1"));
        Assert.Equal(24, vm.YourTeams.Single().Sparkline!.Count);
    }
}
