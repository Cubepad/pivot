using Pivot.Core.Data;
using Pivot.Core.Scores;

namespace Pivot.Core.Tests;

public class TeamScoreTests
{
    private static readonly Dictionary<int, int> ThirtyGames = new() { [1] = 30, [2] = 30, [3] = 30 };

    [Fact]
    public void Players_weigh_as_much_as_their_minutes()
    {
        var t = TeamScore.Table([new(1, 10, 30, 900, 8), new(1, 11, 30, 300, 6)], ThirtyGames)[1];
        Assert.Equal(7.5, t.Score);
        Assert.Equal((2, 8), (t.Players, t.MinGames));
    }

    [Fact]
    public void Under_a_quarter_of_the_teams_games_doesnt_count()
    {
        TeamScoreLine regular = new(1, 10, 30, 900, 7);
        Assert.Equal(7, TeamScore.Table([regular, new(1, 11, 2, 70, 9.5)], ThirtyGames)[1].Score);
        Assert.Equal(7, TeamScore.Table([regular, new(1, 11, 7, 900, 9)], ThirtyGames)[1].Score);
        Assert.Equal(8, TeamScore.Table([regular, new(1, 11, 8, 900, 9)], ThirtyGames)[1].Score);
        // In the first week a game is enough.
        Assert.Equal(8, TeamScore.Table([new(1, 10, 2, 60, 7), new(1, 11, 1, 60, 9)], new Dictionary<int, int> { [1] = 2 })[1].Score);
    }

    [Fact]
    public void Teams_are_ranked_by_the_number_shown_and_need_a_scored_player()
    {
        var table = TeamScore.Table([new(1, 10, 30, 900, 7.001), new(2, 11, 30, 900, 7.004), new(3, 12, 30, 900, 6.5), new(4, 13, 30, 0, null)], ThirtyGames);
        Assert.Equal([1, 2, 3], table.Keys.Order());
        Assert.Equal((1, true, 3), (table[1].Rank, table[1].Tied, table[1].Of));
        Assert.Equal((1, true), (table[2].Rank, table[2].Tied));
        Assert.Equal((3, false, "3rd of 3"), (table[3].Rank, table[3].Tied, table[3].RankText));
    }

    [Theory]
    [InlineData(0, "The players' average, by minutes played.")]
    [InlineData(1, "The players' average, by minutes played. Not counted, with under 8 games: A.")]
    [InlineData(3, "The players' average, by minutes played. Not counted, with under 8 games: A, B and C.")]
    [InlineData(5, "The players' average, by minutes played. Not counted, with under 8 games: A, B, C and 2 more.")]
    public void It_says_who_isnt_counted(int count, string text) =>
        Assert.Equal(text, new TeamScore(7, 1, false, 30, 14, 8).Explain(new[] { "A", "B", "C", "D", "E" }.Take(count).ToList()));

    [Fact]
    public void Lines_are_per_team_and_only_from_played_regular_season_games()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertGames(
        [
            new Game("G1", "2007-08", "Regular Season", new DateOnly(2008, 1, 5), 1, 2, 100, 98),
            new Game("G2", "2007-08", "Regular Season", new DateOnly(2008, 1, 7), 2, 1, 90, 80),
            new Game("G3", "2007-08", "Regular Season", new DateOnly(2008, 1, 9), 1, 2, null, null),
            new Game("G4", "2007-08", "Playoffs", new DateOnly(2008, 4, 20), 1, 2, 95, 90),
        ]);
        static PlayerGameLine Pl(string g, int team, double min) => new(g, 9, team, min, 20, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 4);
        db.UpsertPlayerGameLines([Pl("G1", 1, 30), Pl("G2", 2, 20), Pl("G3", 1, 40), Pl("G4", 1, 40)]);
        Assert.Equal([(1, 9, 1), (2, 9, 1)], db.GetTeamScoreLines("2007-08").Select(l => (l.TeamId, l.PlayerId, l.Games)).Order());
        Assert.Empty(db.GetTeamScoreLines("2001-02"));
        Assert.Equal((1, 9, 1, 40.0), db.GetTeamScoreLines("2007-08", SeasonTypes.Playoffs).Select(l => (l.TeamId, l.PlayerId, l.Games, l.Minutes)).Single());
    }
}
