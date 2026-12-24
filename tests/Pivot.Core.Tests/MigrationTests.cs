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

        Assert.Equal(17, db.SchemaVersion);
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

        db.Migrate(Migrations.Load().Where(m => m.Version <= 3).ToList());

        Assert.Equal(3, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM games"));
        Assert.Equal("v", db.GetSetting("k"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM game_starters"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM game_details"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'ix_games_date'"));
    }

    [Fact]
    public void Migrate_upgrades_v3_to_v4_adding_player_seasons_and_keeps_saved_comparisons()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 3).ToList());
        Assert.Equal(3, db.SchemaVersion);
        db.Scalar("INSERT INTO saved_comparisons (name, player_ids, mode, created_at) " +
                  "VALUES ('Old', '2544,201939', 'Season', '2026-01-01T00:00:00.0000000+00:00')");

        db.Migrate(Migrations.Load().Where(m => m.Version <= 4).ToList());

        Assert.Equal(4, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM pragma_table_info('saved_comparisons') WHERE name = 'player_seasons'"));
        var saved = Assert.Single(db.GetSavedComparisons());
        Assert.Equal("Old", saved.Name);
        Assert.Equal(new[] { 2544, 201939 }, saved.PlayerIds);
        Assert.Equal(new string?[] { null, null }, saved.Seasons);
    }

    [Fact]
    public void Migrate_upgrades_v4_to_v5_adding_schedule_columns_and_keeps_games()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 4).ToList());
        Assert.Equal(4, db.SchemaVersion);
        db.UpsertGames(new[] { new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 1, 1), 1, 2, 100, 90) });

        db.Migrate();

        Assert.Equal(17, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM pragma_table_info('games') WHERE name = 'start_time_utc'"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM pragma_table_info('games') WHERE name = 'status'"));
        var g = db.GetGame("G1")!;
        Assert.Equal((100, 90), (g.HomePts, g.AwayPts));
        Assert.Null(g.StartUtc);
        Assert.Null(g.Status);
    }

    [Fact]
    public void Migrate_upgrades_v5_to_v6_adding_game_labels_and_keeps_games()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 5).ToList());
        db.UpsertGames(new[] { new Game("G1", "2024-25", "Regular Season", new DateOnly(2025, 1, 1), 1, 2, 100, 90) });

        db.Migrate();

        Assert.Equal(17, db.SchemaVersion);
        var g = db.GetGame("G1")!;
        Assert.Equal((100, 90), (g.HomePts, g.AwayPts));
        Assert.Equal((null, null), (g.Label, g.SubLabel));
    }

    [Fact]
    public void Migrate_to_v7_refetches_only_seasons_with_player_lines_but_no_scored_game()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 6).ToList());
        db.UpsertGames([new Game("0022300001", "2023-24", "Regular Season", new DateOnly(2023, 11, 1), 1, 2, 100, 90)]);
        foreach (var id in new[] { "0022300001", "0022400147", "0029900001" })
            db.UpsertPlayerGameLines([new PlayerGameLine(id, 5, 1, 30, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1)]);
        foreach (var season in new[] { "1999-00", "2023-24", "2024-25" })
            foreach (var type in new[] { "Regular Season", "Standings", "Schedule" })
                db.SetSyncState(new SeasonSyncState(season, type, DateTimeOffset.UnixEpoch, null));

        db.Migrate();

        Assert.NotNull(db.GetSyncState("2023-24", "Regular Season"));
        Assert.Null(db.GetSyncState("2024-25", "Regular Season"));
        Assert.Null(db.GetSyncState("2024-25", "Schedule"));
        Assert.Null(db.GetSyncState("1999-00", "Regular Season"));
        Assert.NotNull(db.GetSyncState("2024-25", "Standings"));
    }

    [Fact]
    public void Migrate_to_v8_adds_arenas_and_refetches_every_schedule_only()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 7).ToList());
        foreach (var type in new[] { "Regular Season", "Schedule" })
            db.SetSyncState(new SeasonSyncState("2023-24", type, DateTimeOffset.UnixEpoch, null));

        db.Migrate();

        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM pragma_table_info('games') WHERE name = 'arena_city'"));
        Assert.Null(db.GetSyncState("2023-24", "Schedule"));
        Assert.NotNull(db.GetSyncState("2023-24", "Regular Season"));
    }

    [Fact]
    public void Migrate_to_v17_asks_again_about_players_with_monthly_or_weekly_awards_only()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version <= 16).ToList());
        db.Scalar("INSERT INTO player_awards (player_id, award, season, end_year, team_no, team, times) VALUES (1, 'DPOTM', '2023-24', 2024, NULL, '', 1), (2, 'MVP', '2023-24', 2024, NULL, '', 1)");
        db.Scalar("INSERT INTO award_checks (player_id, fetched_at) VALUES (1, '2026-12-23T00:00:00.0000000Z'), (2, '2026-12-23T00:00:00.0000000Z')");

        db.Migrate();

        Assert.Equal((2000, 2026), (db.AwardsCheckedAt(1)!.Value.Year, db.AwardsCheckedAt(2)!.Value.Year));
        Assert.Equal("", Assert.Single(db.GetAwards(1)).Dates);
    }

    [Fact]
    public void Migrate_is_idempotent_at_the_latest_version()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.Migrate();
        Assert.Equal(17, db.SchemaVersion);
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM schema_version"));
    }

    [Fact]
    public void Failed_migration_rolls_back()
    {
        using var db = new PivotDb("Data Source=:memory:");
        var steps = Migrations.Load().Concat(new[]
        {
            (99, "CREATE TABLE should_vanish (x INTEGER); THIS IS NOT SQL;"),
        }).ToList();

        Assert.ThrowsAny<Exception>(() => db.Migrate(steps));

        Assert.Equal(17, db.SchemaVersion);
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name = 'should_vanish'"));
    }
}
