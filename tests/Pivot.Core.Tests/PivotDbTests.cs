using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class PivotDbTests
{
    private static PivotDb NewDb()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        return db;
    }

    private static PlayerGameLine Line(int pts) =>
        new("0022400001", 201939, 1610612744, 34.5, pts, 5, 1, 4, 7, 2, 1, 3, 2, 10, 20, 4, 9, 6, 7, 12);

    [Fact]
    public void Migrate_is_idempotent()
    {
        using var db = NewDb();
        db.Migrate();
        Assert.Equal(15L, db.Scalar("SELECT version FROM schema_version"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM schema_version"));
    }

    [Fact]
    public void Upsert_twice_keeps_one_row()
    {
        using var db = NewDb();
        db.UpsertPlayerGameLines(new[] { Line(20) });
        db.UpsertPlayerGameLines(new[] { Line(31) });
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM player_game_lines"));
        Assert.Equal(31L, db.Scalar("SELECT pts FROM player_game_lines"));
    }

    [Fact]
    public void Franchise_name_stored_per_season()
    {
        using var db = NewDb();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(1610612760, "2007-08", "Seattle", "Seattle SuperSonics", "SEA"),
            new TeamSeason(1610612760, "2008-09", "Oklahoma City", "Oklahoma City Thunder", "OKC"),
        });
        Assert.Equal("Seattle SuperSonics", db.GetTeamSeason(1610612760, "2007-08")!.Name);
        Assert.Equal("Oklahoma City Thunder", db.GetTeamSeason(1610612760, "2008-09")!.Name);
        Assert.Null(db.GetTeamSeason(1610612760, "2009-10"));
    }

    [Fact]
    public void Transaction_rolls_back_on_exception()
    {
        using var db = NewDb();
        Assert.Throws<InvalidOperationException>(() => db.InTransaction<int>(tx =>
        {
            tx.UpsertPlayerGameLines(new[] { Line(20) });
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM player_game_lines"));
    }

    [Fact]
    public void Transaction_commits_on_success()
    {
        using var db = NewDb();
        db.InTransaction(tx => { tx.UpsertPlayerGameLines(new[] { Line(20) }); return 0; });
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM player_game_lines"));
    }

    [Fact]
    public void ReplaceStandings_removes_old_rows_and_orders_by_conference_rank()
    {
        using var db = NewDb();
        StandingRow Row(int team, string conf, int rank) =>
            new("2023-24", team, conf, rank, 50, 32, .61, 0, "30-11", "20-21", "6-4", "W2");
        db.ReplaceStandings("2023-24", new[] { Row(1, "West", 2), Row(2, "East", 1), Row(3, "West", 1) });
        db.ReplaceStandings("2023-24", new[] { Row(2, "East", 1), Row(3, "West", 1), Row(4, "West", 2) });
        var rows = db.GetStandings("2023-24");
        Assert.Equal(new[] { 2, 3, 4 }, rows.Select(r => r.TeamId));
        Assert.Empty(db.GetStandings("1999-00"));
    }

    [Fact]
    public void SyncState_round_trips()
    {
        using var db = NewDb();
        Assert.Null(db.GetSyncState("2023-24", "Regular Season"));
        var done = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        db.SetSyncState(new("2023-24", "Regular Season", done, null));
        db.SetSyncState(new("2023-24", "Regular Season", done, "HTTP 500"));
        var s = db.GetSyncState("2023-24", "Regular Season")!;
        Assert.Equal(done, s.CompletedAt);
        Assert.Equal("HTTP 500", s.LastError);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM sync_state"));
    }
}
