using Pivot.Core.Data;
using Pivot.Core.Search;

namespace Pivot.Core.Tests;

public sealed class RecentSearchesTests
{
    private static PivotDb NewDb()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        return db;
    }

    private static RecentSearch Team(string id, string text = "Team") => new(RecentKind.Team, id, "2024-25", text, "NBA");

    [Fact]
    public void Load_with_no_setting_is_empty()
    {
        using var db = NewDb();
        Assert.Empty(RecentSearches.Load(db));
    }

    [Fact]
    public void Add_puts_newest_first()
    {
        using var db = NewDb();
        var a = Team("1", "A");
        var b = Team("2", "B");
        RecentSearches.Add(db, a);
        RecentSearches.Add(db, b);
        Assert.Equal(new[] { b, a }, RecentSearches.Load(db));
    }

    [Fact]
    public void Adding_an_existing_item_moves_it_to_the_front_without_duplicating()
    {
        using var db = NewDb();
        RecentSearches.Add(db, Team("1", "Old"));
        RecentSearches.Add(db, Team("2", "B"));
        var result = RecentSearches.Add(db, Team("1", "New"));
        Assert.Equal(2, result.Count);
        Assert.Equal("1", result[0].Id);
        Assert.Equal("New", result[0].Text);
        Assert.Equal("2", result[1].Id);
        Assert.Equal(result, RecentSearches.Load(db));
    }

    [Fact]
    public void More_than_eight_drops_the_oldest()
    {
        using var db = NewDb();
        for (var i = 1; i <= 9; i++) RecentSearches.Add(db, Team(i.ToString()));
        var list = RecentSearches.Load(db);
        Assert.Equal(RecentSearches.Max, list.Count);
        Assert.DoesNotContain(list, r => r.Id == "1");
        Assert.Equal("9", list[0].Id);
    }

    [Fact]
    public void Corrupt_json_loads_as_empty_and_add_still_works()
    {
        using var db = NewDb();
        db.SetSetting("recent_searches", "{not json");
        Assert.Empty(RecentSearches.Load(db));
        Assert.Single(RecentSearches.Add(db, Team("1")));
    }

    [Fact]
    public void Every_kind_round_trips()
    {
        using var db = NewDb();
        var items = new[]
        {
            new RecentSearch(RecentKind.Team, "1610612745", "2024-25", "Houston Rockets", "Team"),
            new RecentSearch(RecentKind.Game, "0022400001", "", "HOU vs TOR", "Oct 22"),
            new RecentSearch(RecentKind.Day, "2024-10-22", "", "Oct 22, 2024", "12 games"),
            new RecentSearch(RecentKind.Player, "201935", "", "James Harden", "Guard"),
        };
        foreach (var i in items) RecentSearches.Add(db, i);
        Assert.Equal(items.Reverse(), RecentSearches.Load(db));
    }
}
