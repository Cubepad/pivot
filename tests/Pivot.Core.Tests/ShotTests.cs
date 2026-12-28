using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Shots;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class ShotTests : IDisposable
{
    private static readonly string[] ShotHeaders = ["GAME_ID", "PLAYER_ID", "TEAM_ID", "PERIOD", "MINUTES_REMAINING", "SECONDS_REMAINING", "SHOT_TYPE", "SHOT_ZONE_BASIC", "LOC_X", "LOC_Y", "SHOT_MADE_FLAG"];
    private static readonly string[] LeagueHeaders = ["SHOT_ZONE_BASIC", "SHOT_ZONE_AREA", "FGA", "FGM"];

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-shots-{Guid.NewGuid():N}.db");
    private readonly FakeStatsClient _client = new();
    private readonly Clock _clock = new();
    private int _answer = 3; // shots NBA.com lists

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");
    private ShotChartService Service() => new(_client, Open, () => new DateOnly(2026, 12, 23), _clock);

    public ShotTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertPlayers([new(1, "A", 2020, 2026)]);
        db.UpsertGames([new Game("N", "2026-27", "Regular Season", new(2026, 12, 1), 10, 20, 100, 90), new Game("O", "1995-96", "Regular Season", new(1996, 1, 1), 10, 20, 100, 90)]);
        db.UpsertPlayerGameLines([new PlayerGameLine("N", 1, 10, 30, 7, 1, 0, 1, 1, 0, 0, 0, 0, 3, 3, 1, 1, 0, 0, 0)]);
        _client.TablesWhen = c => c.Endpoint != "shotchartdetail" ? null :
        [
            Table("Shot_Chart_Detail", ShotHeaders, Enumerable.Range(0, _answer).Select(i => new object?[] { "0022600431", 1, 10, 4, 1, 30 + i, i == 0 ? "3PT Field Goal" : "2PT Field Goal", i == 0 ? "Left Corner 3" : "Restricted Area", -225 + i, 10, i % 2 }).ToArray()),
            Table("LeagueAverages", LeagueHeaders, ["Mid-Range", "Center(C)", 10, 4], ["Mid-Range", "Left Side(L)", 30, 12], ["Restricted Area", "Center(C)", 100, 65]),
        ];
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) if (File.Exists(f)) File.Delete(f);
    }

    private static StatsTable Table(string name, string[] headers, params object?[][] rows) =>
        new(name, headers, rows.Select(r => r.Select(v => JsonSerializer.SerializeToElement(v)).ToArray()).ToList());

    [Fact]
    public void Totals_CountEveryShot_AndTheThreesAmongThem()
    {
        Shot One(bool made, bool three) => new(1, 10, 0, 10, made, three, three ? ShotZone.AboveBreak : ShotZone.AtRim, 1, 90);
        var (goals, threes) = ShotZones.Totals([One(true, false), One(true, true), One(false, true), One(false, true)]);
        Assert.Equal(("2/4 (50.0%)", "1/3 (33.3%)"), (goals.Text, threes.Text));
        Assert.Equal("0/0", ShotZones.Totals([]).Threes.Text);
    }

    [Fact]
    public async Task Chart_IsFetchedOnce_ThenKept()
    {
        var chart = (await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default))!;
        Assert.Equal(new Shot(1, 10, -225, 10, false, true, ShotZone.LeftCorner, 4, 90, 22600431), chart.Shots[0]);
        Assert.Equal(new ZoneCount(16, 40), chart.League[ShotZone.MidRange]); // both sides
        var again = (await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default))!;
        Assert.Equal(chart.Shots, again.Shots);
        Assert.Equal(chart.League, again.League);
        Assert.Single(_client.Calls);
    }

    /// <summary>As version 1 wrote them: without the game.</summary>
    private static byte[] OldBlob(IReadOnlyCollection<Shot> shots)
    {
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(new System.IO.Compression.BrotliStream(bytes, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)))
        {
            w.Write((byte)1);
            w.Write(shots.Count);
            foreach (var s in shots)
            {
                w.Write(s.PlayerId); w.Write(s.TeamId); w.Write(s.X); w.Write(s.Y); w.Write((byte)((s.Made ? 1 : 0) | (s.Three ? 2 : 0)));
                w.Write((byte)s.Zone); w.Write(s.Period); w.Write(s.Clock);
            }
        }
        return bytes.ToArray();
    }

    [Fact]
    public async Task Shots_kept_before_their_games_were_still_show_and_are_fetched_once_more()
    {
        var chart = (await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default))!;
        var old = OldBlob(chart.Shots);
        Assert.Equal(chart.Shots.Select(s => s with { Game = 0 }), ShotBlob.Read(old)!);
        Assert.Equal(chart.Shots, ShotBlob.Read(ShotBlob.Write(chart.Shots))!);
        Assert.True(chart.Shots[0].Is(ShotBlob.Read(old)![0]));
        Assert.False(chart.Shots[0].Is(ShotBlob.Read(old)![1]));
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE player_shots SET data = $d";
            command.Parameters.AddWithValue("$d", old);
            Assert.Equal(1, command.ExecuteNonQuery());
        }
        var service = Service();
        _client.AlwaysThrow = new NbaApiException("offline", null);
        Assert.Equal(0, (await service.GetPlayerAsync(1, "2026-27", "Regular Season", default))!.Shots[0].Game);
        var asked = _client.Calls.Count;
        await service.GetPlayerAsync(1, "2026-27", "Regular Season", default); // not again at once
        Assert.Equal(asked, _client.Calls.Count);
        _client.AlwaysThrow = null;
        _clock.Now = _clock.Now.AddMinutes(2);
        Assert.Equal(chart.Shots, (await service.GetPlayerAsync(1, "2026-27", "Regular Season", default))!.Shots);
        asked = _client.Calls.Count;
        Assert.Equal(chart.Shots, (await service.GetPlayerAsync(1, "2026-27", "Regular Season", default))!.Shots);
        Assert.Equal(asked, _client.Calls.Count);
    }

    [Fact]
    public void A_shots_game_is_told_from_its_own_teams_side()
    {
        using var db = Open();
        db.UpsertTeamSeasons([new(10, "2026-27", "", "Home Team", "HOM"), new(20, "2026-27", "", "Away Team", "AWY")]);
        db.UpsertGames([new Game("0022600431", "2026-27", "Regular Season", new(2026, 12, 20), 10, 20, 100, 90)]);
        Shot By(int team, int game) => new(1, team, 0, 10, true, false, ShotZone.AtRim, 1, 90, game);
        var games = ShotGames.Of(db, [By(10, 22600431), By(10, 22600431), By(20, 22600431), By(10, 0), By(10, 99)]);
        Assert.Equal(2, games.Count); // no game, and one that isn't stored
        Assert.Equal(new ShotGame("0022600431", "vs Away Team", new(2026, 12, 20)), games[(22600431, 10)]);
        Assert.Equal("at Home Team", games[(22600431, 20)].Versus);
        Assert.Empty(ShotGames.Of(db, []));
    }

    [Fact]
    public async Task Chart_ShortOfTheBoxScores_IsAskedForAgain_ButNotAtOnce()
    {
        _answer = 2;
        Assert.Equal(1, (await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default))!.Missing);
        await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default);
        Assert.Single(_client.Calls);
        _clock.Now = _clock.Now.AddMinutes(11);
        _answer = 3;
        Assert.Equal((3, 0), await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default) is { } c ? (c.Shots.Count, c.Missing) : default);
        Assert.Equal(2, _client.Calls.Count);
    }

    [Fact]
    public async Task Offline_ShowsWhatIsKept_OrNothing()
    {
        _client.AlwaysThrow = new NbaApiException("offline", null);
        Assert.Null(await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default));
        Assert.Null(await Service().GetGameAsync("N", default));
        _client.AlwaysThrow = null;
        _answer = 2;
        await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default);
        _client.AlwaysThrow = new NbaApiException("offline", null);
        _clock.Now = _clock.Now.AddDays(1);
        Assert.Equal(2, (await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default))!.Shots.Count);
    }

    [Fact]
    public async Task Team_IsAskedForAsATeam_ThenKept_ApartFromAPlayerOfTheSameNumber()
    {
        using (var db = Open()) db.UpsertTeamGameLines([new TeamGameLine("N", 1, true, true, 100, 40, 10, 30, 25, 8, 5, 12, 20, 40, 3, 12, 30, 18, 22, 10)]);
        var chart = (await Service().GetTeamAsync(1, "2026-27", "Regular Season", default))!;
        Assert.Equal((3, 0), (chart.Shots.Count, chart.Missing));
        Assert.Equal(("1", "0"), (Assert.Single(_client.Calls).Parameters["TeamID"], _client.Calls[0].Parameters["PlayerID"]));
        Assert.Equal(chart.Shots, (await Service().GetTeamAsync(1, "2026-27", "Regular Season", default))!.Shots);
        Assert.Single(_client.Calls);
        await Service().GetPlayerAsync(1, "2026-27", "Regular Season", default);
        Assert.Equal(("0", "1"), (_client.Calls[1].Parameters["TeamID"], _client.Calls[1].Parameters["PlayerID"]));
        Assert.Null(await Service().GetTeamAsync(1, "1995-96", "Regular Season", default));
    }

    private sealed class Heard : IProgress<int>
    {
        public List<int> Done { get; } = [];
        public void Report(int value) => Done.Add(value);
    }

    [Fact]
    public async Task Career_IsEverySeasonSince1996_Together()
    {
        var heard = new Heard();
        var career = (await Service().GetCareerAsync(1, ["2026-27", "2025-26", "1995-96"], "Regular Season", heard, default))!;
        Assert.Equal((6, 0), (career.Shots.Shots.Count, career.Lacking.Count));
        Assert.Equal([1, 2], heard.Done);
        Assert.Equal(0.65, career.Shots.League[ShotZone.AtRim].Pct!.Value, 4);
        Assert.Equal(["2026-27", "2025-26"], _client.Calls.Select(c => c.Parameters["Season"]));
        await Service().GetCareerAsync(1, ["2026-27", "2025-26"], "Regular Season", null, default);
        Assert.Equal(2, _client.Calls.Count); // kept
    }

    [Fact]
    public async Task Career_WithoutNbaCom_IsWhatIsKept_AndSaysWhatIsLacking()
    {
        await Service().GetPlayerAsync(1, "2020-21", "Regular Season", default);
        _client.Calls.Clear();
        _client.AlwaysThrow = new NbaApiException("offline", null);
        var career = (await Service().GetCareerAsync(1, ["2026-27", "2025-26", "2024-25", "2020-21"], "Regular Season", null, default))!;
        Assert.Equal(3, career.Shots.Shots.Count);
        Assert.Equal(["2026-27", "2025-26", "2024-25"], career.Lacking);
        Assert.Equal(2, _client.Calls.Count); // not one for every season
        Assert.Null(await Service().GetCareerAsync(1, ["2026-27"], "Regular Season", null, default));
    }

    [Fact]
    public void Together_WeighsTheLeagueByWhereThePlayerShotEachSeason()
    {
        Shot At(ShotZone zone) => new(1, 10, 0, 10, true, false, zone, 1, 90);
        ShotChart Season(int tries, double pct) => new(Enumerable.Repeat(At(ShotZone.AtRim), tries).ToList(), new Dictionary<ShotZone, ZoneCount> { [ShotZone.AtRim] = new((int)(pct * 1000), 1000) }, 1);
        var both = ShotChartService.Together([Season(30, 0.6), Season(10, 0.7), new([At(ShotZone.Paint)], new Dictionary<ShotZone, ZoneCount>())]);
        Assert.Equal((0.625, 2, 41), (both.League[ShotZone.AtRim].Pct!.Value, both.Missing, both.Shots.Count));
        Assert.False(both.League.ContainsKey(ShotZone.Paint));
    }

    [Fact]
    public async Task Game_IsKept_AndNothingIsAskedBefore1996()
    {
        Assert.Equal(3, (await Service().GetGameAsync("N", default))!.Shots.Count);
        Assert.Equal(3, (await Service().GetGameAsync("N", default))!.Shots.Count);
        Assert.Equal(("N", "0"), (Assert.Single(_client.Calls).Parameters["GameID"], _client.Calls[0].Parameters["PlayerID"]));
        Assert.Null(await Service().GetGameAsync("O", default));
        Assert.Null(await Service().GetPlayerAsync(1, "1995-96", "Regular Season", default));
        Assert.Single(_client.Calls);
    }

    [Fact]
    public async Task A_games_shots_are_espns_until_nba_com_has_them()
    {
        var shots = new GameShots(Service());
        var live = new ShotChart([new Shot(1, 10, 0, 10, true, false, ShotZone.AtRim, 1, 90)], new Dictionary<ShotZone, ZoneCount>());
        Assert.True(await shots.UpdateAsync("N", live));
        Assert.False(await shots.UpdateAsync("N", live)); // nothing new
        Assert.Empty(_client.Calls);
        _answer = 0;
        Assert.False(await shots.UpdateAsync("N", null)); // over, but NBA.com has nothing yet
        Assert.Equal((live, true, false), (shots.Chart, shots.IsLive, shots.IsSettled));
        _answer = 3;
        Assert.True(await shots.UpdateAsync("N", null));
        Assert.Equal((3, false, true, ""), (shots.Chart!.Shots.Count, shots.IsLive, shots.IsSettled, shots.Note));
        Assert.False(await shots.UpdateAsync("N", null));
        Assert.Equal(2, _client.Calls.Count);
    }

    [Fact]
    public void Blob_RoundTrips_AndAnythingElseIsNotStored()
    {
        Shot[] shots = [new(2544, 1610612747, -249, -52, true, false, ShotZone.Backcourt, 7, 720), new(1, 2, 250, 880, false, true, ShotZone.AboveBreak, 1, 0)];
        Assert.Equal(shots, ShotBlob.Read(ShotBlob.Write(shots)));
        Assert.Null(ShotBlob.Read([1, 2, 3]));
        Assert.Null(ShotBlob.Read([]));
    }

    [Fact]
    public void HotSpots_HoldEveryNearShot_AndAreJudgedAgainstTheLeague()
    {
        var shots = Enumerable.Range(0, 40).Select(i => new Shot(1, 1, 0, 0, i < 32, false, ShotZone.AtRim, 1, 1))
            .Append(new Shot(1, 1, 150, 100, false, false, ShotZone.MidRange, 1, 1)).Append(new Shot(1, 1, 0, 700, false, true, ShotZone.Backcourt, 1, 1)).ToList();
        var league = new Dictionary<ShotZone, ZoneCount> { [ShotZone.AtRim] = new(65, 100), [ShotZone.MidRange] = new(42, 100) };
        var spots = HotSpots.From(shots, league);
        Assert.Equal(41, spots.Sum(s => s.Shots.Tried)); // not the heave
        Assert.Equal((2, 1.0), (spots.MaxBy(s => s.Shots.Tried)!.Level, spots.MaxBy(s => s.Shots.Tried)!.Size));
        var mid = spots.Single(s => s.Zone == ShotZone.MidRange);
        Assert.Equal(-2, mid.Level);
        Assert.True(Math.Sqrt(Math.Pow(mid.X - 150, 2) + Math.Pow(mid.Y - 100, 2)) <= HotSpots.Radius);
        Assert.Empty(HotSpots.From([], league));
        Assert.Equal(0, HotSpots.Level(null)); // no league figure: no judgement
    }

    [Fact]
    public void Zones_GiveShareAndEdge()
    {
        Shot[] shots = [new(1, 1, 0, 0, true, false, ShotZone.AtRim, 1, 1), new(1, 1, 0, 0, false, false, ShotZone.AtRim, 1, 1), new(1, 1, 0, 260, true, true, ShotZone.AboveBreak, 1, 1), new(1, 1, 0, 260, true, true, ShotZone.AboveBreak, 1, 1)];
        var lines = ShotZones.Lines(shots, new Dictionary<ShotZone, ZoneCount> { [ShotZone.AtRim] = new(6, 10) });
        Assert.Equal([ShotZone.AtRim, ShotZone.AboveBreak], lines.Select(l => l.Zone));
        Assert.Equal((0.5, -0.1), (lines[0].Share, Math.Round(lines[0].Edge!.Value, 3)));
        Assert.Null(lines[1].Edge);
    }
}
