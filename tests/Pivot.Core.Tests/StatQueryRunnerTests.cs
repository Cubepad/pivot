using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Tests;

public class StatQueryRunnerTests(StatSearchDb data) : IClassFixture<StatSearchDb>
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private StatResult Run(string text) => StatQueryRunner.Run(data.Db, StatQueryParser.Parse(data.Db, text, Today).Query);

    private static string Names(StatResult r) => string.Join(", ", r.Rows.Select(x => x.Name));

    [Fact]
    public void Games_MatchEveryLimit_WithTheirContext()
    {
        var r = Run("players that scored under 30 points with over 70% true shooting this month");
        // LeBron 28 on 14 shots + 6 FTs (84%), Steph 20 on 12 + 2 (78%), the rookie 2 on 1 (100%).
        Assert.Equal("LeBron James, Stephen Curry, New Rook", Names(r));
        Assert.Equal((3, 3), (r.Total, r.Subjects));
        var top = r.Rows[0];
        Assert.Equal((1, "A", "LAL", "BOS", true, true, 120, 110), (top.Rank, top.GameId, top.TeamAbbr, top.OpponentAbbr, top.Home, top.Won, top.TeamPts, top.OpponentPts));
        Assert.Equal(28 / (2 * (14 + 0.44 * 6)), top.Values["TS%"]!.Value, 6);
        Assert.False(r.Rows[1].Home && r.Rows[1].GameId == "A");
    }

    [Fact]
    public void AGameWithoutAttemptsOrMinutes_NeverCounts() =>
        Assert.DoesNotContain("Draymond Green", Names(Run("under 5 points this season")));

    [Fact]
    public void WinsLossesHomeAwayOpponent()
    {
        Assert.Equal("LeBron James, Stephen Curry", Names(Run("30 points in a loss")));
        Assert.Equal("Stephen Curry", Names(Run("30 points on the road")) .Replace("LeBron James, ", ""));
        Assert.Equal("New Rook", Names(Run("10 points against the lakers in wins this season with 11 rebounds")));
    }

    [Fact]
    public void Averages_AndMinimumGames()
    {
        var r = Run("lebron averages this season");
        Assert.Equal(StatShow.Averages, StatQueryParser.Parse(data.Db, "lebron averages this season", Today).Query.Show);
        Assert.Equal((3, (28 + 40 + 12) / 3.0), (r.Rows[0].Games, r.Rows[0].Values["PTS"]!.Value));
        Assert.Equal((28 + 40 + 12) / (2 * (59 + 0.44 * 16)), r.Rows[0].Values["TS%"]!.Value, 6); // from totals, not a mean of games
        Assert.Equal("Stephen Curry, LeBron James", Names(Run("averaging over 20 points in at least 2 games")).Replace("LeBron James, Stephen Curry", "Stephen Curry, LeBron James"));
    }

    [Fact]
    public void LastGames_TakesEachPlayersMostRecent()
    {
        var r = Run("lebron averages in his last 2 games");
        Assert.Equal((2, 34.0), (r.Rows[0].Games, r.Rows[0].Values["PTS"]!.Value));
    }

    [Theory]
    [InlineData("last game lakers beat the celtics", "A D")]
    [InlineData("last lakers celtics game", "B A D")]
    [InlineData("last time the lakers lost to the celtics", "B")]
    [InlineData("lakers last game", "B A C D")]
    [InlineData("lakers celtics last 5 games", "A D B")] // meetings are rare: over the seasons
    public void TheLastMeeting_ComesFirst(string text, string games)
    {
        var r = Run(text);
        Assert.Equal(games, string.Join(' ', r.Rows.Select(x => x.GameId)));
        Assert.All(r.Rows, x => Assert.Equal("Los Angeles Lakers", x.Name));
    }

    [Fact]
    public void Counts_RankByMatchingGames()
    {
        var r = Run("most 20 point games this season");
        Assert.Equal(2, r.Rows[0].Games);
        Assert.Equal(["LeBron James", "Stephen Curry"], r.Rows.Select(x => x.Name).Order());
        Assert.Equal(34, r.Rows.Single(x => x.PlayerId == StatSearchDb.LeBron).Values["PTS"]);
    }

    [Fact]
    public void Totals_AndRookies()
    {
        Assert.Equal(("LeBron James", 80.0), (Run("most points this season").Rows[0].Name, Run("most points this season").Rows[0].Values["PTS"]!.Value));
        Assert.Equal("New Rook", Names(Run("rookies with 10 points")));
    }

    [Fact]
    public void Teams_ScoreAllowAndWin()
    {
        var r = Run("teams that scored over 115 points");
        Assert.Equal(("Los Angeles Lakers", 0, 110.0), (r.Rows[0].Name, r.Rows[0].PlayerId, r.Rows[0].Values["OPP_PTS"]!.Value));
        Assert.Equal("Boston Celtics", Names(Run("teams that allowed under 100 points this month")));
        Assert.Equal(1, Run("teams with the most wins this month").Rows[0].Games);
    }

    [Fact]
    public void Playoffs_AndOldSeasons()
    {
        Assert.Equal("Shaquille O'Neal", Names(Run("30 points in the 2005 playoffs")));
        Assert.Empty(Run("30 points in the playoffs").Rows);
    }

    [Fact]
    public void PositionsRoundsDatesAndStatsAgainstEachOther()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons([new(1, "1998-99", "", "One Aces", "ONE"), new(2, "1998-99", "", "Two Bees", "TWO"), new(3, "1998-99", "", "Three Cats", "THR")]);
        db.UpsertPlayers([new(10, "Gus Guard", 1998, 2016), new(11, "Cy Center", 1998, 2016)]);
        db.SetPlayerPositions([(10, "G"), (11, "F-C")]);
        db.SetMainPositions([(11, "C")]);
        // Before 2001-02 the ids say nothing about the round: the last two teams standing played the Finals.
        (string Id, string Season, DateOnly Date, int Home, int Away)[] games =
        [
            ("0049800001", "1998-99", new(1999, 5, 1), 1, 3), ("0049800087", "1998-99", new(1999, 6, 10), 1, 2), ("0049800088", "1998-99", new(1999, 6, 12), 2, 1),
            ("0041500301", "2015-16", new(2016, 5, 20), 1, 3), ("0041500401", "2015-16", new(2016, 6, 2), 1, 2),
        ];
        db.UpsertGames(games.Select(g => new Game(g.Id, g.Season, "Playoffs", g.Date, g.Home, g.Away, 100, 90)).ToList());
        db.UpsertPlayerGameLines(games.SelectMany((g, i) => new[]
        {
            new PlayerGameLine(g.Id, 10, 1, 30, 10 + i, 2, 0, 2, 12, 1, 0, 1, 1, 5, 10, 0, 2, 0, 0, 1),
            new PlayerGameLine(g.Id, 11, 1, 30, 4, 11, 2, 9, 1, 1, 3, 1, 1, 2, 5, 0, 0, 0, 0, 1),
        }).ToList());
        string Ids(string question) => string.Join(" ", StatQueryRunner.Run(db, StatQueryParser.Parse(db, question, Today).Query).Rows.Select(r => r.GameId[3..5] + r.GameId[^2..] + r.Name[0]));

        Assert.Equal("1501G 9888G 9887G", Ids("finals games by guards all time"));
        Assert.Equal("1501C", Ids("centers in the 2016 finals"));
        Assert.Equal("1501G", Ids("guards in the conference finals"));
        Assert.Equal("9887G 9801G", Ids("guards with more assists than points all time")); // 12 against 11 and 10
        Assert.Equal("1501C 1501C 9888C 9887C 9801C", Ids("last time a center had 10 rebounds"));
        Assert.Equal("Cy Center", StatQueryRunner.Run(db, StatQueryParser.Parse(db, "players averaging more rebounds than points all time in the playoffs", Today).Query).Rows.Single().Name);
    }

    [Fact]
    public void PlayoffGames_KnowTheirSeries()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons([new(1, "1998-99", "", "One Aces", "ONE"), new(2, "1998-99", "", "Two Bees", "TWO"), new(3, "1998-99", "", "Three Cats", "THR")]);
        db.UpsertPlayers([new(10, "Gus Guard", 1998, 2016), new(20, "Bo Bee", 1998, 2016)]);
        // The Aces beat the Cats 3-0, then the Bees 4-1; the first round took three wins, the Finals four.
        (int Away, bool Won)[] games = [(3, true), (3, true), (3, true), (2, false), (2, true), (2, true), (2, true), (2, true)];
        db.UpsertGames(games.Select((g, i) => new Game($"00498000{i + 10}", "1998-99", "Playoffs", new DateOnly(1999, 5, 1).AddDays(i * 2), 1, g.Away, g.Won ? 100 : 80, 90)).ToList());
        db.UpsertPlayerGameLines(games.SelectMany((g, i) => new[]
        {
            new PlayerGameLine($"00498000{i + 10}", 10, 1, 30, 10 + i, 2, 0, 2, 2, 1, 0, 1, 1, 5, 10, 0, 2, 0, 0, 1),
            new PlayerGameLine($"00498000{i + 10}", 20, g.Away, 30, 30 - i, 2, 0, 2, 2, 1, 0, 1, 1, 5, 10, 0, 2, 0, 0, 1),
        }).ToList());
        StatResult Ask(string question) => StatQueryRunner.Run(db, StatQueryParser.Parse(db, question, Today).Query);
        string Stages(string question) => string.Join(" / ", Ask(question).Rows.Select(r => $"{r.Name[..2]} {r.Values["PTS"]:0} {r.Stage}"));

        Assert.Equal("Gu 17 NBA Finals, Game 5 / Gu 12 First Round, Game 3", Stages("gus guard closeout games"));
        Assert.Equal("Bo 28 First Round, Game 3 / Bo 23 NBA Finals, Game 5", Stages("bo bee facing elimination"));
        Assert.Equal("Bo 24 NBA Finals, Game 4 / Gu 16 NBA Finals, Game 4", Stages("most points in game 4"));
        var series = Ask("most points in a playoff series by gus guard").Rows;
        Assert.Equal(["75 NBA Finals TWO 5", "33 First Round THR 3"], series.Select(r => $"{r.Values["PTS"]:0} {r.Stage} {r.OpponentAbbr} {r.Games}"));
    }

    [Fact]
    public void SeveralSeasons_LeaveOutTheOnesBetween()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons([new(1, "2015-16", "", "One Aces", "ONE"), new(2, "2015-16", "", "Two Bees", "TWO")]);
        db.UpsertPlayers([new(10, "Gus Guard", 2015, 2022)]);
        for (var y = 2015; y <= 2021; y++)
        {
            db.UpsertGames([new Game($"002{y % 100}00001", Seasons.Format(y), "Regular Season", new DateOnly(y, 12, 1), 1, 2, 100, 90)]);
            db.UpsertPlayerGameLines([new PlayerGameLine($"002{y % 100}00001", 10, 1, 30, y - 2000, 2, 0, 2, 2, 1, 0, 1, 1, 5, 10, 0, 2, 0, 0, 1)]);
        }
        var r = StatQueryRunner.Run(db, StatQueryParser.Parse(db, "2016 and 2022 gus guard seasons", Today).Query);
        Assert.Equal(["2015-16 15", "2021-22 21"], r.Rows.Select(x => $"{x.Season} {x.Values["PTS"]:0}"));
    }

    [Fact]
    public void AllTimeSeasons_FillEveryColumnOfTheRowsShown()
    {
        var r = Run("best scoring seasons of all time min 1 game");
        Assert.NotEmpty(r.Rows);
        Assert.All(r.Rows, x => Assert.All(r.Columns, c => Assert.True(x.Values.ContainsKey(c), c)));
        var top = r.Rows[0];
        var alone = StatQueryRunner.Run(data.Db, new StatQuery { Show = StatShow.Averages, BySeason = true, Period = StatPeriod.AllTime, SeasonType = "Regular Season", Players = [new(top.PlayerId, top.Name)], MinGames = 1 });
        Assert.Equal(alone.Rows.Single(x => x.Season == top.Season).Values["REB"], top.Values["REB"]);
    }

    [Fact]
    public void EveryStat_RunsInEveryKindOfList()
    {
        foreach (var teams in new[] { false, true })
        foreach (var show in Enum.GetValues<StatShow>())
        foreach (var stat in StatNames.All.Where(s => s != StatNames.Games && !(teams && s == "MIN")))
        {
            var q = new StatQuery
            {
                Teams = teams, Show = show, Sort = stat, Period = StatPeriod.AllTime, Rookies = !teams, BySeason = true,
                Conditions = [new StatCondition(stat, StatOp.AtLeast, -100)], MinGames = 1,
            };
            Assert.NotNull(StatQueryRunner.Run(data.Db, q));
        }
    }
}
