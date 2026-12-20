using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class MigrationTests
{
    [Fact]
    public void Migrate_upgrades_version_1_database_and_keeps_data()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.MigrateBaseOnly();
        Assert.Equal(1, db.SchemaVersion);
        db.UpsertPlayers(new[] { new Player(2544, "LeBron James", 2003, 2025) });
        db.ReplaceStandings("2025-26", new[] { new StandingRow("2025-26", 1, "East", 1, 50, 20, 0.714, 0, "30-5", "20-15", "7-3", "W2") });

        db.Migrate();

        Assert.Equal(3, db.SchemaVersion);
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM player_bios"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM settings"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM saved_comparisons"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM players"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM standings"));
    }

    [Fact]
    public void Migrate_upgrades_v2_to_v3_and_keeps_data()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 2).ToList());
        Assert.Equal(2, db.SchemaVersion);
        db.UpsertGames(new[] { new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 1, 1), 1, 2, 100, 90) });
        db.SetSetting("k", "v");

        db.Migrate();

        Assert.Equal(3, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM games"));
        Assert.Equal("v", db.GetSetting("k"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM game_starters"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM game_details"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'ix_games_date'"));
    }

    [Fact]
    public void Migrate_is_idempotent_at_version_3()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.Migrate();
        Assert.Equal(3, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM schema_version"));
    }

    [Fact]
    public void Failed_migration_rolls_back()
    {
        using var db = new PivotDb("Data Source=:memory:");
        var steps = Migrations.Load().Concat(new[]
        {
            (4, "CREATE TABLE should_vanish (x INTEGER); THIS IS NOT SQL;"),
        }).ToList();

        Assert.ThrowsAny<Exception>(() => db.Migrate(steps));

        Assert.Equal(3, db.SchemaVersion);
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'should_vanish'"));
    }
}
