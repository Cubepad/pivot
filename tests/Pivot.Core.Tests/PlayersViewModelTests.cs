using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class PlayersViewModelTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-players-{Guid.NewGuid():N}.db");
    private PivotDb Open() => new($"Data Source={_file};Pooling=False");

    public PlayersViewModelTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(1, "2026-27", "San Antonio", "Spurs", "SAS"), new TeamSeason(2, "2026-27", "Boston", "Celtics", "BOS")]);
        db.UpsertPlayers(Enumerable.Range(1, 60).Select(i => new Player(i, $"Player {i:00}", 2020, 2027)).ToList());
        for (var g = 1; g <= 4; g++)
        {
            var id = $"G{g}";
            db.UpsertGames([new Game(id, "2026-27", "Regular Season", new DateOnly(2026, 11, g), 1, 2, 120, 100)]);
            // Player n scores n points; player 60 played only the first game.
            db.UpsertPlayerGameLines(Enumerable.Range(1, g == 1 ? 60 : 59).Select(i =>
                new PlayerGameLine(id, i, 1, 30, i, 61 - i, 0, 61 - i, 2, 1, 1, 1, 1, i / 2, 20, 0, 1, 0, 2, 0)));
        }
    }

    public void Dispose() => File.Delete(_file);

    private PlayersViewModel Vm() => new(Open, () => new DateOnly(2026, 12, 21), a => a());

    [Fact]
    public async Task Starts_with_the_top_20_by_performance_score_this_season()
    {
        var vm = Vm();
        await vm.Load();
        Assert.Null(vm.Error);
        Assert.Equal(("SCORE", "2026-27"), (vm.Ranking.Stat, vm.Season));
        Assert.Equal(20, vm.Result!.Rows.Count);
        var scores = vm.Result.Rows.Select(r => r.Values["SCORE"]!.Value).ToList();
        Assert.Equal(scores.OrderDescending(), scores);
        Assert.Equal("Top 20 of 59 players with at least 2 games", vm.Note); // half of the most games anyone played
        Assert.True(vm.CanShowMore);
        Assert.False(vm.CanShowFewer);
        Assert.False(vm.CanTotal);
    }

    [Fact]
    public async Task Ranks_by_another_stat_as_an_average_or_a_total()
    {
        var vm = Vm();
        await vm.RankBy("PTS");
        Assert.Equal((59, 59.0), (vm.Result!.Rows[0].PlayerId, vm.Result.Rows[0].Values["PTS"]));
        vm.Totals = true;
        await vm.Load();
        Assert.Equal(236.0, vm.Result!.Rows[0].Values["PTS"]);
        await vm.RankBy("REB");
        Assert.Equal(1, vm.Result!.Rows[0].PlayerId);
        await vm.RankBy("FG%"); // a rate stays an average
        Assert.InRange(vm.Result!.Rows[0].Values["FG%"]!.Value, 1.4, 1.5);
        await vm.RankBy("FGA");
        Assert.Equal("FG%", vm.Ranking.Stat); // not a ranking
    }

    [Fact]
    public async Task The_list_grows_and_shrinks()
    {
        var vm = Vm();
        await vm.Load();
        await vm.ShowMore();
        Assert.Equal(50, vm.Result!.Rows.Count);
        await vm.ShowMore();
        Assert.Equal(59, vm.Result!.Rows.Count);
        Assert.False(vm.CanShowMore);
        Assert.True(vm.CanShowFewer);
        await vm.ShowFewer();
        Assert.Equal(20, vm.Result!.Rows.Count);
    }

    [Fact]
    public async Task Playoffs_not_begun_leave_the_list_empty()
    {
        var vm = Vm();
        vm.GameType = SeasonTypes.Playoffs;
        await vm.Load();
        Assert.Empty(vm.Result!.Rows);
        Assert.Equal("", vm.Note);
        Assert.False(vm.CanShowMore);
    }
}
