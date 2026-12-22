using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class SeasonRanksTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-ranks-{Guid.NewGuid():N}.db");
    private PivotDb Open() => new($"Data Source={_file};Pooling=False");

    /// <summary>250 players over 4 games: player n scores n points. Players 7 and 8 have the same rebounds; 251 played once.</summary>
    public SeasonRanksTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(1, "2026-27", "San Antonio", "Spurs", "SAS"), new TeamSeason(2, "2026-27", "Boston", "Celtics", "BOS")]);
        db.UpsertPlayers(Enumerable.Range(1, 251).Select(i => new Player(i, $"Player {i:000}", 2020, 2027)).ToList());
        for (var g = 1; g <= 4; g++)
        {
            db.UpsertGames([new Game($"G{g}", "2026-27", "Regular Season", new DateOnly(2026, 11, g), 1, 2, 120, 100)]);
            db.UpsertPlayerGameLines(Enumerable.Range(1, g == 1 ? 251 : 250).Select(i =>
                new PlayerGameLine($"G{g}", i, 1, 30, i, i == 8 ? 7 : i, 0, 1, 2, 1, 1, 1, 1, i / 2, 200, 1, i == 5 ? 1 : 4, 0, 2, 0)));
        }
    }

    public void Dispose() => File.Delete(_file);

    private SeasonRanks Of(int player, string season = "2026-27")
    {
        using var db = Open();
        return SeasonRanks.Read(db, player, season);
    }

    [Fact]
    public void Places_run_from_the_best_to_far_past_the_lists_two_hundred()
    {
        Assert.Equal(new LeaguePlace(1, false, 250), Of(250).Places["PTS"]);
        Assert.Equal(new LeaguePlace(250, false, 250), Of(1).Places["PTS"]);
        Assert.Equal("1st", Of(250).Places["PTS"].Text);
        Assert.Equal(2, Of(250).MinGames);
    }

    [Fact]
    public void Equal_averages_share_a_place()
    {
        Assert.Equal("T-243rd", Of(7).Places["REB"].Text);
        Assert.Equal(Of(7).Places["REB"], Of(8).Places["REB"]);
        Assert.Equal(245, Of(6).Places["REB"].Rank);
    }

    [Fact]
    public void Too_few_games_or_shots_means_no_place()
    {
        Assert.Empty(Of(251).Places);
        Assert.False(Of(5).Places.ContainsKey("3P%")); // one three a game
        Assert.True(Of(6).Places.ContainsKey("3P%"));
        Assert.Empty(Of(1, "1950-51").Places);
    }

    [Fact]
    public async Task Agrees_with_the_players_tab()
    {
        foreach (var stat in SeasonRanks.Stats.Where(s => s is "PTS" or "TS%"))
        {
            var vm = new PlayersViewModel(Open, () => new DateOnly(2026, 12, 21), a => a(), new AppSettings(Open));
            await vm.RankBy(stat);
            var third = vm.Result!.Rows[2];
            Assert.Equal((3, vm.Result.Total), (Of(third.PlayerId).Places[stat].Rank, Of(third.PlayerId).Places[stat].Of));
        }
    }
}
