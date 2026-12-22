using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Scores;
using Pivot.Core.StatSearch;
using Pivot.Core.Stats;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class PerformanceScoreTests
{
    private const string Season = "2025-26";

    private static PivotDb NewDb()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(1, Season, "San Antonio", "Spurs", "SAS"), new TeamSeason(2, Season, "Boston", "Celtics", "BOS")]);
        db.UpsertPlayers([new Player(10, "Big Night", 2023, 2026), new Player(11, "Quiet Night", 2020, 2026)]);
        return db;
    }

    private static void AddGame(PivotDb db, string id, params PlayerGameLine[] lines)
    {
        db.UpsertGames([new Game(id, Season, "Regular Season", new DateOnly(2025, 11, 1).AddDays(int.Parse(id)), 1, 2, 120, 100)]);
        db.UpsertTeamGameLines([new TeamGameLine(id, 1, true, true, 120, 40, 10, 30, 25, 8, 5, 12, 20, 45, 90, 12, 35, 18, 24, 20),
            new TeamGameLine(id, 2, false, false, 100, 40, 10, 30, 25, 8, 5, 12, 20, 38, 90, 12, 35, 12, 18, -20)]);
        db.UpsertPlayerGameLines(lines.Select(l => l with { GameId = id }));
    }

    // min, pts, reb, oreb, dreb, ast, stl, blk, tov, pf, fgm, fga, 3pm, 3pa, ftm, fta
    private static readonly PlayerGameLine Huge = new("", 10, 1, 34, 52, 24, 6, 18, 2, 2, 8, 1, 2, 16, 28, 4, 9, 16, 18, 25);
    private static readonly PlayerGameLine Plain = new("", 11, 1, 30, 14, 5, 1, 4, 3, 1, 0, 2, 2, 5, 11, 2, 5, 2, 3, 4);
    private static readonly PlayerGameLine Bad = new("", 11, 1, 30, 4, 2, 0, 2, 1, 0, 0, 5, 5, 2, 15, 0, 7, 0, 2, -20);

    [Fact]
    public void A_huge_game_is_a_ten_plus_a_plain_one_about_six_and_a_bad_one_low()
    {
        using var db = NewDb();
        AddGame(db, "1", Huge, Plain);
        AddGame(db, "2", Bad);
        Assert.Equal(ScoreTier.Legendary, PerformanceScore.Tier(db.GetScore("1", 10)!.Value));
        Assert.InRange(db.GetScore("1", 11)!.Value, 5.2, 6.8);
        Assert.InRange(db.GetScore("2", 11)!.Value, 1, 3.5);
        Assert.Equal((10, "Big Night"), (db.GetTopScore("1")!.PlayerId, db.GetTopScore("1")!.Name));
    }

    [Fact]
    public void Under_ten_minutes_there_is_no_score_and_it_stays_out_of_averages()
    {
        using var db = NewDb();
        AddGame(db, "1", Plain);
        AddGame(db, "2", Plain with { Min = 9.9 });
        Assert.Null(db.GetScore("2", 11));
        Assert.Null(db.GetTopScore("2"));
        Assert.Null(db.GetBoxScore("2").Single().Score);
        var rows = db.GetPlayerGames(11);
        Assert.Equal(db.GetScore("1", 11), PerformanceScore.Average(rows.Select(r => r.Score)));
        Assert.Equal(db.GetScore("1", 11), db.GetRoster(1, Season).Single().Score);
        Assert.Null(PerformanceScore.Average([null, null]));
    }

    [Fact]
    public void A_season_uses_its_own_numbers_once_it_has_enough_games()
    {
        using var db = NewDb();
        for (var i = 1; i < ScoreWeights.EnoughGames; i++) AddGame(db, i.ToString(), Plain);
        var before = db.GetScore("1", 11);
        AddGame(db, ScoreWeights.EnoughGames.ToString(), Plain);
        // Everyone had the same game, so it is exactly the typical one.
        Assert.NotEqual(PerformanceScore.Typical, before!.Value, 3);
        Assert.Equal(PerformanceScore.Typical, db.GetScore("1", 11)!.Value, 6);
    }

    [Fact]
    public void Games_stored_before_scores_existed_get_them_on_upgrade()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version < Migrations.ScoreSeasons).ToList());
        AddGame(db, "1", Huge);
        db.Migrate();
        Assert.NotNull(db.GetScore("1", 10));
    }

    [Theory]
    [InlineData(6.04, "6.0", ScoreTier.Normal)]
    [InlineData(9.94, "9.9", ScoreTier.Normal)]
    [InlineData(9.96, "10.0", ScoreTier.Ten)]
    [InlineData(11.9, "10.0", ScoreTier.Ten)]
    [InlineData(12.0, "10+", ScoreTier.Legendary)]
    [InlineData(13.8, "10+", ScoreTier.Legendary)]
    public void Text_and_tier_agree(double score, string text, ScoreTier tier)
    {
        Assert.Equal(text, PerformanceScore.Text(score));
        Assert.Equal(tier, PerformanceScore.Tier(score));
        Assert.Equal("–", PerformanceScore.Text(null));
        Assert.Equal("–", PerformanceScore.Text(double.NaN));
    }

    [Fact]
    public void Colours_run_from_red_through_yellow_and_green_to_dark_blue_and_stay_readable()
    {
        Rgb low = ScoreColors.Fill(1), yellow = ScoreColors.Fill(6), green = ScoreColors.Fill(6.6), blue = ScoreColors.Fill(8.2), dark = ScoreColors.Fill(9.9);
        Assert.True(low.R > 150 && low.G < 60);
        Assert.True(yellow.R > 200 && yellow.G > 180 && yellow.B < 100);
        Assert.True(green.G > green.R && green.G > green.B);
        Assert.True(blue.B > blue.G && blue.G > blue.R);
        Assert.True(ScoreColors.Contrast(dark, Rgb.Parse("FFFFFF")) > ScoreColors.Contrast(blue, Rgb.Parse("FFFFFF")));
        for (var s = 10; s <= 99; s++)
        {
            var c = ScoreColors.Fill(s / 10.0);
            Assert.True(ScoreColors.Contrast(c, ScoreColors.TextOn(c)) >= 4.5, $"{s / 10.0}");
            if (s == 10) continue;
            var p = ScoreColors.Fill((s - 1) / 10.0);
            Assert.True(Math.Abs(c.R - p.R) + Math.Abs(c.G - p.G) + Math.Abs(c.B - p.B) < 110, $"jump at {s / 10.0}");
        }
        foreach (var c in new[] { ScoreColors.TenStart, ScoreColors.TenEnd, ScoreColors.Legendary })
            Assert.True(ScoreColors.Contrast(c, Rgb.Parse("FFFFFF")) >= 4.5);
    }

    [Fact]
    public void Search_finds_lists_and_averages_scores()
    {
        using var db = NewDb();
        AddGame(db, "1", Huge, Plain);
        AddGame(db, "2", Bad);
        var today = new DateOnly(2026, 1, 1);
        StatResult Ask(string q)
        {
            var parse = StatQueryParser.Parse(db, q, today);
            Assert.Empty(parse.Unread);
            return StatQueryRunner.Run(db, parse.Query);
        }
        Assert.Equal(10, Assert.Single(Ask("legendary performances").Rows).PlayerId);
        Assert.Equal(StatPeriod.AllTime, StatQueryParser.Parse(db, "legendary performances", today).Query.Period);
        Assert.Equal(10, Assert.Single(Ask("performance score over 9 this season").Rows).PlayerId);
        Assert.Equal(10, Ask("highest rated games").Rows[0].PlayerId);
        Assert.Equal("SCORE", StatQueryParser.Parse(db, "best performance score this season", today).Query.Sort);
        var averages = Ask("average performance score this season").Rows;
        Assert.Equal((db.GetScore("1", 11) + db.GetScore("2", 11))!.Value / 2, averages.Single(r => r.PlayerId == 11).Values["SCORE"]!.Value, 9);
        Assert.NotEmpty(StatQueryRunner.Run(db, StatQueryParser.Parse(db, "teams with the best performance score", today).Query).Rows);
        Assert.Equal("Legendary performances (10+)", StatNames.Describe(new StatCondition("SCORE", StatOp.AtLeast, 12)));
    }

    [Fact]
    public void Compare_shows_the_average_score_in_every_view()
    {
        using var db = NewDb();
        AddGame(db, "1", Huge, Plain);
        var players = new[] { 10, 11 }.Select(id => new ComparedPlayer(id, id.ToString(), 2020, db.GetPlayerGames(id), null)).ToList();
        foreach (var view in new[] { StatView.PerGame, StatView.Totals, StatView.Per36 })
        {
            var row = Comparisons.ThisSeason(players, [Season, Season], view, "SCORE", LeagueAverages.Empty).Rows.Single(r => r.Key == "SCORE");
            Assert.Equal(db.GetScore("1", 10), row.Values[0]);
            Assert.Equal([0], row.LeaderIndexes);
        }
    }
}
