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

    private static void AddGame(PivotDb db, string id, params PlayerGameLine[] lines) => AddGame(db, id, 100, lines);

    private static void AddGame(PivotDb db, string id, int opponentPts, params PlayerGameLine[] lines)
    {
        db.UpsertGames([new Game(id, Season, "Regular Season", new DateOnly(2025, 11, 1).AddDays(int.Parse(id)), 1, 2, 120, opponentPts)]);
        db.UpsertTeamGameLines([new TeamGameLine(id, 1, true, true, 120, 40, 10, 30, 25, 8, 5, 12, 20, 45, 90, 12, 35, 18, 24, 20),
            new TeamGameLine(id, 2, false, false, opponentPts, 40, 10, 30, 25, 8, 5, 12, 20, 38, 90, 12, 35, 12, 24, -20)]);
        db.UpsertPlayerGameLines(lines.Select(l => l with { GameId = id }));
    }

    // min, pts, reb, oreb, dreb, ast, stl, blk, tov, pf, fgm, fga, 3pm, 3pa, ftm, fta
    private static readonly PlayerGameLine Huge = new("", 10, 1, 34, 52, 24, 6, 18, 2, 2, 8, 1, 2, 16, 28, 4, 9, 16, 18, 25);
    private static readonly PlayerGameLine Plain = new("", 11, 1, 30, 14, 5, 1, 4, 3, 1, 0, 2, 2, 5, 11, 2, 5, 2, 3, 4);
    private static readonly PlayerGameLine Bad = new("", 11, 1, 30, 4, 2, 0, 2, 1, 0, 0, 5, 5, 2, 15, 0, 7, 0, 2, -20);

    [Fact]
    public void A_huge_game_is_a_ten_plus_a_plain_one_ordinary_and_a_bad_one_low()
    {
        using var db = NewDb();
        AddGame(db, "1", Huge, Plain);
        AddGame(db, "2", Bad);
        Assert.Equal(ScoreTier.Legendary, PerformanceScore.Tier(db.GetScore("1", 10)!.Value));
        Assert.InRange(db.GetScore("1", 11)!.Value, 6.5, 7.3);
        Assert.InRange(db.GetScore("2", 11)!.Value, 1, 5.8);
        Assert.Equal((10, "Big Night"), (db.GetTopScore("1")!.PlayerId, db.GetTopScore("1")!.Name));
    }

    // Two whole teams: the live scores add the opponent up from its players.
    private static PlayerGameLine[] Game(double part)
    {
        int N(int full) => (int)Math.Round(full * part);
        PlayerGameLine Part(PlayerGameLine l, int id, int team) => new("", id, team, l.Min * part, N(l.Pts), N(l.Reb!.Value), N(l.Oreb!.Value), N(l.Dreb!.Value), N(l.Ast!.Value),
            N(l.Stl!.Value), N(l.Blk!.Value), N(l.Tov!.Value), N(l.Pf!.Value), N(l.Fgm), N(l.Fga!.Value), N(l.Fg3m!.Value), N(l.Fg3a!.Value), N(l.Ftm), N(l.Fta!.Value), N(l.PlusMinus!.Value));
        return [Part(Huge, 10, 1), Part(Plain, 11, 1), Part(Plain, 12, 2), Part(Bad, 13, 2)];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_score_of_a_live_game_ends_as_the_stored_one(bool won)
    {
        using var db = NewDb();
        var lines = Game(1);
        db.UpsertPlayers([new Player(12, "Other", 2020, 2026), new Player(13, "Another", 2020, 2026)]);
        db.UpsertGames([new Game("1", Season, "Regular Season", new DateOnly(2025, 11, 1), 1, 2, 66, 18)]);
        TeamGameLine Team(int id, bool home, bool w)
        {
            var own = lines.Where(l => l.TeamId == id).ToList();
            int Sum(Func<PlayerGameLine, int?> of) => own.Sum(l => of(l) ?? 0);
            return new TeamGameLine("1", id, home, w, Sum(l => l.Pts), Sum(l => l.Reb), Sum(l => l.Oreb), Sum(l => l.Dreb), Sum(l => l.Ast), Sum(l => l.Stl), Sum(l => l.Blk),
                Sum(l => l.Tov), Sum(l => l.Pf), Sum(l => l.Fgm), Sum(l => l.Fga), Sum(l => l.Fg3m), Sum(l => l.Fg3a), Sum(l => l.Ftm), Sum(l => l.Fta), 0);
        }
        db.UpsertTeamGameLines([Team(1, true, won), Team(2, false, !won)]);
        db.UpsertPlayerGameLines(lines.Select(l => l with { GameId = "1" }));

        foreach (var minutes in new[] { 48, 53.0 }) // overtime changes nothing
        {
            var live = PerformanceScore.SoFar(lines, db.GetScoreWeights(Season), minutes, won ? 1 : 2);
            Assert.Equal(4, live.Count);
            foreach (var l in lines) Assert.Equal(db.GetScore("1", l.PlayerId)!.Value, live[l.PlayerId], 6);
        }
    }

    [Fact]
    public void Halfway_an_ordinary_player_is_ordinary_and_a_huge_half_stands_out()
    {
        var half = PerformanceScore.SoFar(Game(0.5), ScoreWeights.Default, 24, 1);
        Assert.InRange(half[11], 6.4, 7.4);
        Assert.InRange(half[10], 9, 12);
        Assert.True(half[13] < half[12]);
    }

    [Theory]
    [InlineData(3, 12, false)] // under 4 minutes says too little
    [InlineData(4, 12, true)]
    [InlineData(6, 36, false)] // 7.5 of the 10 needed at the end
    [InlineData(8, 36, true)]
    [InlineData(9, 48, false)]
    public void A_score_so_far_needs_minutes(double played, double minutes, bool has) =>
        Assert.Equal(has, PerformanceScore.SoFar([Plain with { Min = played }], ScoreWeights.Default, minutes, null).ContainsKey(11));

    [Fact]
    public void Before_tip_off_there_are_no_scores() => Assert.Empty(PerformanceScore.SoFar([Plain], ScoreWeights.Default, 0, null));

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
        for (var i = 1; i < ScoreWeights.EnoughGames; i++) AddGame(db, i.ToString(), 120, Plain with { Min = 24, PlusMinus = 0 });
        var before = db.GetScore("1", 11);
        AddGame(db, ScoreWeights.EnoughGames.ToString(), 120, Plain with { Min = 24, PlusMinus = 0 });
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

    [Fact]
    public void Scores_from_an_older_formula_are_worked_out_again_on_upgrade()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate(Migrations.Load().Where(m => m.Version < Migrations.ScoreFormula).ToList());
        AddGame(db, "1", Huge);
        db.Scalar("INSERT INTO score_seasons VALUES ('2025-26', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) RETURNING 1");
        db.Migrate();
        using var fresh = NewDb();
        AddGame(fresh, "1", Huge);
        Assert.Equal(fresh.GetScore("1", 10), db.GetScore("1", 10));
    }

    [Fact]
    public void A_legendary_game_counts_as_ten_in_every_average()
    {
        using var db = NewDb();
        AddGame(db, "1", Huge);
        AddGame(db, "2", Plain with { PlayerId = 10 });
        var expected = (10 + db.GetScore("2", 10)!.Value) / 2;
        Assert.True(db.GetScore("1", 10) > PerformanceScore.Ten);
        Assert.Equal(expected, PerformanceScore.Average(db.GetPlayerGames(10).Select(g => g.Score))!.Value, 9);
        Assert.Equal(expected, db.GetRoster(1, Season).Single().Score!.Value, 9);
        var averages = StatQueryRunner.Run(db, new StatQuery { Show = StatShow.Averages, Period = StatPeriod.Season(Season), Sort = "SCORE" });
        Assert.Equal(expected, averages.Rows.Single().Values["SCORE"]!.Value, 9);
    }

    [Fact]
    public void Standing_out_from_the_teammates_raises_a_big_game_most_in_a_win()
    {
        // Barnes's 54 points of 7 December 2026.
        var star = new PlayerGameLine("", 10, 1, 39, 54, 7, 2, 5, 7, 1, 0, 3, 2, 23, 38, 2, 6, 6, 10, 0);
        double Score(PlayerGameLine line, PlayerGameLine mate, bool won = true)
        {
            using var db = NewDb();
            AddGame(db, "1", line, mate);
            if (!won)
            {
                db.Scalar("UPDATE team_game_lines SET won = 1 - won RETURNING 1");
                db.UpsertPlayerGameLines([line with { GameId = "1" }]); // scores are worked out when lines come in
            }
            return db.GetScore("1", 10)!.Value;
        }
        var equal = star with { PlayerId = 11 };
        Assert.True(Score(star, Plain) > Score(star, Plain, won: false));
        Assert.True(Score(star, Plain, won: false) > Score(star, equal) + 0.1);
        Assert.Equal(Score(star, equal), Score(star, equal, won: false)); // no lead, so nothing to add
        Assert.Equal(Score(star, Plain), Score(star, Bad)); // a lead counts only so far
        // Doing more than poor teammates doesn't rescue a poor game.
        var poor = Plain with { PlayerId = 10, Fgm = 5, Fga = 25, Tov = 6 };
        Assert.Equal(Score(poor, Bad), Score(poor, equal));
    }

    [Fact]
    public void Winning_the_minutes_and_a_stingy_defense_raise_the_score_up_to_a_limit()
    {
        using var db = NewDb();
        AddGame(db, "1", Plain with { PlusMinus = -10 }, Plain with { PlayerId = 10, PlusMinus = 10 });
        AddGame(db, "2", 130, Plain with { PlusMinus = 10 });
        AddGame(db, "3", Plain with { PlusMinus = 12 }, Plain with { PlayerId = 10, PlusMinus = 40 });
        Assert.True(db.GetScore("1", 10) > db.GetScore("1", 11));
        Assert.True(db.GetScore("1", 10) > db.GetScore("2", 11)); // the same line, but the opponent scored 30 more
        Assert.Equal(db.GetScore("3", 11), db.GetScore("3", 10)); // garbage time counts no further
    }

    [Theory]
    [InlineData(8.046, "8.05")]
    [InlineData(7.1, "7.10")]
    [InlineData(12.4, "10.00")]
    public void An_average_has_two_decimals_and_no_ten_plus(double score, string text)
    {
        Assert.Equal(text, PerformanceScore.AverageText(score));
        Assert.Equal(text, StatNames.Cell("SCORE", score, StatShow.Averages));
        Assert.Equal(text, StatFormat.Format("SCORE", score, StatView.PerGame));
        Assert.Equal(PerformanceScore.Text(score), StatNames.Cell("SCORE", score, StatShow.Games));
    }

    [Fact]
    public void Carrying_a_team_beats_a_tidy_supporting_game()
    {
        using var db = NewDb();
        // Wembanyama's and Vassell's lines of 20 December 2026, and a 40-point game on 24 shots.
        AddGame(db, "1", new PlayerGameLine("", 10, 1, 35, 27, 12, 2, 10, 1, 0, 4, 3, 4, 8, 17, 0, 4, 11, 12, 10),
            new PlayerGameLine("", 11, 1, 31, 21, 6, 1, 5, 5, 2, 0, 0, 2, 8, 15, 3, 7, 2, 2, 22));
        AddGame(db, "2", new PlayerGameLine("", 10, 1, 37, 40, 3, 0, 3, 8, 0, 1, 3, 2, 14, 24, 4, 8, 8, 11, -3));
        Assert.True(db.GetScore("1", 10) > db.GetScore("1", 11));
        Assert.InRange(db.GetScore("2", 10)!.Value, 8.5, 9.4);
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
        Rgb low = ScoreColors.Hue(1), yellow = ScoreColors.Hue(6.4), green = ScoreColors.Hue(7.1), blue = ScoreColors.Hue(8.4), deep = ScoreColors.Hue(9.9);
        Assert.True(low.R > 200 && low.G < 90);
        Assert.True(yellow.R > 200 && yellow.G > 170 && yellow.B < 100);
        Assert.True(green.G > green.R && green.G > green.B);
        Assert.True(blue.B > blue.G && blue.G > blue.R);
        Assert.True(ScoreColors.Contrast(deep, Rgb.Parse("FFFFFF")) > ScoreColors.Contrast(blue, Rgb.Parse("FFFFFF")));
        foreach (var dark in new[] { true, false })
            for (var s = 10; s <= 99; s++)
            {
                var look = ScoreColors.Look(s / 10.0, dark);
                Assert.True(ScoreColors.Contrast(look.Fill, look.Text) >= 4.5, $"{s / 10.0} dark {dark}: {ScoreColors.Contrast(look.Fill, look.Text):0.0}");
                Assert.True(ScoreColors.Contrast(look.Edge, look.Fill) >= 1.25, $"edge at {s / 10.0} dark {dark}");
                if (s == 10) continue;
                var p = ScoreColors.Look((s - 1) / 10.0, dark).Fill;
                Assert.True(Math.Abs(look.Fill.R - p.R) + Math.Abs(look.Fill.G - p.G) + Math.Abs(look.Fill.B - p.B) < 40, $"jump at {s / 10.0}");
            }
        foreach (var dark in new[] { true, false })
        {
            foreach (var won in new[] { true, false })
            {
                var look = ScoreColors.Result(won, dark);
                Assert.True(ScoreColors.Contrast(look.Fill, look.Text) >= 4.5);
                Assert.True(won ? look.Text.G > look.Text.R : look.Text.R > look.Text.G);
            }
            Assert.True(ScoreColors.Contrast(ScoreColors.Ten(dark).Fill, ScoreColors.Ten(dark).Text) >= 4.5);
            Assert.True(ScoreColors.Contrast(ScoreColors.TenEnd(dark), ScoreColors.Ten(dark).Text) >= 4.5);
            Assert.True(ScoreColors.Contrast(ScoreColors.Legendary(dark).Fill, ScoreColors.Legendary(dark).Text) >= 4.5);
        }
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
            Assert.Equal(PerformanceScore.Ten, row.Values[0]); // a 10+ counts as 10
            Assert.Equal([0], row.LeaderIndexes);
        }
    }
}
