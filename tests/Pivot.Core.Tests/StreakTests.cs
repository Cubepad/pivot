using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Tests;

public class StreakTests(StatSearchDb data) : IClassFixture<StatSearchDb>
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private StatParse Parse(string text) => StatQueryParser.Parse(data.Db, text, Today);

    [Theory]
    [InlineData("longest streak of 30 point games", "At least 30 points", null)]
    [InlineData("most consecutive 30 point games", "At least 30 points", null)]
    [InlineData("30+ points in 5 straight games", "At least 30 points", 5)]
    [InlineData("players with 20 points in at least 10 consecutive games", "At least 20 points", 10)]
    [InlineData("3 triple doubles in a row", "Triple-double", 3)]
    [InlineData("three straight triple-doubles", "Triple-double", 3)]
    [InlineData("longest triple double streak", "Triple-double", null)]
    [InlineData("consecutive double doubles", "Double-double", null)]
    [InlineData("most consecutive games with a three", "At least 1 threes made", null)]
    [InlineData("longest streak with over 25 points and 5 assists", "Over 25 points & At least 5 assists", null)]
    [InlineData("longest double digit scoring streak", "At least 10 points", null)]
    [InlineData("straight games without a turnover", "No turnovers", null)]
    [InlineData("back to back 40 point games", "At least 40 points", null)]
    public void AStreakOfMatchingGames(string text, string limits, int? least)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal(StatShow.Streaks, p.Query.Show);
        Assert.False(p.Query.Teams);
        Assert.Equal(limits, string.Join(" & ", p.Query.Conditions.Select(StatNames.Describe)));
        Assert.Equal((least, StatNames.Games, true, SeasonTypes.Regular), (p.Query.MinGames, p.Query.Sort, p.Query.Descending, p.Query.SeasonType));
    }

    [Theory]
    [InlineData("longest winning streak", true, null, false, true)]
    [InlineData("longest losing streaks all time", false, null, false, true)]
    [InlineData("teams on a 5 game winning streak", true, 5, false, true)]
    [InlineData("teams that won 5 in a row", true, 5, false, true)]
    [InlineData("current winning streaks", true, null, true, true)]
    [InlineData("longest active losing skid", false, null, true, true)]
    [InlineData("celtics longest winning streak", true, null, false, true)]
    [InlineData("lebron longest winning streak", true, null, false, false)]
    public void WinsAndLossesInARow(string text, bool won, int? least, bool active, bool teams)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((StatShow.Streaks, (bool?)won, least, active, teams), (p.Query.Show, p.Query.Won, p.Query.MinGames, p.Query.Active, p.Query.Teams));
    }

    [Theory]
    [InlineData("most 30 point games")]
    [InlineData("lebron averages this season")]
    [InlineData("teams with the most wins this month")]
    public void OtherQuestions_AreNotStreaks(string text) => Assert.NotEqual(StatShow.Streaks, Parse(text).Query.Show);

    /// <summary>Points by game for one player over two seasons, in date order: the team won when the points were even.</summary>
    private static PivotDb Games(params (string Season, int Pts)[] games)
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons([new(1, "2025-26", "", "Home Team", "HOM"), new(1, "2026-27", "", "Home Team", "HOM"), new(2, "2025-26", "", "Other Team", "OTH"), new(2, "2026-27", "", "Other Team", "OTH")]);
        db.UpsertPlayers([new(7, "Sam Streak", 2025, 2026), new(8, "Old Hand", 2000, 2025)]);
        var day = new DateOnly(2026, 4, 1);
        foreach (var ((season, pts), i) in games.Select((g, i) => (g, i)))
        {
            var id = $"S{i:00}";
            day = day.AddDays(1);
            db.UpsertGames([new(id, season, "Regular Season", day, 1, 2, pts % 2 == 0 ? 110 : 90, 100)]);
            db.UpsertPlayerGameLines([Line(id, 7, pts), .. season == "2025-26" ? new[] { Line(id, 8, 30) } : []]);
        }
        return db;
        static PlayerGameLine Line(string g, int player, int pts) => new(g, player, 1, 30, pts, 5, 0, 5, 4, 1, 0, 2, 2, 5, 10, 1, 2, 3, 4, 5);
    }

    private static StatResult Run(PivotDb db, StatQuery q) => StatQueryRunner.Run(db, q);

    private static StatQuery Thirty => new()
    {
        Show = StatShow.Streaks, Conditions = [new("PTS", StatOp.AtLeast, 30)], Period = StatPeriod.AllTime, Sort = StatNames.Games,
    };

    [Fact]
    public void CountsTheLongestRun_AcrossSeasons_AndWhetherItIsStillGoing()
    {
        using var db = Games(("2025-26", 31), ("2025-26", 10), ("2025-26", 30), ("2025-26", 32), ("2026-27", 40), ("2026-27", 12), ("2026-27", 33), ("2026-27", 35));
        var r = Run(db, Thirty);
        // Old Hand's four games run to the end of an older season, so that streak isn't still going.
        Assert.Equal([("Old Hand", 4, false), ("Sam Streak", 3, false)], r.Rows.Select(x => (x.Name, x.Games, x.Active)));
        var sam = r.Rows[1];
        Assert.Equal((new DateOnly(2026, 4, 4), new DateOnly(2026, 4, 6), "2026-27", 34.0), (sam.From!.Value, sam.To!.Value, sam.Season, sam.Values["PTS"]!.Value));

        var named = Run(db, Thirty with { Players = [new(7, "Sam Streak")] }); // every run of a named player, none of a single game
        Assert.Equal([(3, false), (2, true)], named.Rows.Select(x => (x.Games, x.Active)));
        Assert.Equal([2], Run(db, Thirty with { Active = true }).Rows.Select(x => x.Games));
        Assert.Equal(["Old Hand"], Run(db, Thirty with { MinGames = 4 }).Rows.Select(x => x.Name));
        // Season by season, the run that crossed over is cut in two.
        Assert.Equal([("Old Hand", 4), ("Sam Streak", 2), ("Sam Streak", 2)], Run(db, Thirty with { BySeason = true }).Rows.Select(x => (x.Name, x.Games)));
    }

    [Fact]
    public void AStreakThatCarriesOverToANewTeam_NamesNone()
    {
        using var db = Games(("2026-27", 30), ("2026-27", 31));
        db.UpsertPlayerGameLines([new("S01", 7, 2, 30, 31, 5, 0, 5, 4, 1, 0, 2, 2, 5, 10, 1, 2, 3, 4, 5)]);
        Assert.Contains(Run(db, Thirty).Rows, x => x is { Name: "Sam Streak", Games: 2, TeamAbbr: "" });
    }

    [Fact]
    public void ANamedPlayersWins_AreRunsOfTheTeamsWins()
    {
        using var db = Games(("2026-27", 30), ("2026-27", 32), ("2026-27", 11), ("2026-27", 14), ("2026-27", 16), ("2026-27", 18));
        var r = Run(db, Thirty with { Conditions = [], Won = true, Players = [new(7, "Sam Streak")] });
        Assert.Equal([3, 2], r.Rows.Select(x => x.Games));
        Assert.Empty(Run(db, Thirty with { Conditions = [], Won = false, Players = [new(7, "Sam Streak")] }).Rows); // one loss is no streak
    }
}
