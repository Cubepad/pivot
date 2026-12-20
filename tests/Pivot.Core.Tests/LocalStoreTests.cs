using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class LocalStoreTests
{
    private static PivotDb NewDb()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        return db;
    }

    [Fact]
    public void Bio_round_trips_with_null_birth_date()
    {
        using var db = NewDb();
        Assert.Null(db.GetPlayerBio(2544));
        var at = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1));
        var bio = new PlayerBio(2544, null, "Forward", "6-9", "250", "None", "USA", null, null, null, at);
        db.UpsertPlayerBio(bio);
        Assert.Equal(bio, db.GetPlayerBio(2544));

        var full = bio with { BirthDate = new DateOnly(1984, 12, 30), DraftYear = 2003, DraftRound = 1, DraftNumber = 1 };
        db.UpsertPlayerBio(full);
        Assert.Equal(full, db.GetPlayerBio(2544));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM player_bios"));
    }

    [Fact]
    public void Setting_overwrites()
    {
        using var db = NewDb();
        Assert.Null(db.GetSetting("mode"));
        db.SetSetting("mode", "season");
        db.SetSetting("mode", "career");
        Assert.Equal("career", db.GetSetting("mode"));
    }

    [Fact]
    public void Saved_comparison_keeps_player_order_and_lists_newest_first()
    {
        using var db = NewDb();
        var t = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var a = db.SaveComparison("Old", new[] { 2544, 201939 }, new[] { "2024-25", "2015-16" }, "season", t);
        var b = db.SaveComparison("New", new[] { 201939, 2544, 203999 }, new[] { "2024-25", "2024-25", "2023-24" }, "career", t.AddDays(1));

        var list = db.GetSavedComparisons();
        Assert.Equal(new[] { b, a }, list.Select(c => c.Id));
        Assert.Equal(new[] { 201939, 2544, 203999 }, list[0].PlayerIds);
        Assert.Equal(new[] { 2544, 201939 }, list[1].PlayerIds);
        Assert.Equal("career", list[0].Mode);
        Assert.Equal(t.AddDays(1), list[0].CreatedAt);
        Assert.Equal(new string?[] { "2024-25", "2024-25", "2023-24" }, list[0].Seasons);
        Assert.Equal(new string?[] { "2024-25", "2015-16" }, list[1].Seasons);
    }

    [Fact]
    public void Saved_comparison_seasons_are_null_where_missing()
    {
        using var db = NewDb();
        db.Scalar("INSERT INTO saved_comparisons (name, player_ids, mode, created_at, player_seasons) " +
                  "VALUES ('Short', '1,2,3', 'Season', '2026-01-01T00:00:00.0000000+00:00', '2005-06,,')");
        db.Scalar("INSERT INTO saved_comparisons (name, player_ids, mode, created_at, player_seasons) " +
                  "VALUES ('Fewer', '1,2', 'Season', '2026-01-02T00:00:00.0000000+00:00', '2015-16')");
        db.Scalar("INSERT INTO saved_comparisons (name, player_ids, mode, created_at) " +
                  "VALUES ('None', '1,2', 'Season', '2026-01-03T00:00:00.0000000+00:00')");

        var list = db.GetSavedComparisons();
        Assert.Equal(new string?[] { null, null }, list[0].Seasons);
        Assert.Equal(new string?[] { "2015-16", null }, list[1].Seasons);
        Assert.Equal(new string?[] { "2005-06", null, null }, list[2].Seasons);
    }

    [Fact]
    public void Delete_saved_comparison()
    {
        using var db = NewDb();
        var id = db.SaveComparison("X", new[] { 1 }, new[] { "2024-25" }, "season", DateTimeOffset.UtcNow);
        db.DeleteSavedComparison(id);
        Assert.Empty(db.GetSavedComparisons());
    }
}
