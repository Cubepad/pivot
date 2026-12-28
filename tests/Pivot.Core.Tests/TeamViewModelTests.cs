using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Teams;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class TeamViewModelTests : IDisposable
{
    private const int Sea = 1610612760, Lal = 1610612747;
    private const string Reg = "Regular Season";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-tvm-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly List<Action> _pending = [];
    private readonly List<int> _openThreads = [];

    public TeamViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = new PivotDb(_cs);
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Sea, "2005-06", "", "Seattle SuperSonics", "SEA"),
            new TeamSeason(Sea, "2007-08", "", "Seattle SuperSonics", "SEA"),
            new TeamSeason(Sea, "2008-09", "", "Oklahoma City Thunder", "OKC"),
            new TeamSeason(Lal, "2005-06", "", "Los Angeles Lakers", "LAL"),
            new TeamSeason(Lal, "2008-09", "", "Los Angeles Lakers", "LAL"),
        });
        db.UpsertPlayers(new[] { new Player(1, "Ray Allen", 1996, 2014), new Player(2, "Rashard Lewis", 1998, 2015) });
        db.UpsertGames(new[]
        {
            new Game("G1", "2005-06", Reg, new DateOnly(2006, 1, 5), Sea, Lal, 100, 98),
            new Game("G2", "2005-06", Reg, new DateOnly(2006, 1, 7), Lal, Sea, 90, 95),
            new Game("G3", "2005-06", Reg, new DateOnly(2006, 1, 9), Lal, Sea, null, null),
            new Game("G4", "2005-06", "Playoffs", new DateOnly(2006, 4, 20), Sea, Lal, 95, 101),
            new Game("H1", "2008-09", Reg, new DateOnly(2009, 1, 5), Lal, Sea, 110, 100),
        });
        db.UpsertTeamGameLines(new[]
        {
            Team("G1", Sea, true, 100), Team("G1", Lal, false, 98), Team("G2", Lal, true, 90), Team("G2", Sea, false, 95),
        });
        db.UpsertPlayerGameLines(new[]
        {
            Pl("G1", 1, Sea, 30), Pl("G2", 1, Sea, 34), Pl("G1", 2, Sea, 20),
        });
        db.ReplaceStandings("2005-06", new[]
        {
            new StandingRow("2005-06", Sea, "West", 3, 2, 0, 1, 0, "1-0", "1-0", "2-0", "W2"),
            new StandingRow("2005-06", Lal, "West", 4, 0, 2, 0, 1, "0-1", "0-1", "0-2", "L2"),
        });
        // G1 has a cached flow; G2 doesn't.
        var pts = new List<ScorePoint> { new(1, 0, "12:00", 0, 0), new(1, 100, "10:20", 2, 0), new(4, 2880, "0:00", 100, 98) };
        db.SaveFlowJson("G1", GameFlowJson.Serialize(new GameFlow(pts, 4)), DateTimeOffset.UtcNow);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open()
    {
        lock (_openThreads) _openThreads.Add(Environment.CurrentManagedThreadId);
        return new PivotDb(_cs);
    }

    private static TeamGameLine Team(string g, int t, bool home, int pts) =>
        new(g, t, home, home, pts, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0);

    private static PlayerGameLine Pl(string g, int p, int t, double min) =>
        new(g, p, t, min, 20, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 4);

    private void Defer(Action a) { lock (_pending) _pending.Add(a); }

    private TeamViewModel Vm() => new(Open, Defer);

    private void Flush()
    {
        Action[] items;
        lock (_pending) { items = _pending.ToArray(); _pending.Clear(); }
        foreach (var a in items) a();
    }

    private async Task<TeamViewModel> Loaded(TeamRef team)
    {
        var vm = Vm();
        vm.Load(team);
        await vm.LastLoad!;
        Flush();
        return vm;
    }

    [Fact]
    public async Task Calendar_holds_every_game_oldest_first_from_the_teams_side()
    {
        var vm = await Loaded(new TeamRef(Sea, "2005-06"));
        Assert.Equal(["G1", "G2", "G3", "G4"], vm.Calendar.Select(g => g.Game.GameId));
        Assert.Equal(["vs LAL", "at LAL", "at LAL", "vs LAL"], vm.Calendar.Select(g => g.Matchup));
        Assert.Equal(["100–98", "95–90", "", "95–101"], vm.Calendar.Select(g => g.Score));
        Assert.Equal([true, true, null, false], vm.Calendar.Select(g => g.Won));
        Assert.NotNull(vm.Calendar[0].Game.Sparkline);
        Assert.False(await vm.RequestFlow("G2")); // no details service
    }

    [Fact]
    public async Task RequestFlow_fills_the_calendars_game_and_ignores_unplayed_ones()
    {
        var client = new FakeStatsClient().MapJson("playbyplayv3", "playbyplayv3.json").MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");
        var vm = new TeamViewModel(Open, a => a(), details: new GameDetailsService(client, Open));
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!;
        Assert.False(await vm.RequestFlow("G3"));
        Assert.Equal(0, client.JsonCallCount("playbyplayv3"));
        Assert.True(await vm.RequestFlow("G2"));
        Assert.NotNull(vm.Calendar[1].Game.Sparkline);
    }

    [Fact]
    public async Task Loads_header_record_and_stats_off_the_ui_thread()
    {
        var vm = Vm();
        var testThread = Environment.CurrentManagedThreadId;
        vm.Load(new TeamRef(Sea, "2005-06"));
        Assert.True(vm.Loading);
        // Hold this thread until the load ends: awaiting would hand it back to the pool, which may run the load on it.
        SpinWait.SpinUntil(() => vm.LastLoad!.IsCompleted, TimeSpan.FromSeconds(10));
        await vm.LastLoad!;
        Assert.Equal("", vm.Title); // nothing applied until the dispatch runs
        Assert.True(vm.Loading);
        Assert.NotEmpty(_openThreads);
        Assert.DoesNotContain(testThread, _openThreads);
        Flush();

        Assert.False(vm.Loading);
        Assert.Null(vm.Message);
        Assert.Equal(Sea, vm.TeamId);
        Assert.Equal("2005-06", vm.Season);
        Assert.Equal("Seattle SuperSonics", vm.Title);
        Assert.Equal("SEA", vm.Abbr);
        Assert.Equal("2–0 · 3rd in the West · W2", vm.RecordText);
        Assert.Equal(new[] { "2008-09", "2005-06" }, vm.SeasonOptions);
        Assert.Equal(2, vm.Record!.Wins);
        Assert.Equal(2, vm.Trend.Count);
        Assert.Equal(13, vm.Stats.Count);
        var pts = vm.Stats[0];
        Assert.Equal(("pts", "Points", "97.5"), (pts.Key, pts.Label, pts.Value));
        Assert.Equal("1st of 2", pts.Rank);
        Assert.Equal("Opp points", vm.Stats[1].Label);
        Assert.Equal("Net rating", vm.Stats[11].Label);
        Assert.StartsWith("+", vm.Stats[11].Value);
        Assert.Equal(2, vm.Splits.Count(s => s.Group == "Location"));
        Assert.Equal(new[] { Lal }, vm.OtherTeams.Select(t => t.TeamId));
        var allen = vm.Roster.Single(r => r.PlayerId == 1);
        Assert.Equal(("Ray Allen", 2, "32.0", "20.0", "50.0%"), (allen.Name, allen.Games, allen.Min, allen.Pts, allen.FgPct));
        Assert.Equal("+4.0", allen.PlusMinus);
        Assert.Equal("33.3%", allen.Fg3Pct);
    }

    [Fact]
    public async Task The_playoffs_have_a_roster_and_a_score_of_their_own()
    {
        using (var db = new PivotDb(_cs)) db.UpsertPlayerGameLines([Pl("G4", 2, Sea, 41)]);
        var vm = await Loaded(new TeamRef(Sea, "2005-06"));
        var lewis = Assert.Single(vm.PlayoffRoster);
        Assert.Equal(("Rashard Lewis", 1, "41.0"), (lewis.Name, lewis.Games, lewis.Min));
        Assert.Equal((1, 1), (vm.PlayoffScore!.Players, vm.PlayoffScore.MinGames));
        Assert.Equal(2, vm.Roster.Count); // the regular season stays as it was
        Assert.Equal(2, vm.Roster.Single(r => r.PlayerId == 1).Games);

        vm.Load(new TeamRef(Sea, "2008-09"));
        await vm.LastLoad!;
        Flush();
        Assert.Empty(vm.PlayoffRoster);
        Assert.Null(vm.PlayoffScore);
    }

    [Fact]
    public async Task Seattle_season_uses_supersonics_name_and_history()
    {
        var vm = await Loaded(new TeamRef(Sea, "2005-06"));
        Assert.Equal("Seattle SuperSonics", vm.Title);
        Assert.Equal(2, vm.History.Count);
        Assert.Equal(("", "Seattle SuperSonics", "2005-06", "2007-08"),
            (vm.History[0].City, vm.History[0].Name, vm.History[0].FirstSeason, vm.History[0].LastSeason));
        Assert.Equal("Oklahoma City Thunder", TeamNames.Display(vm.History[1].City, vm.History[1].Name));

        var later = await Loaded(new TeamRef(Sea, null));
        Assert.Equal("2008-09", later.Season);
        Assert.Equal("Oklahoma City Thunder", later.Title);
        Assert.Equal("OKC", later.Abbr);
        Assert.Equal("0–1 · L1", later.RecordText); // no standings: no rank part
    }

    [Fact]
    public async Task Season_without_games_shows_message()
    {
        var vm = await Loaded(new TeamRef(Sea, "2015-16"));
        Assert.Equal("No games for this team in 2015-16", vm.Message);
        Assert.False(vm.NotFound);
        Assert.False(vm.Loading);
        Assert.Equal(new[] { "2008-09", "2005-06" }, vm.SeasonOptions);
        Assert.Equal("Oklahoma City Thunder", vm.Title);
        Assert.Equal("0–0", vm.RecordText);
        Assert.Empty(vm.Schedule);
        Assert.Empty(vm.Stats);
    }

    [Fact]
    public async Task Unknown_team_is_not_found()
    {
        var vm = await Loaded(new TeamRef(999, null));
        Assert.True(vm.NotFound);
        Assert.False(vm.Loading);
        Assert.Null(vm.Message);
    }

    [Fact]
    public async Task Schedule_marks_playoffs_skips_unplayed_and_uses_cached_sparklines()
    {
        var vm = await Loaded(new TeamRef(Sea, "2005-06"));
        var byId = vm.Schedule.ToDictionary(s => s.GameId);
        Assert.Equal(3, byId.Count);

        var g1 = byId["G1"];
        Assert.Equal(("W", "100–98", true, Lal), (g1.Result, g1.Score, g1.IsHome, g1.OppTeamId));
        Assert.Equal((Sea, Lal), (g1.HomeTeamId, g1.AwayTeamId));
        Assert.Equal(24, g1.Sparkline!.Count);

        var g2 = byId["G2"];
        Assert.Equal(("W", "95–90", false), (g2.Result, g2.Score, g2.IsHome));
        Assert.Equal((Lal, Sea), (g2.HomeTeamId, g2.AwayTeamId));
        Assert.Null(g2.Sparkline);

        Assert.False(byId.ContainsKey("G3")); // no score yet: upcoming games are not on the schedule tab
        Assert.Equal("L", byId["G4"].Result);
        Assert.Equal("Playoffs", byId["G4"].SeasonType);
        Assert.Equal("2–0 · 3rd in the West · W2", vm.RecordText); // not-final and playoff games are not counted
    }

    [Fact]
    public async Task Newer_load_wins_over_stale_result()
    {
        var vm = Vm();
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!; // the first result is queued before the second load starts
        vm.SelectSeason("2008-09");
        await vm.LastLoad!;
        // Apply the newer first, then the stale one: the stale result must be ignored.
        Action[] queued;
        lock (_pending) { queued = _pending.ToArray(); _pending.Clear(); }
        Assert.Equal(2, queued.Length);
        queued[1](); queued[0]();
        Assert.Equal("2008-09", vm.Season);
        Assert.False(vm.Loading);
    }

    [Fact]
    public async Task SelectSeason_uses_latest_requested_team_before_it_applies()
    {
        var vm = Vm();
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!;
        Flush();
        vm.Load(new TeamRef(Lal, null));
        var first = vm.LastLoad!;
        vm.SelectSeason("2005-06"); // before Lal's load applied
        await Task.WhenAll(first, vm.LastLoad!); // both background loads finished; dispatches are only queued
        Flush();
        Assert.Equal(Lal, vm.TeamId);
        Assert.Equal("Los Angeles Lakers", vm.Title);
        Assert.Equal("2005-06", vm.Season);
    }

    [Fact]
    public async Task Failed_load_clears_previous_content_and_new_load_clears_message()
    {
        var fail = false;
        var vm = new TeamViewModel(() => fail ? throw new InvalidOperationException("boom") : Open(), Defer);
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!;
        Flush();
        Assert.NotEmpty(vm.Schedule);
        fail = true;
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!;
        Flush();
        Assert.Equal("Couldn't load this team", vm.Message);
        Assert.Equal("2005-06", vm.Season); // the season picker stays usable
        Assert.Equal(new[] { "2008-09", "2005-06" }, vm.SeasonOptions);
        Assert.Equal("Seattle SuperSonics", vm.Title); // the header stays too
        Assert.Equal("SEA", vm.Abbr);
        Assert.Equal(Sea, vm.TeamId);
        Assert.Equal("", vm.RecordText);
        Assert.Empty(vm.History);
        Assert.Empty(vm.Stats);
        Assert.Empty(vm.Schedule);
        Assert.Empty(vm.Splits);
        Assert.Empty(vm.Roster);
        Assert.False(vm.NotFound);
        fail = false;
        vm.Load(new TeamRef(Sea, "2005-06"));
        Assert.Null(vm.Message);
        await vm.LastLoad!;
        Flush();
        Assert.Equal("Seattle SuperSonics", vm.Title);
    }

    [Fact]
    public async Task Season_with_only_unplayed_games_reads_as_no_games()
    {
        using (var db = Open())
            db.UpsertGames(new[] { new Game("N1", "2009-10", Reg, new DateOnly(2009, 11, 1), Sea, Lal, null, null) });
        var vm = await Loaded(new TeamRef(Sea, "2009-10"));
        Assert.Equal("No games for this team in 2009-10", vm.Message);
    }

    [Fact]
    public async Task Missing_season_header_uses_requested_seasons_name_when_known()
    {
        var vm = await Loaded(new TeamRef(Sea, "2007-08")); // team_seasons row exists, no games synced
        Assert.Equal("No games for this team in 2007-08", vm.Message);
        Assert.Equal("Seattle SuperSonics", vm.Title);
        Assert.Equal("SEA", vm.Abbr);
    }

    [Fact]
    public async Task Failing_load_sets_message_and_does_not_throw()
    {
        var vm = new TeamViewModel(() => throw new InvalidOperationException("boom"), Defer);
        vm.Load(new TeamRef(Sea, null));
        await vm.LastLoad!;
        Flush();
        Assert.Equal("Couldn't load this team", vm.Message);
        Assert.False(vm.Loading);
    }

    [Fact]
    public async Task Upcoming_lists_unplayed_games_with_tip_off_or_status_and_keeps_records_played_only()
    {
        using (var db = Open())
        {
            db.UpsertSchedule(new[]
            {
                new ScheduledGame("U1", "2005-06", Reg, new DateOnly(2006, 2, 1), Sea, Lal, new DateTimeOffset(2006, 2, 2, 0, 30, 0, TimeSpan.Zero), 1),
                new ScheduledGame("U2", "2005-06", Reg, new DateOnly(2006, 2, 3), Lal, Sea, null, GameStatus.Postponed),
            });
        }
        var vm = new TeamViewModel(Open, Defer, TimeZoneInfo.Utc, System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        vm.Load(new TeamRef(Sea, "2005-06"));
        await vm.LastLoad!;
        Flush();

        Assert.Equal(new[] { "G3", "U1", "U2" }, vm.Upcoming.Select(u => u.GameId));
        var u1 = vm.Upcoming[1];
        Assert.Equal((true, Lal, "LAL", "12:30 AM"), (u1.IsHome, u1.OppTeamId, u1.OppAbbr, u1.StatusText));
        Assert.Equal("Not final", vm.Upcoming[0].StatusText);
        Assert.Equal("Postponed", vm.Upcoming[2].StatusText);
        Assert.False(vm.Upcoming[2].IsHome);
        Assert.DoesNotContain(vm.Schedule, g => g.GameId is "U1" or "U2");
        Assert.Equal(2, vm.Record!.Wins); // records stay played-only
    }

    [Fact]
    public async Task IsFavourite_reflects_stored_favourites()
    {
        using (var db = new PivotDb(_cs)) FavouriteTeams.Set(db, Sea, true);
        var fav = await Loaded(new TeamRef(Sea, "2005-06"));
        Assert.True(fav.IsFavourite);
        var other = await Loaded(new TeamRef(Lal, "2005-06"));
        Assert.False(other.IsFavourite);
    }

    [Fact]
    public async Task ToggleFavourite_writes_and_flips()
    {
        var vm = await Loaded(new TeamRef(Sea, "2005-06"));
        vm.ToggleFavourite();
        Assert.True(vm.IsFavourite);
        using (var db = new PivotDb(_cs)) Assert.Contains(Sea, FavouriteTeams.Load(db));
        vm.ToggleFavourite();
        Assert.False(vm.IsFavourite);
        using (var db = new PivotDb(_cs)) Assert.DoesNotContain(Sea, FavouriteTeams.Load(db));
    }
}
