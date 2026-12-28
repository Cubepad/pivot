using Pivot.Core.Stats;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Players;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class PlayerViewModelTests : IDisposable
{
    private const int Bkn = 1610612751, Phi = 1610612755, Bos = 1610612738;
    private const int P = 2544; // the commonplayerinfo fixture's player (born 1984-12-30)
    private const int Old = 900009;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-player-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();
    private readonly List<Game> _games = [];
    private readonly List<TeamGameLine> _teamLines = [];
    private readonly List<PlayerGameLine> _lines = [];

    public PlayerViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertPlayers(new[]
        {
            new Player(P, "Pat Player", 2009, 2026),
            new Player(Old, "Old Timer", 1990, 2001),
        });
        var teams = new List<TeamSeason>();
        foreach (var s in new[] { "2025-26", "2026-27" })
            teams.AddRange(new[]
            {
                new TeamSeason(Bkn, s, "Brooklyn", "Nets", "BKN"),
                new TeamSeason(Phi, s, "Philadelphia", "76ers", "PHI"),
                new TeamSeason(Bos, s, "Boston", "Celtics", "BOS"),
            });
        teams.Add(new TeamSeason(Phi, "2024-25", "Philadelphia", "76ers", "PHI")); // no BOS row for 2024-25
        teams.Add(new TeamSeason(Bkn, "2000-01", "New Jersey", "Nets", "NJN"));
        db.UpsertTeamSeasons(teams);

        // 2024-25: one game for PHI, home vs BOS.
        Play("G0", "2024-25", "Regular Season", new DateOnly(2024, 12, 1), P, Phi, Bos, playerHome: true, won: true, pts: 10);
        // 2025-26: traded — PHI first, then BKN; plus a playoff game that the career table leaves out.
        Play("G1", "2025-26", "Regular Season", new DateOnly(2025, 11, 1), P, Phi, Bos, playerHome: true, won: true, pts: 20);
        Play("G2", "2025-26", "Regular Season", new DateOnly(2026, 1, 10), P, Bkn, Bos, playerHome: false, won: false, pts: 30);
        Play("G3", "2025-26", "Regular Season", new DateOnly(2026, 2, 1), P, Bkn, Phi, playerHome: true, won: true, pts: 40);
        Play("G4", "2025-26", "Playoffs", new DateOnly(2026, 4, 20), P, Bkn, Bos, playerHome: true, won: true, pts: 50);
        // 2026-27 (current on 2026-12-18): one game for BKN, away at BOS.
        Play("G5", "2026-27", "Regular Season", new DateOnly(2026, 11, 1), P, Bkn, Bos, playerHome: false, won: false, pts: 24);
        // Old Timer: one game in 2000-01, nothing this season.
        Play("G9", "2000-01", "Regular Season", new DateOnly(2001, 1, 5), Old, Bkn, Bos, playerHome: true, won: true, pts: 12);

        db.UpsertGames(_games);
        db.UpsertTeamGameLines(_teamLines);
        db.UpsertPlayerGameLines(_lines);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            try { File.Delete(f); } catch { }
    }

    private PivotDb Open() => new(_cs);

    private void Play(string id, string season, string type, DateOnly date, int player, int team, int opp, bool playerHome, bool won, int pts)
    {
        _games.Add(new Game(id, season, type, date, playerHome ? team : opp, playerHome ? opp : team, 100, 90));
        _teamLines.Add(new TeamGameLine(id, team, playerHome, won, 100, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0));
        _teamLines.Add(new TeamGameLine(id, opp, !playerHome, !won, 90, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0));
        // 10 rebounds, 6 assists, 8/16 FG, 2/5 3P, 4/5 FT, +7.
        _lines.Add(new PlayerGameLine(id, player, team, 34, pts, 10, 2, 8, 6, 1, 1, 3, 2, 8, 16, 2, 5, 4, 5, 7));
    }

    private PlayerViewModel Vm(INbaStatsClient? client = null, Action<Action>? dispatch = null, Pivot.Core.Stats.LeagueAveragesCache? leagues = null)
    {
        if (leagues == null)
        {
            leagues = new Pivot.Core.Stats.LeagueAveragesCache();
            leagues.GetAsync(Open).GetAwaiter().GetResult(); // warm, as the app's is after start-up
        }
        return new(Open, new PlayerBioService(client ?? _client, Open), () => new DateOnly(2026, 12, 18), dispatch, leagues);
    }

    private sealed class GatedClient(FakeStatsClient inner, Task gate) : INbaStatsClient
    {
        public async Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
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
    public async Task Loading_in_the_background_shows_the_same()
    {
        var (now, later) = (Vm(), Vm());
        now.Load(P);
        Assert.True(await later.LoadAsync(P));
        Assert.Equal((now.Name, now.Team, now.Season, now.LogSeason, now.PlayerId), (later.Name, later.Team, later.Season, later.LogSeason, later.PlayerId));
        Assert.Equal(now.Career.Select(r => (r.Season, r.Games, r.Pts, r.RtsPct)), later.Career.Select(r => (r.Season, r.Games, r.Pts, r.RtsPct)));
        Assert.Equal(now.GameLog, later.GameLog);
        Assert.Equal(now.RecentGames, later.RecentGames);

        Assert.True(await later.LoadAsync(987654));
        Assert.True(later.NotFound);
        Assert.Empty(later.Career);
    }

    [Fact]
    public async Task A_page_left_or_loaded_again_drops_what_was_still_being_read()
    {
        using var gate = new ManualResetEventSlim();
        var opened = 0;
        var fails = false;
        var vm = new PlayerViewModel(() =>
        {
            Interlocked.Increment(ref opened);
            gate.Wait();
            return fails ? throw new InvalidOperationException("disk") : Open();
        }, new PlayerBioService(_client, Open), () => new DateOnly(2026, 12, 18));
        async Task<bool> Left(Task<bool> load)
        {
            SpinWait.SpinUntil(() => Volatile.Read(ref opened) > 0);
            vm.CancelLoad();
            gate.Set();
            return await load;
        }
        Assert.False(await Left(vm.LoadAsync(P)));
        Assert.Equal("", vm.Name);

        (fails, opened) = (true, 0);
        gate.Reset();
        Assert.False(await Left(vm.LoadAsync(P))); // an error nobody waits for
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.LoadAsync(P));
    }

    [Fact]
    public void Next_game_is_the_teams_next_one_or_the_one_being_played()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        void Sched(string id, DateOnly day, int home, int away, DateTimeOffset? start, int status = GameStatus.Scheduled)
        {
            using var db = Open();
            db.UpsertSchedule([new ScheduledGame(id, "2026-27", "Regular Season", day, home, away, start, status)]);
        }
        UpcomingGame? Next(int player, DateTimeOffset at)
        {
            var vm = new PlayerViewModel(Open, new PlayerBioService(_client, Open), () => DateOnly.FromDateTime(at.DateTime), time: new FixedTime(at),
                zone: TimeZoneInfo.Utc, culture: System.Globalization.CultureInfo.InvariantCulture);
            vm.Load(player);
            return vm.Next;
        }
        Assert.Null(Next(P, now)); // nothing scheduled
        Sched("N0", new(2026, 12, 19), Bkn, Bos, now.AddDays(1), GameStatus.Postponed);
        Sched("N1", new(2026, 12, 20), Bos, Bkn, new(2026, 12, 20, 19, 30, 0, TimeSpan.Zero));
        Sched("N2", new(2026, 12, 23), Bkn, Phi, null);
        Assert.Equal(new UpcomingGame("N1", "Next game: @ BOS · Sun 20 Dec, 19:30", false), Next(P, now));
        Assert.Equal("Next game: @ BOS · Tomorrow, 19:30", Next(P, now.AddDays(1))!.Text);
        Assert.Equal("Next game: @ BOS · Today, 19:30", Next(P, now.AddDays(2))!.Text);
        Assert.Equal(new UpcomingGame("N1", "Playing now: @ BOS", true), Next(P, new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero)));
        Assert.Equal("Next game: vs PHI · Wed 23 Dec", Next(P, now.AddDays(3))!.Text);
        Assert.Null(Next(Old, now)); // no game this season
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Career_rows_newest_first_with_combined_teams()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.Equal("Pat Player", vm.Name);
        Assert.Equal("2009–present", vm.Years);
        Assert.False(vm.PartialCareer);
        Assert.Equal(new[] { "2026-27", "2025-26", "2024-25", "Career" }, vm.Career.Select(r => r.Season));
        // PHI came first in 2025-26, but the longer stay was with BKN.
        Assert.Equal(new[] { "BKN", "BKN/PHI", "PHI", "" }, vm.Career.Select(r => string.Join("/", r.Teams.Select(t => t.Abbr))));
        Assert.Equal((5, 24.8), (vm.Career[3].Games, vm.Career[3].Pts!.Value));
        Assert.Empty(vm.Career[0].ByTeam);
        Assert.Equal([("BKN", 2, 35.0), ("PHI", 1, 20.0)], vm.Career[1].ByTeam.Select(r => (r.Teams[0].Abbr, r.Games, r.Pts!.Value)));

        var traded = vm.Career[1]; // Regular Season only: the playoff game is left out
        Assert.Equal(3, traded.Games);
        Assert.Equal(30, traded.Pts);
        Assert.Equal(10, traded.Reb);
        Assert.Equal(6, traded.Ast);
        Assert.Equal(0.5, traded.FgPct);
        Assert.Equal(0.4, traded.Fg3Pct);
        Assert.Equal(0.8, traded.FtPct!.Value, 10);
        Assert.Equal(30.0 / (2 * (16 + 0.44 * 5)), traded.TsPct!.Value, 10);
        // Every game's two team lines total 190 points, 160 FGA and 40 FTA.
        var leagueTs = 190 / (2 * (160 + 0.44 * 40));
        Assert.Equal(traded.TsPct.Value - leagueTs, traded.RtsPct!.Value, 10);
        Assert.All(vm.Career, r => Assert.NotNull(r.RtsPct));

        Assert.Equal("Brooklyn Nets", vm.Team); // the team of the most recent game

        var old = Vm();
        old.Load(Old);
        Assert.True(old.PartialCareer);
        Assert.Equal("NJN", Assert.Single(Assert.Single(old.Career).Teams).Abbr); // one season: no career row repeating it

        vm.CareerPlayoffs = true;
        Assert.Equal((1, 50.0), (Assert.Single(vm.Career).Games, vm.Career[0].Pts!.Value));
    }

    [Fact]
    public void Overview_shows_a_season_with_its_games_splits_and_career_highs()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.Equal(new[] { "2026-27", "2025-26", "2024-25" }, vm.SeasonOptions);
        Assert.Equal("2026-27", vm.Season);
        vm.Season = "2025-26";
        Assert.Equal(new[] { "G1", "G2", "G3" }, vm.SeasonGames.Select(g => g.GameId)); // oldest first, no playoffs
        Assert.Equal((3, 30.0), (vm.SeasonTotals!.Games, vm.SeasonTotals.Value("PTS", StatView.Totals)!.Value / 3));
        Assert.Equal([("Home", 2, 30.0), ("Away", 1, 30.0), ("Wins", 2, 30.0), ("Losses", 1, 30.0), ("November", 1, 20.0), ("January", 1, 30.0), ("February", 1, 40.0)],
            vm.Splits.Select(s => (s.Label, s.Games, s.Pts!.Value)));

        var points = vm.Highs.Single(h => h.Stat == "PTS"); // the playoffs count
        Assert.Equal((50, "G4", "vs BOS", 1), (points.Value, points.GameId, points.Matchup, points.Times));
        var assists = vm.Highs.Single(h => h.Stat == "AST"); // the same in every game: the latest is shown
        Assert.Equal((6, "G5", 6), (assists.Value, assists.GameId, assists.Times));
    }

    [Fact]
    public void Game_log_matchup_and_result()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.Equal(new[] { "2026-27", "2025-26", "2024-25" }, vm.LogSeasons);
        Assert.Equal("2026-27", vm.LogSeason);
        var only = Assert.Single(vm.GameLog);
        Assert.Equal(new GameLogRow(new DateOnly(2026, 11, 1), "@ BOS", "L", 34, 24, 10, 6, 7, "G5"), only with { Score = null });
        Assert.InRange(only.Score!.Value, 6.5, 9);
        var season = vm.Score!;
        Assert.Equal(vm.Career[0].Season, season.Season);
        Assert.Equal(vm.Career[0].Score, season.Average);
        Assert.True(season.Best >= season.Average);

        vm.LogSeason = "2025-26"; // both season types, newest first
        Assert.Equal(new[] { new DateOnly(2026, 4, 20), new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 10), new DateOnly(2025, 11, 1) },
            vm.GameLog.Select(g => g.Date));
        Assert.Equal(new[] { "vs BOS", "vs PHI", "@ BOS", "vs BOS" }, vm.GameLog.Select(g => g.Matchup));
        Assert.Equal(new[] { "W", "W", "L", "W" }, vm.GameLog.Select(g => g.Result));
        Assert.Equal(new[] { 50, 40, 30, 20 }, vm.GameLog.Select(g => g.Pts));

        vm.LogSeason = "2024-25"; // no abbreviation for BOS that season: the team id stands in
        Assert.Equal($"vs {Bos}", Assert.Single(vm.GameLog).Matchup);
    }

    [Fact]
    public void Recent_games_are_the_newest_ten_whatever_season_the_log_shows()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.Equal(new[] { "G5", "G4", "G3", "G2", "G1", "G0" }, vm.RecentGames.Select(g => g.GameId));
        vm.LogSeason = "2024-25";
        Assert.Equal("G5", vm.RecentGames[0].GameId);

        using (var db = Open())
        {
            for (var i = 0; i < 8; i++)
                Play($"H{i}", "2026-27", "Regular Season", new DateOnly(2026, 11, 2 + i), P, Bkn, Bos, playerHome: true, won: true, pts: i);
            db.UpsertGames(_games);
            db.UpsertTeamGameLines(_teamLines);
            db.UpsertPlayerGameLines(_lines);
        }
        vm.Load(P);
        Assert.Equal(10, vm.RecentGames.Count);
        Assert.Equal("H7", vm.RecentGames[0].GameId);
        vm.Load(424242);
        Assert.Empty(vm.RecentGames);
    }

    [Fact]
    public void Without_games_this_season_the_overview_shows_the_last_one()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.NotNull(vm.SeasonTotals);
        Assert.Equal(1, vm.SeasonTotals!.Games);
        Assert.Equal(24, vm.SeasonTotals.Value("PTS", StatView.Totals));
        Assert.Equal(24 / (2 * (16 + 0.44 * 5)) - 190 / (2 * (160 + 0.44 * 40)), vm.SeasonRts!.Value, 10);

        vm.Load(Old);
        Assert.Equal(("2000-01", 1, 12.0), (vm.Season, vm.SeasonTotals!.Games, vm.SeasonTotals.Value("PTS", StatView.Totals)!.Value));
        Assert.Equal("2000-01", vm.LogSeason);
        Assert.Single(vm.GameLog);
    }

    [Fact]
    public async Task Bio_arrives_later_and_age_uses_today()
    {
        var gate = new TaskCompletionSource();
        var queue = new List<Action>();
        var vm = Vm(new GatedClient(_client, gate.Task), a => { lock (queue) queue.Add(a); });
        vm.Load(P);
        Assert.Null(vm.Bio);
        Assert.Null(vm.Age);

        var t = vm.LoadBioAsync();
        gate.SetResult();
        await t;
        Assert.Null(vm.Bio); // still waiting for the dispatcher
        List<Action> pending;
        lock (queue) pending = queue.ToList();
        Assert.NotEmpty(pending);
        foreach (var a in pending) a();

        Assert.Equal("Forward", vm.Bio!.Position);
        Assert.Equal(41, vm.Age); // on 2026-12-18, before the 30 Dec birthday (the 1 Feb rule would say 42)
    }

    [Fact]
    public async Task Bio_for_a_previous_player_is_ignored()
    {
        var gate = new TaskCompletionSource();
        var vm = Vm(new GatedClient(_client, gate.Task));
        vm.Load(P);
        var t = vm.LoadBioAsync();
        vm.Load(Old);
        gate.SetResult();
        await t;
        Assert.Null(vm.Bio);
        Assert.Null(vm.Age);
        Assert.Equal("Old Timer", vm.Name);
    }

    [Fact]
    public async Task Offline_bio_leaves_it_empty()
    {
        var vm = Vm(new FakeStatsClient { AlwaysThrow = new HttpRequestException("offline") });
        vm.Load(P);
        await vm.LoadBioAsync();
        Assert.Null(vm.Bio);
        Assert.Null(vm.Age);
        Assert.Equal("Pat Player", vm.Name);
    }

    [Fact]
    public void Unknown_player_loads_empty_without_throwing()
    {
        var vm = Vm();
        vm.Load(P);
        vm.Load(123456);
        Assert.True(vm.NotFound);
        Assert.Equal("", vm.Name);
        Assert.Equal("", vm.Years);
        Assert.Equal("", vm.Team);
        Assert.Empty(vm.Career);
        Assert.Empty(vm.GameLog);
        Assert.Empty(vm.LogSeasons);
        Assert.Null(vm.SeasonTotals);
        Assert.Null(vm.Bio);
        Assert.False(vm.PartialCareer);
        Assert.DoesNotContain(_client.Calls, c => c.Parameters.GetValueOrDefault("PlayerID") == "123456");
    }

    [Fact]
    public async Task Age_text_shows_age_for_a_current_player()
    {
        var vm = Vm();
        vm.Load(P);
        Assert.Equal("", vm.AgeText);
        await vm.LoadBioAsync();
        Assert.Equal("Age 41", vm.AgeText);
    }

    [Fact]
    public async Task Age_text_shows_birth_year_for_a_player_without_games_this_season()
    {
        using (var db = Open())
            db.UpsertPlayerBio(new PlayerBio(Old, new DateOnly(1978, 8, 23), "Guard", "6-6", "212", "", "USA", 1996, 1, 13, DateTimeOffset.UtcNow));
        var vm = Vm();
        vm.Load(Old);
        await vm.LoadBioAsync();
        Assert.Equal(48, vm.Age);
        Assert.Equal("Born 1978", vm.AgeText);
    }

    [Fact]
    public async Task Age_text_is_empty_without_a_birth_date()
    {
        using (var db = Open())
            db.UpsertPlayerBio(new PlayerBio(Old, null, "Guard", "", "", "", "", null, null, null, DateTimeOffset.UtcNow));
        var vm = Vm();
        vm.Load(Old);
        await vm.LoadBioAsync();
        Assert.Equal("", vm.AgeText);
    }

    [Fact]
    public async Task A_cold_league_cache_does_not_block_load_and_rts_arrives_later()
    {
        var leagues = new Pivot.Core.Stats.LeagueAveragesCache();
        var pending = new List<Action>();
        var vm = Vm(null, a => { lock (pending) pending.Add(a); }, leagues);
        var loaded = Task.Run(() => vm.Load(P));
        await loaded.WaitAsync(TimeSpan.FromSeconds(10)); // throws if Load waited for the league averages
        Assert.Null(vm.SeasonRts); // no league figure yet

        await leagues.GetAsync(Open);
        Assert.True(SpinWait.SpinUntil(() => { lock (pending) return pending.Count > 0; }, TimeSpan.FromSeconds(10)));
        Action[] actions;
        lock (pending) actions = pending.ToArray();
        foreach (var a in actions) a();
        Assert.NotNull(vm.SeasonRts);
    }
}
