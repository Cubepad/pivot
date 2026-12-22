using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class TeamsViewModelTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747, Nyk = 1610612752, Mia = 1610612748;
    private const string Reg = "Regular Season";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-tsvm-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public TeamsViewModelTests() { _cs = $"Data Source={_path};Pooling=False"; }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new(_cs);

    private void Seed()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "", "Boston Celtics", "BOS"),
            new TeamSeason(Nyk, "2024-25", "", "New York Knicks", "NYK"),
            new TeamSeason(Lal, "2024-25", "", "Los Angeles Lakers", "LAL"),
            new TeamSeason(Mia, "2024-25", "", "Miami Heat", "MIA"),
        });
        db.UpsertGames(new[]
        {
            new Game("G1", "2024-25", Reg, new DateOnly(2025, 1, 5), Bos, Lal, 100, 90),
            new Game("G2", "2024-25", Reg, new DateOnly(2025, 1, 6), Nyk, Mia, 90, 100),
            new Game("G3", "2024-25", Reg, new DateOnly(2025, 1, 7), Bos, Nyk, 100, 99),
        });
        db.ReplaceStandings("2024-25", new[]
        {
            new StandingRow("2024-25", Nyk, "East", 2, 0, 0, 0, 0, "", "", "", ""),
            new StandingRow("2024-25", Bos, "Eastern", 1, 0, 0, 0, 0, "", "", "", ""),
            new StandingRow("2024-25", Lal, "West", 1, 0, 0, 0, 0, "", "", "", ""),
        });
    }

    [Fact]
    public async Task Teams_grouped_by_conference_with_records()
    {
        Seed();
        var pending = new List<Action>();
        var vm = new TeamsViewModel(Open, () => new DateOnly(2025, 3, 1), a => pending.Add(a));
        vm.Load();
        Assert.True(vm.Loading);
        await vm.LastLoad!;
        pending.ForEach(a => a());

        Assert.False(vm.Loading);
        Assert.Null(vm.Message);
        Assert.Equal("2024-25", vm.Season);
        Assert.Equal(new[] { "East", "West", "Teams" }, vm.Groups.Select(g => g.Conference));
        Assert.Equal(new[] { "Boston Celtics", "New York Knicks" }, vm.Groups[0].Teams.Select(t => t.Name));
        Assert.Equal("2-0", vm.Groups[0].Teams[0].RecordText);
        Assert.Equal("BOS", vm.Groups[0].Teams[0].Abbr);
        Assert.Equal(new[] { "1st in the East", "2nd in the East" }, vm.Groups[0].Teams.Select(t => t.PlaceText));
        Assert.Equal("", vm.Groups[2].Teams.Single().PlaceText); // no standings
        Assert.Equal("0-2", vm.Groups[0].Teams[1].RecordText);
        Assert.Equal("Los Angeles Lakers", vm.Groups[1].Teams.Single().Name);
        Assert.Equal("0-1", vm.Groups[1].Teams.Single().RecordText);
        Assert.Equal("Miami Heat", vm.Groups[2].Teams.Single().Name);
    }

    [Fact]
    public async Task Falls_back_to_latest_season_with_games()
    {
        Seed();
        var vm = new TeamsViewModel(Open, () => new DateOnly(2026, 12, 1));
        vm.Load();
        await vm.LastLoad!;
        Assert.Equal("2024-25", vm.Season);
        Assert.Equal(3, vm.Groups.Count);
    }

    [Fact]
    public async Task Empty_database_shows_message()
    {
        using (var db = Open()) db.Migrate();
        var vm = new TeamsViewModel(Open, () => new DateOnly(2026, 12, 1));
        vm.Load();
        await vm.LastLoad!;
        Assert.Equal("No teams synced yet", vm.Message);
        Assert.Empty(vm.Groups);
        Assert.False(vm.Loading);
    }

    [Fact]
    public async Task Failing_load_sets_message()
    {
        var vm = new TeamsViewModel(() => throw new InvalidOperationException("boom"), () => new DateOnly(2026, 12, 1));
        vm.Load();
        await vm.LastLoad!;
        Assert.Equal("Couldn't load teams", vm.Message);
        Assert.False(vm.Loading);
    }

    [Fact]
    public void Latest_season_with_games()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        Assert.Null(db.LatestSeasonWithGames());
        db.UpsertTeamSeasons(new[] { new TeamSeason(Bos, "1999-00", "", "Boston Celtics", "BOS"), new TeamSeason(Lal, "1999-00", "", "Los Angeles Lakers", "LAL") });
        db.UpsertGames(new[]
        {
            new Game("A", "1999-00", Reg, new DateOnly(2000, 1, 1), Bos, Lal, 1, 2),
            new Game("B", "2003-04", Reg, new DateOnly(2004, 1, 1), Bos, Lal, 1, 2),
        });
        Assert.Equal("2003-04", db.LatestSeasonWithGames());
    }

    [Fact]
    public void Team_items_carry_IsFavourite()
    {
        Seed();
        using (var db = Open()) FavouriteTeams.Set(db, Bos, true);
        var vm = new TeamsViewModel(Open, () => new DateOnly(2025, 3, 1));
        vm.LoadNow();
        var items = vm.Groups.SelectMany(g => g.Teams).ToList();
        Assert.True(items.Single(t => t.TeamId == Bos).IsFavourite);
        Assert.All(items.Where(t => t.TeamId != Bos), t => Assert.False(t.IsFavourite));
    }

    [Fact]
    public void SetFavourite_updates_items_and_storage()
    {
        Seed();
        var vm = new TeamsViewModel(Open, () => new DateOnly(2025, 3, 1));
        vm.LoadNow();
        var before = vm.Groups;
        vm.SetFavourite(Lal, true);
        Assert.NotSame(before, vm.Groups);
        Assert.True(vm.Groups.SelectMany(g => g.Teams).Single(t => t.TeamId == Lal).IsFavourite);
        using var db = Open();
        Assert.Contains(Lal, FavouriteTeams.Load(db));
    }
}
