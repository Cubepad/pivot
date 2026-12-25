using Pivot.Core.Data;
using Pivot.Core.Players;

namespace Pivot.Core.Tests;

public sealed class MilestoneTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 24);
    private readonly PivotDb _db = new("Data Source=:memory:");
    private int _next;

    public MilestoneTests()
    {
        _db.Migrate();
        _db.UpsertPlayers([new(1, "Near", 2025, 2026), new(2, "Far", 2025, 2026), new(3, "Hurt", 2025, 2026), new(4, "Gap", 2024, 2026)]);
        foreach (var season in new[] { "2025-26", "2026-27" }) _db.SetSyncState(new(season, SeasonTypes.Regular, DateTimeOffset.UnixEpoch, null));
    }

    public void Dispose() => _db.Dispose();

    private void Play(int player, string season, DateOnly date, int pts, int reb = 0, string type = SeasonTypes.Regular, double min = 30)
    {
        var id = $"G{_next++}";
        _db.UpsertGames([new Game(id, season, type, date, 10, 20, 100, 90)]);
        _db.UpsertPlayerGameLines([new PlayerGameLine(id, player, 10, min, pts, reb, 0, reb, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)]);
    }

    private static readonly DateOnly Before = new(2026, 1, 5), Lately = new(2026, 12, 20);

    [Fact]
    public void ACareerNearARoundNumber_IsListed_AndCountsRegularSeasonGamesOnly()
    {
        Play(1, "2025-26", Before, 4960);
        Play(1, "2025-26", Before, 500, type: SeasonTypes.Playoffs);
        Play(1, "2026-27", Lately, 28);
        Play(2, "2025-26", Before, 4800);
        Play(2, "2026-27", Lately, 20);
        var m = Assert.Single(Milestones.Find(_db, Today));
        Assert.Equal((1, "PTS", 5000, 4988, 10), (m.PlayerId, m.Stat, m.Target, m.Total, m.TeamId));
        Assert.Equal(("12 points from 5,000", "4,988 so far \u00b7 28.0 a game"), (m.Text, m.Detail));
    }

    [Fact]
    public void OneToGo_IsSingular() => Assert.Equal("1 rebound from 10,000", new Milestone(1, "A", 10, "2026-27", "REB", 10000, 9999, 8, false).Text);

    [Fact]
    public void ANumberJustReached_LooksToTheNext()
    {
        Play(1, "2025-26", Before, 4980);
        Play(1, "2026-27", Lately, 20);
        Assert.Empty(Milestones.Find(_db, Today));
    }

    [Fact]
    public void SomeoneWhoStoppedPlaying_OrWhoseCareerIsNotAllHere_IsLeftOut()
    {
        Play(3, "2025-26", Before, 4960);
        Play(3, "2026-27", new(2026, 11, 20), 28);
        Play(4, "2025-26", Before, 4960);
        Play(4, "2026-27", Lately, 28); // began in 2024-25, which isn't downloaded
        Assert.Empty(Milestones.Find(_db, Today));
    }

    [Fact]
    public void Favourites_ComeFirst_AndCountSooner()
    {
        Play(1, "2025-26", Before, 4960);
        Play(1, "2026-27", Lately, 28);
        Play(2, "2025-26", Before, 970);
        Play(2, "2026-27", Lately, 20);
        Assert.Equal([1], Milestones.Find(_db, Today).Select(m => m.PlayerId));
        FavouritePlayers.Set(_db, 2, true);
        Assert.Equal([(2, 1000), (1, 5000)], Milestones.Find(_db, Today).Select(m => (m.PlayerId, m.Target)));
    }

    [Fact]
    public void TheCache_KnowsNothingOnceAGameOrAFavouriteIsNew()
    {
        Play(1, "2025-26", Before, 4960);
        Play(1, "2026-27", Lately, 28);
        var cache = new MilestoneCache();
        Assert.Null(cache.Known(_db, Today));
        var found = cache.Get(_db, Today);
        Assert.Same(found, cache.Known(_db, Today));
        FavouritePlayers.Set(_db, 1, true);
        Assert.Null(cache.Known(_db, Today));
        cache.Get(_db, Today);
        Play(1, "2026-27", Lately.AddDays(1), 30);
        Assert.Null(cache.Known(_db, Today));
        Assert.Empty(cache.Get(_db, Today)); // 5,018: past it
    }
}
