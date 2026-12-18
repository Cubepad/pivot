using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Sync;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class SyncServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 17);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-sync-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();

    public SyncServiceTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = new PivotDb(_cs);
        db.Migrate();
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private SyncService Service() => new(_client, () => new PivotDb(_cs), () => Today);

    private Task Run(List<SyncProgress>? reports = null, CancellationToken ct = default) =>
        Service().RunAsync(reports == null ? null : new ListProgress(reports), ct);

    private SeasonSyncState? State(string season, string type)
    {
        using var db = new PivotDb(_cs);
        return db.GetSyncState(season, type);
    }

    private long Count(string table)
    {
        using var db = new PivotDb(_cs);
        return (long)db.Scalar($"SELECT COUNT(*) FROM {table}")!;
    }

    private sealed class ListProgress(List<SyncProgress> list) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value) => list.Add(value);
    }

    [Fact]
    public async Task Syncs_newest_season_first()
    {
        await Run();

        var first = _client.Calls.First(c => c.Endpoint == "leaguegamelog");
        Assert.Equal("2026-27", first.Season);
        Assert.Equal("commonallplayers", _client.Calls[0].Endpoint);
        Assert.NotNull(State("1996-97", "Playoffs")?.CompletedAt);
        Assert.True(Count("players") > 0);
    }

    [Fact]
    public async Task Skips_completed_past_seasons()
    {
        await Run();
        _client.Calls.Clear();

        await Run();

        var logSeasons = _client.Calls.Where(c => c.Endpoint == "leaguegamelog").Select(c => c.Season).Distinct().ToList();
        Assert.Equal(["2026-27"], logSeasons);
        Assert.Equal(4, _client.Calls.Count(c => c.Season == "2026-27" && c.Endpoint == "leaguegamelog"));
    }

    [Fact]
    public async Task Failure_in_one_season_does_not_stop_others()
    {
        _client.ThrowForSeason["2010-11"] = new NbaApiException("Forbidden", 403);
        var reports = new List<SyncProgress>();

        await Run(reports);

        foreach (var type in new[] { "Regular Season", "Playoffs" })
        {
            var bad = State("2010-11", type)!;
            Assert.Contains("403", bad.LastError);
            Assert.Null(bad.CompletedAt);
            Assert.NotNull(State("2009-10", type)?.CompletedAt);
            Assert.Contains(reports, r => r.Season == "2010-11" && r.SeasonType == type && r.Error?.Contains("403") == true);
        }
        Assert.Equal(new SyncProgress("", "", 62, 62, null), reports[^1]);
        Assert.Equal(new SyncProgress("2026-27", "Regular Season", 0, 62, null), reports.First(r => r.Season == "2026-27"));
    }

    [Fact]
    public async Task Cancelled_mid_season_leaves_season_incomplete()
    {
        using var cts = new CancellationTokenSource();
        _client.OnCall = c =>
        {
            if (c.Endpoint == "leaguegamelog" && c.Season == "2026-27" && c.Parameters["PlayerOrTeam"] == "P")
                cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(ct: cts.Token));

        Assert.Null(State("2026-27", "Regular Season")?.CompletedAt);
        Assert.Equal(0, Count("player_game_lines"));
        Assert.Equal(0, Count("team_game_lines"));
    }

    [Fact]
    public async Task Never_throws_when_offline()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        var reports = new List<SyncProgress>();

        await Run(reports);

        Assert.Contains(reports, r => r.Season == "players" && r.Error == "offline");
        Assert.Contains(reports, r => r.Season == "2026-27" && r.Error == "offline");
        Assert.Equal(0, Count("games"));
    }

    [Fact]
    public async Task Failed_refresh_keeps_earlier_completion()
    {
        await Run();
        var before = State("2026-27", "Regular Season")!.CompletedAt;
        Assert.NotNull(before);
        _client.ThrowForSeason["2026-27"] = new NbaApiException("Forbidden", 403);

        await Run();

        var after = State("2026-27", "Regular Season")!;
        Assert.Equal(before, after.CompletedAt);
        Assert.Contains("403", after.LastError);
    }

    [Fact]
    public async Task Bad_data_is_recorded_like_an_api_error()
    {
        _client.FixtureOverride = f => f == "leaguegamelog_player.json"
            ? new StatsTable("LeagueGameLog", ["GAME_ID"], [[System.Text.Json.JsonDocument.Parse("\"0022500001\"").RootElement]])
            : null;
        var reports = new List<SyncProgress>();

        await Run(reports);

        var s = State("2026-27", "Playoffs")!;
        Assert.Null(s.CompletedAt);
        Assert.False(string.IsNullOrEmpty(s.LastError));
        Assert.Contains(reports, r => r.Season == "2026-27" && r.Error == s.LastError);
        Assert.Equal(new SyncProgress("", "", 62, 62, null), reports[^1]);
    }

    [Fact]
    public async Task Never_throws_when_database_cannot_be_opened()
    {
        var reports = new List<SyncProgress>();
        var svc = new SyncService(_client, () => throw new InvalidOperationException("db locked"), () => Today);

        await svc.RunAsync(new ListProgress(reports), CancellationToken.None);

        Assert.Contains(reports, r => r.Error == "db locked");
    }

    [Fact]
    public async Task Never_throws_when_reading_sync_state_fails()
    {
        var reports = new List<SyncProgress>();
        var n = 0;
        var svc = new SyncService(_client, () =>
        {
            var db = new PivotDb(_cs);
            if (++n == 1) db.Dispose(); // reads on a disposed connection throw
            return db;
        }, () => Today);

        await svc.RunAsync(new ListProgress(reports), CancellationToken.None);

        Assert.Contains(reports, r => r.Error != null);
    }
}
