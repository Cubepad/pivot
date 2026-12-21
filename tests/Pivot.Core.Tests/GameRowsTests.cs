using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class GameRowsTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-rows-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public GameRowsTests() { _cs = $"Data Source={_path};Pooling=False"; }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private static GameListItem Item(int? away, int? home, bool played = true, string awayName = "Rockets", string homeName = "Raptors",
        string status = "Final", bool unavailable = false) =>
        new("G", "HOU", away, "TOR", home, status, null, 1, 2, "2024-25", played, awayName, homeName, unavailable);

    [Fact]
    public void Winner_is_the_higher_score()
    {
        Assert.Equal(GameSide.Home, Item(106, 108).Winner);
        Assert.Equal(GameSide.Away, Item(110, 99).Winner);
    }

    [Fact]
    public void No_winner_when_unplayed_or_level()
    {
        Assert.Null(Item(null, null, played: false).Winner);
        Assert.Null(Item(100, 100).Winner);
    }

    [Fact]
    public void Build_fills_names_date_and_unavailable()
    {
        using var db = new PivotDb(_cs);
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "Boston", "Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "Los Angeles", "Lakers", "LAL"),
        });
        var date = new DateOnly(2025, 2, 4);
        db.UpsertGames(new[] { new Game("A1", "2024-25", "Regular Season", date, Lal, Bos, 108, 112) });
        var g = db.GetGamesOn(date).Single();
        var now = new DateTimeOffset(2025, 2, 5, 0, 0, 0, TimeSpan.Zero);

        var item = GameRows.Build(db, g, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, now);
        Assert.Equal("Celtics", item.AwayName);
        Assert.Equal("Lakers", item.HomeName);
        Assert.Equal(date, item.Date);
        Assert.False(item.FlowUnavailable);

        db.MarkFlowUnavailable("A1", now);
        Assert.True(GameRows.Build(db, g, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, now).FlowUnavailable);
        Assert.False(GameRows.Build(db, g, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, now.AddDays(31)).FlowUnavailable);
    }

    [Fact]
    public void CanPreview_only_for_played_and_available()
    {
        Assert.True(GameRows.CanPreview(Item(100, 90)));
        Assert.False(GameRows.CanPreview(Item(100, 90, unavailable: true)));
        Assert.False(GameRows.CanPreview(Item(null, null, played: false)));
    }

    [Fact]
    public void AccessibleName_played() =>
        Assert.Equal("Rockets 106 at Raptors 108, Final, Raptors won", GameRows.AccessibleName(Item(106, 108)));

    [Fact]
    public void AccessibleName_unplayed() =>
        Assert.Equal("Rockets at Raptors, 7:30 PM", GameRows.AccessibleName(Item(null, null, played: false, status: "7:30 PM")));

    [Fact]
    public void AccessibleName_falls_back_to_abbreviations() =>
        Assert.Equal("HOU 106 at TOR 108, Final, TOR won", GameRows.AccessibleName(Item(106, 108, awayName: "", homeName: "")));
}
