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

    private PlayersViewModel Vm() => new(Open, () => new DateOnly(2026, 12, 21), a => a(), new AppSettings(Open));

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
    public async Task Regulars_have_played_70_percent_of_their_own_teams_games()
    {
        using (var db = Open())
        {
            // Team 2 has played 6 games to team 1's 4. Player 1 missed one of 4 (75%), player 2 two of them.
            foreach (var g in new[] { 1, 2, 3, 4 })
                db.UpsertTeamGameLines([Line($"G{g}", 1), Line($"G{g}", 2)]);
            foreach (var g in new[] { 5, 6 })
            {
                db.UpsertGames([new Game($"G{g}", "2026-27", "Regular Season", new DateOnly(2026, 11, g), 3, 2, 120, 100)]);
                db.UpsertTeamGameLines([Line($"G{g}", 3), Line($"G{g}", 2)]);
            }
            db.Scalar("DELETE FROM player_game_lines WHERE (player_id = 1 AND game_id = 'G4') OR (player_id = 2 AND game_id IN ('G3', 'G4')) RETURNING 1");
            // Player 3 plays for team 2: 4 of its 6 games.
            db.Scalar("UPDATE player_game_lines SET team_id = 2 WHERE player_id = 3 RETURNING 1");
        }
        var vm = Vm();
        vm.Count = 200;
        await vm.Load();
        int[] all = [.. vm.Result!.Rows.Select(r => r.PlayerId)];
        Assert.All(new[] { 1, 2, 3 }, id => Assert.Contains(id, all));
        vm.RegularsOnly = true;
        await vm.Load();
        int[] regulars = [.. vm.Result!.Rows.Select(r => r.PlayerId)];
        Assert.Contains(1, regulars);
        Assert.DoesNotContain(2, regulars);
        Assert.DoesNotContain(3, regulars);
        Assert.Contains("with at least 70% of their team's games", vm.Note);
        Assert.True(Vm().RegularsOnly); // remembered
    }

    [Fact]
    public async Task Can_be_narrowed_to_a_position_and_a_team()
    {
        using (var db = Open())
        {
            db.SetPlayerPositions([(10, "G"), (11, "F-C"), (12, "C"), (13, "G-F")]);
            db.SetMainPositions([(11, "C")]);
            db.Scalar("UPDATE player_game_lines SET team_id = 2 WHERE player_id = 12 RETURNING 1");
        }
        var vm = Vm();
        int[] Shown() => [.. vm.Result!.Rows.Select(r => r.PlayerId).Order()];
        await vm.Load();
        Assert.Equal(["All teams", "Boston Celtics", "San Antonio Spurs"], vm.Teams.Select(t => t.Name));

        vm.Position = PlayersViewModel.Positions.Single(p => p.Letter == "C");
        await vm.Load();
        Assert.Equal([11, 12], Shown());
        Assert.StartsWith("2 centers with", vm.Note);
        vm.Team = vm.Teams[1];
        await vm.Load();
        Assert.Equal([12], Shown());
        Assert.StartsWith("1 center with", vm.Note);
        vm.Position = PlayersViewModel.Positions[0];
        await vm.Load();
        Assert.Equal([12], Shown());

        vm.Season = "2025-26"; // nobody played: that team wasn't there
        await vm.Load();
        Assert.Same(PlayersViewModel.AllTeams, vm.Team);
        vm.Position = PlayersViewModel.Positions[1];
        vm.Reset();
        Assert.Equal((null, 0), (vm.Position.Letter, vm.Team.TeamId));
    }

    private static TeamGameLine Line(string game, int team) => new(game, team, true, true, 110, 40, 10, 30, 25, 8, 5, 12, 20, 45, 90, 12, 35, 18, 24, 0);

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
    public async Task Reading_again_with_nothing_new_gives_the_same_table_and_reset_starts_afresh()
    {
        var vm = Vm();
        await vm.Load();
        var first = vm.Result!;
        await vm.Load();
        Assert.NotSame(first, vm.Result);
        Assert.True(vm.Result!.SameAs(first));
        await vm.RankBy("PTS");
        await vm.ShowMore();
        Assert.False(vm.Result!.SameAs(first));

        vm.Reset();
        await vm.Load();
        Assert.Equal((PlayersViewModel.Rankings[0], PlayersViewModel.FirstCount), (vm.Ranking, vm.Count));
        Assert.True(vm.Result!.SameAs(first));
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
