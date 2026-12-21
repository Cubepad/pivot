using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class GameLabelTests
{
    private static PivotDb Db(string season = "2023-24")
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons(new[] { (1, "BOS"), (2, "MIA"), (3, "CLE"), (4, "IND"), (5, "DAL"), (6, "LAC") }
            .Select(t => new TeamSeason(t.Item1, season, "", t.Item2, t.Item2)));
        return db;
    }

    /// <summary>Adds a series between two teams from a day on; each result is team <paramref name="a"/>'s win or loss, null unplayed.</summary>
    private static void Series(PivotDb db, string season, int a, int b, DateOnly from, params bool?[] aWins) =>
        db.UpsertGames(aWins.Select((w, i) => new Game($"{a}{b}-{i + 1}", season, "Playoffs", from.AddDays(2 * i),
            i % 2 == 0 ? a : b, i % 2 == 0 ? b : a,
            w is null ? null : w == (i % 2 == 0) ? 110 : 100, w is null ? null : w == (i % 2 == 0) ? 100 : 110)));

    private static GameLabel? For(PivotDb db, string id) => GameLabels.For(db, db.GetGame(id)!);

    [Fact]
    public void Rounds_and_game_numbers_come_from_the_opponents_met()
    {
        using var db = Db();
        var d = new DateOnly(2024, 4, 21);
        Series(db, "2023-24", 1, 2, d, true, false, true, true, true);
        Series(db, "2023-24", 1, 3, d.AddDays(16), true, true, true, true);
        Series(db, "2023-24", 1, 4, d.AddDays(30), true, true, true, true);
        // The opponents' own earlier rounds: the round is read from the home team's side.
        Series(db, "2023-24", 3, 6, d, true, true, true, true);
        Series(db, "2023-24", 4, 7, d, true, true, true, true);
        Series(db, "2023-24", 4, 8, d.AddDays(16), true, true, true, true);
        Series(db, "2023-24", 1, 5, d.AddDays(46), true);

        Assert.Equal(new GameLabel("First Round \u00b7 Game 1", "BOS leads 1\u20130"), For(db, "12-1"));
        Assert.Equal(new GameLabel("First Round \u00b7 Game 2", "Series tied 1\u20131"), For(db, "12-2"));
        Assert.Equal(new GameLabel("First Round \u00b7 Game 3", "BOS leads 2\u20131"), For(db, "12-3"));
        Assert.Equal(new GameLabel("First Round \u00b7 Game 5", "BOS wins 4\u20131"), For(db, "12-5"));
        Assert.Equal("Conference Semifinals \u00b7 Game 2", For(db, "13-2")!.Title);
        Assert.Equal("Conference Finals \u00b7 Game 4", For(db, "14-4")!.Title);
        Assert.Equal("NBA Finals \u00b7 Game 1", For(db, "15-1")!.Title);
    }

    [Theory]
    [InlineData("1996-97", "wins")]
    [InlineData("2001-02", "wins")]
    [InlineData("2002-03", "leads")]
    public void The_first_round_was_best_of_five_through_2001_02(string season, string verb)
    {
        using var db = Db(season);
        Series(db, season, 1, 2, new DateOnly(1997, 4, 24), true, true, true);
        Assert.Equal($"BOS {verb} 3\u20130", For(db, "12-3")!.Detail);
    }

    [Fact]
    public void A_second_round_was_best_of_seven_in_2001_02()
    {
        using var db = Db("2001-02");
        Series(db, "2001-02", 1, 2, new DateOnly(2002, 4, 20), true, true, true);
        Series(db, "2001-02", 1, 3, new DateOnly(2002, 5, 5), true, true, true, true);
        Assert.Equal("BOS leads 3\u20130", For(db, "13-3")!.Detail);
        Assert.Equal("BOS wins 4\u20130", For(db, "13-4")!.Detail);
    }

    [Fact]
    public void The_other_team_can_lead()
    {
        using var db = Db();
        Series(db, "2023-24", 1, 2, new DateOnly(2024, 4, 21), false);
        Assert.Equal("MIA leads 1\u20130", For(db, "12-1")!.Detail);
    }

    [Fact]
    public void An_unplayed_game_is_numbered_without_a_series_score()
    {
        using var db = Db();
        Series(db, "2023-24", 1, 2, new DateOnly(2024, 4, 21), true, true, null, null);
        Assert.Equal(new GameLabel("First Round \u00b7 Game 3", ""), For(db, "12-3"));
        Assert.Equal(new GameLabel("First Round \u00b7 Game 4", ""), For(db, "12-4"));
    }

    [Theory]
    [InlineData("Emirates NBA Cup", "East Group A", "NBA Cup \u00b7 East Group A")]
    [InlineData("Emirates NBA Cup", "Championship", "NBA Cup \u00b7 Championship")]
    [InlineData("NBA Cup", null, "NBA Cup")]
    public void Cup_labels_drop_the_sponsor(string label, string? sub, string expected)
    {
        using var db = Db();
        db.UpsertSchedule([new ScheduledGame("C", "2023-24", "Regular Season", new DateOnly(2023, 11, 3), 1, 2, null, 1, label, sub)]);
        Assert.Equal(new GameLabel(expected, ""), For(db, "C"));
    }

    [Fact]
    public void A_cup_final_without_a_stored_label_still_has_a_name()
    {
        using var db = Db();
        db.UpsertGames([new Game("C", "2023-24", SeasonTypes.Cup, new DateOnly(2023, 12, 9), 1, 2, 123, 109)]);
        Assert.Equal("NBA Cup \u00b7 Championship", For(db, "C")!.Title);
    }

    [Fact]
    public void Christmas_in_any_season_and_nothing_on_an_ordinary_day()
    {
        using var db = Db("1996-97");
        db.UpsertGames([new Game("X", "1996-97", "Regular Season", new DateOnly(1996, 12, 25), 1, 2, 90, 80),
            new Game("N", "1996-97", "Regular Season", new DateOnly(1996, 12, 26), 1, 2, 90, 80)]);
        db.SetScheduleDetails([new ScheduledGame("N", "1996-97", "Regular Season", default, 1, 2, null, 3, "NBA Paris Game", null)]);
        Assert.Equal(new GameLabel("Christmas Day", ""), For(db, "X"));
        Assert.Null(For(db, "N"));
    }

    [Fact]
    public void Rows_carry_the_label_and_say_it()
    {
        using var db = Db();
        Series(db, "2023-24", 1, 2, new DateOnly(2024, 4, 21), true);
        var row = GameRows.Build(db, db.GetGame("12-1")!, TimeZoneInfo.Utc, CultureInfo.InvariantCulture, DateTimeOffset.UtcNow);
        Assert.Equal(("First Round \u00b7 Game 1", "BOS leads 1\u20130"), (row.Label, row.LabelDetail));
        Assert.Equal("MIA 100 at BOS 110, Final, BOS won, First Round \u00b7 Game 1, BOS leads 1\u20130", GameRows.AccessibleName(row));
    }
}
