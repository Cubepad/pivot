using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.Stats;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class CompareViewModelTests : IDisposable
{
    private const int T1 = 1610612747, T2 = 1610612744;
    private const int A = 2544, B = 201935, C = 900001, Old = 900009;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-compare-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();

    public CompareViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertPlayers(new[]
        {
            new Player(A, "LeBron James", 2003, 2025),
            new Player(B, "James Harden", 2009, 2025),
            new Player(C, "Cee Third", 2015, 2025),
            new Player(900004, "Dee Fourth", 2015, 2025),
            new Player(900005, "Eee Fifth", 2015, 2025),
            new Player(Old, "Old Timer", 1990, 2001),
        });
        db.UpsertGames(new[]
        {
            new Game("G1", "2024-25", "Regular Season", new DateOnly(2024, 10, 22), T1, T2, 110, 100),
            new Game("G2", "2024-25", "Regular Season", new DateOnly(2025, 1, 10), T2, T1, 105, 99),
        });
        db.UpsertTeamGameLines(new[]
        {
            Team("G1", T1, true), Team("G1", T2, false), Team("G2", T2, true), Team("G2", T1, false),
        });
        db.UpsertPlayerGameLines(new[]
        {
            Pl("G1", A, T1, 30), Pl("G1", B, T2, 20), Pl("G2", A, T1, 32), Pl("G2", B, T2, 22),
        });
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private PivotDb Open() => new(_cs);

    private static TeamGameLine Team(string g, int t, bool home) =>
        new(g, t, home, home, 100, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0);

    private static PlayerGameLine Pl(string g, int p, int t, int pts) =>
        new(g, p, t, 30, pts, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 0);

    private CompareViewModel Vm(Pivot.Core.Nba.INbaStatsClient? client = null, Action<Action>? dispatch = null) =>
        new(Open, new PlayerBioService(client ?? _client, Open), () => new DateOnly(2025, 3, 1), dispatch);

    [Fact]
    public void Add_rejects_duplicates_fifth_and_unknown()
    {
        var vm = Vm();
        Assert.True(vm.AddPlayer(A));
        Assert.False(vm.AddPlayer(A));
        Assert.False(vm.AddPlayer(123456));
        Assert.True(vm.AddPlayer(B));
        Assert.True(vm.AddPlayer(C));
        Assert.True(vm.AddPlayer(900004));
        Assert.False(vm.AddPlayer(900005));
        Assert.Equal(new[] { A, B, C, 900004 }, vm.Players.Select(p => p.PlayerId));
        Assert.Equal("2003–2026", vm.Players[0].Years);
    }

    [Fact]
    public void Remove_all_shows_pick_prompt()
    {
        var vm = Vm();
        Assert.True(vm.IsEmpty);
        Assert.Equal("Pick players to compare", vm.Message);
        vm.AddPlayer(A);
        Assert.False(vm.IsEmpty);
        Assert.NotNull(vm.SeasonData);
        vm.RemovePlayer(A);
        Assert.True(vm.IsEmpty);
        Assert.Equal("Pick players to compare", vm.Message);
        Assert.Null(vm.SeasonData);
        Assert.Null(vm.H2HData);
        Assert.Null(vm.CareerData);
    }

    [Fact]
    public void Mode_is_remembered_through_settings()
    {
        Assert.Equal("Season", Vm().Mode);
        Vm().Mode = "Career";
        Assert.Equal("Career", Vm().Mode);
    }

    [Fact]
    public void Switching_mode_keeps_players_and_computes_only_active_mode()
    {
        var vm = Vm();
        vm.AddPlayer(A);
        vm.AddPlayer(B);
        Assert.NotNull(vm.SeasonData);
        vm.Mode = "HeadToHead";
        Assert.Equal(2, vm.Players.Count);
        Assert.NotNull(vm.H2HData);
        Assert.Null(vm.SeasonData);
        Assert.Null(vm.CareerData);
        Assert.Equal(new[] { "G1", "G2" }, vm.H2HData!.Games.Select(g => g.GameId));
        Assert.Null(vm.Message);
    }

    [Fact]
    public void Changing_view_recalculates_values()
    {
        var vm = Vm();
        vm.AddPlayer(A);
        var perGame = vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values[0];
        vm.View = StatView.Totals;
        var totals = vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values[0];
        Assert.Equal(31, perGame);
        Assert.Equal(62, totals);
    }

    [Fact]
    public void Messages_for_empty_season_and_h2h_cases()
    {
        var vm = Vm();
        vm.AddPlayer(C);
        Assert.Equal("No games for these players in 2024-25", vm.Message);
        vm.Mode = "HeadToHead";
        Assert.Equal("Add another player for head-to-head", vm.Message);
        vm.AddPlayer(Old);
        Assert.Equal("These players never faced each other", vm.Message);
    }

    [Fact]
    public async Task Career_loads_missing_bios_once_then_recalculates()
    {
        var vm = Vm();
        vm.AddPlayer(A);
        vm.AddPlayer(Old);
        vm.Mode = "Career";
        await vm.LoadBiosAsync();
        await vm.LoadBiosAsync();
        vm.Mode = "Season";
        vm.Mode = "Career";
        await vm.LoadBiosAsync();

        // The fixture always answers with player 2544 (A). Fetches run in parallel, so when Old's lands first it caches
        // A's bio and A's own fetch is served from that cache: A is requested at most once, Old exactly once.
        var requested = _client.Calls.Where(c => c.Endpoint == "commonplayerinfo")
            .Select(c => int.Parse(c.Parameters["PlayerID"])).ToList();
        Assert.Single(requested, Old);
        Assert.True(requested.Count(id => id == A) <= 1);
        Assert.All(requested, id => Assert.Contains(id, new[] { A, Old }));
        using var db = Open();
        Assert.NotNull(db.GetPlayerBio(A));
        Assert.Equal(CareerAxis.Age, vm.CareerData!.Axis);
        Assert.Contains("Career stats from 1996-97 on", vm.Message);
        Assert.DoesNotContain("Ages unavailable", vm.Message);
    }

    private sealed class GatedClient(FakeStatsClient inner, Task gate) : Pivot.Core.Nba.INbaStatsClient
    {
        public async Task<IReadOnlyList<Pivot.Core.Nba.StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
            Pivot.Core.Nba.RequestOptions? options = null)
        {
            await gate;
            return await inner.GetAsync(endpoint, parameters, ct, options);
        }

        public async Task<System.Text.Json.JsonElement> GetJsonAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
            Pivot.Core.Nba.RequestOptions? options = null)
        {
            await gate;
            return await inner.GetJsonAsync(endpoint, parameters, ct, options);
        }
    }

    [Fact]
    public async Task Awaiting_load_bios_while_one_is_in_flight_still_recalculates()
    {
        var gate = new TaskCompletionSource();
        var queue = new List<Action>(); // a deferring dispatcher: nothing runs until the test says so
        var twoQueued = new TaskCompletionSource();
        var vm = Vm(new GatedClient(_client, gate.Task), a =>
        {
            lock (queue) { queue.Add(a); if (queue.Count >= 2) twoQueued.TrySetResult(); }
        });
        vm.AddPlayer(A);
        vm.Mode = "Career"; // starts a background load that is blocked on the gate
        var t = vm.LoadBiosAsync();
        gate.SetResult();
        await t;
        await twoQueued.Task.WaitAsync(TimeSpan.FromSeconds(5)); // the timeout only bounds a failure
        // One recalculation from the background load and one from the explicit call itself.
        Assert.Equal(2, queue.Count);
        Assert.Equal(CareerAxis.SeasonOfCareer, vm.CareerData!.Axis);
        foreach (var a in queue.ToList()) a();
        Assert.Equal(CareerAxis.Age, vm.CareerData!.Axis);
        Assert.DoesNotContain("Ages unavailable", vm.Message);
    }

    [Fact]
    public void Unknown_mode_is_ignored_and_not_persisted()
    {
        var vm = Vm();
        vm.Mode = "HeadToHead";
        vm.Mode = "Bogus";
        Assert.Equal("HeadToHead", vm.Mode);
        using var db = Open();
        Assert.Equal("HeadToHead", db.GetSetting("compare.mode"));
        Assert.Equal("HeadToHead", Vm().Mode);
    }

    [Fact]
    public void Invalid_stored_mode_falls_back_to_season()
    {
        using (var db = Open()) db.SetSetting("compare.mode", "Nonsense");
        Assert.Equal("Season", Vm().Mode);
    }

    [Fact]
    public async Task Failed_bios_fall_back_to_season_of_career_and_never_throw()
    {
        var failing = new FakeStatsClient { AlwaysThrow = new HttpRequestException("offline") };
        var vm = Vm(failing);
        vm.AddPlayer(A);
        vm.Mode = "Career";
        await vm.LoadBiosAsync();
        Assert.Equal(CareerAxis.SeasonOfCareer, vm.CareerData!.Axis);
        Assert.Equal("Ages unavailable — showing season of career", vm.Message);
    }

    [Fact]
    public void Save_and_load_round_trip_player_order_and_mode()
    {
        var vm = Vm();
        vm.AddPlayer(B);
        vm.AddPlayer(A);
        vm.Mode = "HeadToHead";
        var id = vm.Save(null);
        Assert.True(id > 0);

        using var db = Open();
        var saved = db.GetSavedComparisons().Single();
        Assert.Equal("Harden vs James", saved.Name);
        Assert.Equal("HeadToHead", saved.Mode);

        var other = Vm();
        other.AddPlayer(C);
        other.Load(saved with { PlayerIds = new[] { A, 777, B } });
        Assert.Equal(new[] { A, B }, other.Players.Select(p => p.PlayerId));
        Assert.Equal("HeadToHead", other.Mode);
        Assert.NotNull(other.H2HData);
    }

    [Fact]
    public void Save_with_no_players_saves_nothing()
    {
        Assert.Equal(0, Vm().Save("x"));
        using var db = Open();
        Assert.Empty(db.GetSavedComparisons());
    }

    private CompareViewModel CountingVm(Func<PivotDb> openDb, Pivot.Core.Nba.INbaStatsClient? client = null) =>
        new(openDb, new PlayerBioService(client ?? _client, Open), () => new DateOnly(2025, 3, 1));

    [Fact]
    public async Task Toggles_compute_from_memory_without_reading_the_database()
    {
        var opens = 0;
        var vm = CountingVm(() => { Interlocked.Increment(ref opens); return Open(); });
        vm.AddPlayer(A);
        vm.AddPlayer(B);
        var before = vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values.ToList();
        opens = 0;

        vm.View = StatView.Totals;
        vm.View = StatView.Per36;
        vm.View = StatView.PerGame;
        vm.ChartStat = "REB";
        vm.Season = "2023-24";
        vm.Season = "2024-25";
        vm.CareerSeasonType = "Playoffs";
        vm.CareerSeasonType = "Regular Season";
        Assert.Equal(0, opens);
        Assert.Equal(before, vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values.ToList());

        vm.Mode = "HeadToHead";
        vm.Mode = "Career";
        await vm.LoadBiosAsync();
        vm.Mode = "Season";
        Assert.Equal(3, opens); // only the remembered-mode setting is written, once per switch
        Assert.Equal(before, vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values.ToList());
    }

    [Fact]
    public void Refresh_rereads_games_that_synced_since()
    {
        var vm = Vm();
        vm.AddPlayer(A);
        using (var db = Open())
        {
            db.UpsertGames(new[] { new Game("G3", "2024-25", "Regular Season", new DateOnly(2025, 2, 1), T1, T2, 120, 100) });
            db.UpsertTeamGameLines(new[] { Team("G3", T1, true), Team("G3", T2, false) });
            db.UpsertPlayerGameLines(new[] { Pl("G3", A, T1, 40) });
        }
        vm.View = StatView.Totals;
        Assert.Equal(62, vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values[0]);
        vm.Refresh();
        Assert.Equal(102, vm.SeasonData!.Rows.Single(r => r.Key == "PTS").Values[0]);
    }

    [Fact]
    public void Relative_true_shooting_uses_league_averages_reread_on_refresh()
    {
        var vm = Vm();
        vm.AddPlayer(A);
        var playerTs = 62 / (2 * (32 + 0.44 * 6));
        double? Rts() => vm.SeasonData!.Rows.Single(r => r.Key == "rTS%").Values[0];
        // Four team lines of 100 points, 80 FGA and 20 FTA.
        Assert.Equal(playerTs - 400 / (2 * (320 + 0.44 * 80)), Rts()!.Value, 10);

        using (var db = Open())
        {
            db.UpsertGames(new[] { new Game("G3", "2024-25", "Regular Season", new DateOnly(2025, 2, 1), T1, T2, 140, 140) });
            db.UpsertTeamGameLines(new[] { Team("G3", T1, true) with { Pts = 140 }, Team("G3", T2, false) with { Pts = 140 } });
        }
        vm.View = StatView.Totals; // from memory: the league figure is cached with the games
        Assert.Equal(playerTs - 400 / (2 * (320 + 0.44 * 80)), Rts()!.Value, 10);
        vm.Refresh();
        Assert.Equal(playerTs - 680 / (2 * (480 + 0.44 * 120)), Rts()!.Value, 10);
    }

    [Fact]
    public void Database_failures_set_a_message_and_never_throw()
    {
        var broken = false;
        PivotDb OpenOrFail() => broken ? throw new Microsoft.Data.Sqlite.SqliteException("disk I/O error", 10) : Open();

        var vm = CountingVm(OpenOrFail);
        vm.AddPlayer(A);
        broken = true;

        vm.Refresh();
        Assert.Equal("Couldn't read the database: disk I/O error", vm.Message);
        Assert.False(vm.IsEmpty);
        Assert.Null(vm.SeasonData);
        Assert.Null(vm.H2HData);
        Assert.Null(vm.CareerData);

        Assert.False(vm.AddPlayer(B));
        Assert.Equal("Couldn't read the database: disk I/O error", vm.Message);
        Assert.Equal(0, vm.Save("x"));
        Assert.Equal("Couldn't save: disk I/O error", vm.Message);
        vm.Mode = "HeadToHead";
        Assert.Null(vm.H2HData);
        vm.Load(new SavedComparison(1, "x", new[] { A, B }, "Career", DateTimeOffset.UtcNow));
        Assert.Equal("Couldn't read the database: disk I/O error", vm.Message);

        var fresh = CountingVm(OpenOrFail); // constructing with a broken database doesn't throw either
        Assert.True(fresh.IsEmpty);

        broken = false;
        vm.Refresh();
        Assert.Equal(new[] { A }, vm.Players.Select(p => p.PlayerId)); // the failed load kept the comparison
        Assert.DoesNotContain("database", vm.Message ?? "");
    }

    [Fact]
    public async Task Career_says_loading_ages_while_bios_are_in_flight()
    {
        var gate = new TaskCompletionSource();
        var vm = Vm(new GatedClient(new FakeStatsClient { AlwaysThrow = new HttpRequestException("offline") }, gate.Task));
        vm.AddPlayer(A);
        vm.Mode = "Career";
        Assert.Equal("Loading ages…", vm.Message);
        var t = vm.LoadBiosAsync();
        gate.SetResult();
        await t;
        Assert.Equal("Ages unavailable — showing season of career", vm.Message);
    }

    [Fact]
    public async Task Failed_bios_are_retried_on_the_next_trigger_and_successes_are_not()
    {
        var failures = 1;
        var client = new FakeStatsClient { ThrowWhen = _ => failures-- > 0 ? new HttpRequestException("offline") : null };
        var vm = Vm(client);
        vm.AddPlayer(A);
        vm.Mode = "Career";
        await vm.LoadBiosAsync(); // waits for the failed background fetch
        Assert.Equal(CareerAxis.SeasonOfCareer, vm.CareerData!.Axis);
        await vm.LoadBiosAsync(); // the next trigger retries it
        Assert.Equal(CareerAxis.Age, vm.CareerData!.Axis);
        await vm.LoadBiosAsync();
        Assert.Equal(2, client.Calls.Count(c => c.Endpoint == "commonplayerinfo"));
    }

    [Fact]
    public void Default_name_skips_name_suffixes()
    {
        using (var db = Open())
            db.UpsertPlayers(new[]
            {
                new Player(910001, "Jaren Jackson Jr.", 2018, 2025),
                new Player(910002, "Gary Payton II", 2016, 2025),
                new Player(910003, "Tim Hardaway Sr", 1989, 2002),
                new Player(910004, "Nene", 2002, 2019),
            });
        var vm = Vm();
        foreach (var id in new[] { 910001, 910002, 910003, 910004 }) vm.AddPlayer(id);
        vm.Save(null);
        using var check = Open();
        Assert.Equal("Jackson vs Payton vs Hardaway vs Nene", check.GetSavedComparisons().Single().Name);
    }

    [Fact]
    public void Seasons_lists_all_seasons_newest_first()
    {
        var vm = Vm();
        Assert.Equal("2024-25", vm.Seasons[0]);
        Assert.Equal("2024-25", vm.Season);
    }
}
