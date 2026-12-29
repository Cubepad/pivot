using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Nba;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class GameViewModelTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-gvm-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();
    private readonly List<Action> _pending = [];

    public GameViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertPlayers(new[]
        {
            new Player(1, "Ann Guard", 2015, 2025), new Player(2, "Bo Forward", 2015, 2025), new Player(3, "Cy Center", 2015, 2025),
            new Player(4, "Di Bench", 2015, 2025), new Player(5, "Ed Reserve", 2015, 2025),
            new Player(6, "Fay Guard", 2015, 2025), new Player(7, "Gus Wing", 2015, 2025),
        });
        db.UpsertGames(new[]
        {
            new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 2, 4), Bos, Lal, 108, 112),
            new Game("G2", "2024-25", "Regular Season", new DateOnly(2025, 2, 5), Bos, Lal, null, null),
            new Game("G3", "2024-25", "Regular Season", new DateOnly(2025, 2, 6), Bos, Lal, 100, 90),
        });
        db.UpsertTeamGameLines(new[]
        {
            Team("G1", Bos, true, 108), Team("G1", Lal, false, 112),
        });
        db.UpsertPlayerGameLines(new[]
        {
            // Bos: bench player has more minutes than a starter; Lal: starters 1 (G), 2 (F), 3 (C) plus a DNP.
            Pl("G1", 1, Lal, 34.2, 20, 9, 17, 7), Pl("G1", 2, Lal, 30, 10, 4, 8, -3), Pl("G1", 3, Lal, 20, 2, 1, 3, 0),
            Pl("G1", 4, Lal, 36, 5, 2, 5, 1), Pl("G1", 5, Lal, 0, 0, 0, 0, 0),
            Pl("G1", 6, Bos, 10, 3, 1, 2, 0), Pl("G1", 7, Bos, 25, 8, 3, 6, 2),
            Pl("G3", 1, Lal, 20, 8, 3, 6, 0),
        });
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            try { File.Delete(f); }
            catch (IOException) { /* a page left behind is still reading its preview or play-by-play */ }
    }

    private PivotDb Open() => new(_cs);

    private static TeamGameLine Team(string g, int t, bool home, int pts) =>
        new(g, t, home, home, pts, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 4);

    private static PlayerGameLine Pl(string g, int p, int t, double min, int pts, int fgm, int fga, int pm) =>
        new(g, p, t, min, pts, 5, 1, 4, 5, 1, 1, 2, 2, fgm, fga, 2, 6, 2, 3, pm);

    private GameViewModel Vm(bool defer = false) =>
        new(Open, new GameDetailsService(_client, Open), defer ? a => _pending.Add(a) : null);

    private void Flush() { var items = _pending.ToArray(); _pending.Clear(); foreach (var a in items) a(); }

    private void CacheStarters(string gameId)
    {
        using var db = Open();
        db.SaveStarters(gameId, new[]
        {
            new StarterInfo(3, Lal, true, "C"), new StarterInfo(2, Lal, true, "F"), new StarterInfo(1, Lal, true, "G"),
            new StarterInfo(4, Lal, false, "F"),
        }, DateTimeOffset.UtcNow);
    }

    private void CacheFlow(string gameId, int periods = 4)
    {
        var pts = new List<ScorePoint> { new(1, 0, "12:00", 0, 0), new(1, 100, "10:20", 2, 0), new(periods, 2000, "1:00", 108, 112) };
        using var db = Open();
        db.SaveFlowJson(gameId, GameFlowJson.Serialize(new GameFlow(pts, periods)), DateTimeOffset.UtcNow);
        db.SavePlays(gameId, [new GamePlay(1, 620, 0, "A basket", true, 2, 0, [])], DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Box_score_without_starters_sorts_by_minutes()
    {
        _client.AlwaysThrow = new NbaApiException("offline");
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Equal(2, vm.Teams.Count);
        var away = vm.Teams[0];
        Assert.Equal("LAL", away.Abbr);
        Assert.False(away.IsHome);
        Assert.False(away.StartersKnown);
        Assert.Empty(away.Bench);
        Assert.Equal(new[] { 4, 1, 2, 3, 5 }, away.Starters.Select(r => r.PlayerId));
        Assert.True(vm.Teams[1].IsHome);
        Assert.Equal(new[] { 7, 6 }, vm.Teams[1].Starters.Select(r => r.PlayerId));
    }

    [Fact]
    public async Task Box_score_with_starters_splits_starters_and_bench()
    {
        CacheStarters("G1");
        CacheFlow("G1");
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        var away = vm.Teams[0];
        Assert.True(away.StartersKnown);
        Assert.Equal(new[] { 1, 2, 3 }, away.Starters.Select(r => r.PlayerId)); // G, F, C
        Assert.Equal(new[] { 4, 5 }, away.Bench.Select(r => r.PlayerId));       // by minutes, DNP last
        Assert.Equal("G", away.Starters[0].Position);
        // Home has no starters in the list: everyone is listed under Starters, unknown.
        Assert.False(vm.Teams[1].StartersKnown);
        Assert.Equal(2, vm.Teams[1].Starters.Count);
    }

    [Fact]
    public async Task Formats_minutes_shooting_and_plus_minus()
    {
        _client.AlwaysThrow = new NbaApiException("offline");
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        var rows = vm.Teams[0].Starters.ToDictionary(r => r.PlayerId);
        Assert.Equal("34", rows[1].Min);
        Assert.Equal("9-17", rows[1].Fg);
        Assert.Equal("2-6", rows[1].Fg3);
        Assert.Equal("2-3", rows[1].Ft);
        Assert.Equal("+7", rows[1].PlusMinus);
        Assert.Equal("\u22123", rows[2].PlusMinus);
        Assert.Equal("0", rows[3].PlusMinus);
        Assert.Equal("0", rows[5].Min);
        var totals = vm.Teams[0].Totals;
        Assert.Equal(0, totals.PlayerId);
        Assert.Equal("Totals", totals.Name);
        Assert.Equal("", totals.Min); // both teams play the same
        Assert.Equal(112, totals.Pts);
        Assert.Equal("LAL 112 \u2013 BOS 108", vm.HeaderText);
        Assert.Equal("Tue 4 Feb 2025 \u00b7 Regular Season \u00b7 Final", vm.SubText);
    }

    [Fact]
    public async Task Totals_are_summed_from_players_when_team_line_missing()
    {
        _client.AlwaysThrow = new NbaApiException("offline");
        var vm = Vm();
        vm.Load("G3");
        await vm.LastLoad!;
        Assert.Equal(8, vm.Teams[0].Totals.Pts);
    }

    [Fact]
    public async Task Unknown_game_sets_not_found_and_fetches_nothing()
    {
        var vm = Vm();
        vm.Load("nope");
        await vm.LastLoad!;
        Assert.True(vm.NotFound);
        Assert.Null(vm.Game);
        Assert.Empty(vm.Teams);
        Assert.False(vm.FlowLoading);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task Flow_arrives_later_and_stale_results_are_ignored()
    {
        var gate = new TaskCompletionSource();
        _client.JsonGate = gate.Task;
        _client.MapJson("playbyplayv3", "playbyplayv3.json").MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");
        CacheStarters("G3"); CacheFlow("G3"); // G3 is fully cached: no network
        var vm = Vm(defer: true);

        vm.Load("G1");
        Assert.True(vm.FlowLoading);
        Assert.Null(vm.Flow);
        Assert.Equal(2, vm.Teams.Count); // the box score is there before the flow
        var first = vm.LastLoad!;

        vm.Load("G3"); // newer load
        await vm.LastLoad!;
        Flush();
        Assert.False(vm.FlowLoading);
        Assert.NotNull(vm.Flow);
        Assert.Equal("G3", vm.Game!.GameId);

        gate.SetResult();
        await first;
        Flush();
        Assert.Equal("G3", vm.Game!.GameId); // G1's late result changed nothing
        Assert.Equal(1, vm.Teams.Count(t => t.StartersKnown));
        Assert.False(vm.FlowLoading);
    }

    [Fact]
    public async Task Flow_applies_summary_run_labels_and_overtime_text()
    {
        CacheStarters("G1");
        var pts = new List<ScorePoint>
        {
            new(1, 0, "12:00", 0, 0), new(3, 1500, "5:00", 0, 4), new(3, 1560, "4:00", 0, 8),
            new(3, 1600, "3:00", 0, 12), new(5, 2900, "0:10", 108, 108), new(5, 2905, "0:05", 108, 112),
        };
        using (var db = Open()) db.SaveFlowJson("G1", GameFlowJson.Serialize(new GameFlow(pts, 5)), DateTimeOffset.UtcNow);
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.NotNull(vm.Flow);
        Assert.NotNull(vm.Summary);
        Assert.Null(vm.FlowMessage);
        Assert.False(vm.FlowLoading);
        Assert.Contains("LAL 12\u20130 run \u00b7 Q3", vm.RunLabels);
        Assert.EndsWith("\u00b7 Final/OT", vm.SubText);
    }

    [Fact]
    public async Task Offline_shows_connection_message()
    {
        _client.AlwaysThrow = new NbaApiException("offline");
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Null(vm.Flow);
        Assert.False(vm.FlowLoading);
        Assert.Equal("Game flow needs a connection the first time you open a game", vm.FlowMessage);
        Assert.Equal(2, vm.Teams.Count);
    }

    [Fact]
    public async Task Unavailable_flow_shows_unavailable_message()
    {
        using (var db = Open()) db.MarkFlowUnavailable("G1", DateTimeOffset.UtcNow);
        CacheStarters("G1");
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Equal("Play-by-play isn't available for this game", vm.FlowMessage);
    }

    [Fact]
    public async Task Not_final_game_shows_not_final()
    {
        _client.AlwaysThrow = new NbaApiException("offline");
        var vm = Vm();
        vm.Load("G2");
        await vm.LastLoad!;
        Assert.Equal("LAL \u2013 BOS", vm.HeaderText);
        Assert.EndsWith("\u00b7 Not final", vm.SubText);
        Assert.StartsWith("Wed 5 Feb 2025 \u00b7 Regular Season", vm.SubText);
    }

    // ---- Games from the league schedule, not played (or not synced) yet ----

    private static readonly TimeZoneInfo Eastern =
        TimeZoneInfo.CreateCustomTimeZone("Test Eastern", TimeSpan.FromHours(-5), "Test Eastern", "Test Eastern");

    private GameViewModel ScheduleVm() =>
        new(Open, new GameDetailsService(_client, Open), null, Eastern, System.Globalization.CultureInfo.InvariantCulture);

    private void Schedule(string id, int status, DateTimeOffset? start)
    {
        using var db = Open();
        db.UpsertSchedule(new[] { new ScheduledGame(id, "2024-25", "Regular Season", new DateOnly(2025, 2, 20), Bos, Lal, start, status) });
    }

    [Theory]
    [InlineData(1, true, "19:30")]
    [InlineData(1, false, "Scheduled")]
    [InlineData(2, true, "Live")]
    [InlineData(3, true, "Final")]
    public async Task Unplayed_game_shows_the_matchup_and_never_fetches_details(int status, bool hasTime, string expected)
    {
        Schedule("S1", status, hasTime ? new DateTimeOffset(2025, 2, 21, 0, 30, 0, TimeSpan.Zero) : null);
        var vm = ScheduleVm();

        vm.Load("S1");
        await vm.LastLoad!;

        Assert.Empty(_client.Calls); // no box score or play-by-play request
        Assert.False(vm.NotFound);
        Assert.Equal("LAL \u2013 BOS", vm.HeaderText);
        Assert.Equal($"Thu 20 Feb 2025 \u00b7 Regular Season \u00b7 {expected}", vm.SubText);
        Assert.False(vm.FlowLoading);
        Assert.Null(vm.Flow);
        Assert.Equal(GameViewModel.NoBoxScoreMessage, vm.FlowMessage);
        Assert.Empty(vm.Teams);
        using var db = Open();
        Assert.Equal(new GameDetailsState(false, false, false), db.GetDetailsState("S1")); // nothing cached or poisoned
    }

    [Fact]
    public async Task Game_without_a_score_from_the_log_never_fetches_details()
    {
        var vm = Vm();
        vm.Load("G2");
        await vm.LastLoad!;
        Assert.Empty(_client.Calls);
        Assert.EndsWith("\u00b7 Not final", vm.SubText);
        Assert.Equal(GameViewModel.NoBoxScoreMessage, vm.FlowMessage);
    }

    [Fact]
    public async Task The_label_shows_for_a_special_game_only()
    {
        using (var db = Open())
            db.UpsertGames([new Game("P1", "2024-25", "Playoffs", new DateOnly(2025, 6, 1), Bos, Lal, 100, 90)]);
        var vm = Vm();
        vm.Load("P1");
        await vm.LastLoad!;
        Assert.Equal("First Round \u00b7 Game 1 \u00b7 BOS leads 1\u20130", vm.LabelText);
        vm.Load("G2");
        Assert.Equal("", vm.LabelText);
    }

    [Fact]
    public async Task Top_players_are_three_per_team_away_first_and_empty_before_the_game()
    {
        var vm = Vm();
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Equal(2, vm.TopPlayers.Count);
        Assert.Equal([1, 2, 4], vm.TopPlayers[0].Select(p => p.PlayerId)); // Lal, away
        Assert.Equal([7, 6], vm.TopPlayers[1].Select(p => p.PlayerId));
        vm.Load("G2");
        Assert.Empty(vm.TopPlayers);
        await vm.LastLoad!;
    }
}
