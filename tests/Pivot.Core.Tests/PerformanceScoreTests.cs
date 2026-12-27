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
            var live = PerformanceScore.SoFar(lines, minutes);
            Assert.Equal(4, live.Count);
            foreach (var l in lines) Assert.Equal(db.GetScore("1", l.PlayerId)!.Value, live[l.PlayerId], 6);
        }
    }

    [Fact]
    public void A_live_score_starts_at_six_and_shows_where_the_game_is_heading()
    {
        var nothing = new PlayerGameLine("", 10, 1, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Assert.Equal(6, PerformanceScore.SoFar([nothing], 12)[10], 1);
        // Three quarters say where it is heading, so they score about what a whole game of the same does.
        var late = PerformanceScore.SoFar(Game(0.75), 36);
        var full = PerformanceScore.SoFar(Game(1), 48);
        Assert.True(late[13] < late[12] && late[11] < late[10]);
        Assert.All(new[] { 11, 12 }, id => Assert.InRange(late[id] - full[id], -0.5, 0.5));
        // A few minutes say little: two baskets or two misses make nobody a star or a flop.
        Assert.InRange(PerformanceScore.SoFar([nothing with { Pts = 4, Fgm = 2, Fga = 2 }], 6)[10], 6.3, 6.9);
        Assert.InRange(PerformanceScore.SoFar([nothing with { Fga = 2 }], 6)[10], 5, 5.8);
        // Between the two it moves by no more than a band of minutes does.
        var steady = Enumerable.Range(14, 24).Select(m => PerformanceScore.SoFar([Plain with { Min = 13 }], m)[11]).ToList();
        Assert.All(steady.Zip(steady.Skip(1)), x => Assert.InRange(x.Second - x.First, -0.7, 0.7));
    }

    [Theory]
    [InlineData(3, 12, false)] // under 4 minutes says too little
    [InlineData(4, 12, true)]
    [InlineData(6, 36, false)] // 7.5 of the 10 needed at the end
    [InlineData(8, 36, true)]
    [InlineData(9, 48, false)]
    public void A_score_so_far_needs_minutes(double played, double minutes, bool has) =>
        Assert.Equal(has, PerformanceScore.SoFar([Plain with { Min = played }], minutes).ContainsKey(11));

    [Fact]
    public void Before_tip_off_there_are_no_scores() => Assert.Empty(PerformanceScore.SoFar([Plain], 0));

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

    /// <summary>Nine whole games of December 2026 with what Sofascore gave thirteen of the players: stars, a scoreless starter, awful nights and short ones.</summary>
    [Fact]
    public void Real_games_score_what_Sofascore_gives_them()
    {
        using var db = NewDb();
        var ratings = new List<(string Game, int Player, double Theirs)>();
        var rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sofascore_games.csv")).Skip(1).Select(l => l.Split(',')).ToList();
        foreach (var game in rows.GroupBy(r => r[0]))
        {
            var teams = game.Select(r => int.Parse(r[1])).Distinct().ToList();
            db.UpsertGames([new Game(game.Key, "2026-27", "Regular Season", new DateOnly(2026, 12, 25), teams[0], teams[1], 100, 99)]);
            db.UpsertPlayerGameLines(game.Select(r =>
            {
                int N(int i) => int.Parse(r[i]);
                if (r[20] != "") ratings.Add((r[0], N(2), double.Parse(r[20], System.Globalization.CultureInfo.InvariantCulture)));
                return new PlayerGameLine(r[0], N(2), N(1), N(3), N(5), N(6) + N(7), N(6), N(7), N(8), N(9), N(10), N(11), N(12), N(13), N(14), N(15), N(16), N(17), N(18), N(19));
            }));
        }
        double[] Apart() => ratings.Select(r => Math.Abs(db.GetScore(r.Game, r.Player)!.Value - r.Theirs)).ToArray();
        Assert.Equal(13, ratings.Count);
        var whole = Apart();
        db.SetExactMinutes("2026-27", rows.Where(r => r[4] != "").Select(r => (r[0], int.Parse(r[2]), int.Parse(r[4]))));
        var exact = Apart();
        Assert.All(ratings.Zip(exact), x => Assert.True(x.Second < 0.25, $"{x.First}: {x.Second:0.00} apart"));
        Assert.True(exact.Average() < 0.08 && exact.Average() <= whole.Average(), $"{exact.Average():0.000} apart with exact minutes, {whole.Average():0.000} without");
    }

    private static double Of(PlayerGameLine line, params PlayerGameLine[] others) => PerformanceScore.Of([line, .. others])[line.PlayerId];

    [Fact]
    public void The_same_line_scores_the_same_in_every_season_and_no_lower_than_three()
    {
        using var db = NewDb();
        var loser = Plain with { PlayerId = 12, TeamId = 2, Pts = 0, Fgm = 0, Fg3m = 0, Ftm = 0 };
        var winner = Plain with { Pts = 20 };
        AddGame(db, "1", winner, loser);
        db.UpsertGames([new Game("2", "1995-96", "Regular Season", new DateOnly(1996, 1, 1), 1, 2, 120, 100)]);
        db.UpsertPlayerGameLines([winner with { GameId = "2" }, loser with { GameId = "2" }]);
        Assert.Equal(db.GetScore("1", 11), db.GetScore("2", 11));
        // Nobody kept plus-minus then: the player's minutes of a win by 20 stand in, 12.5 here.
        db.UpsertPlayerGameLines([winner with { GameId = "2", PlusMinus = null }]);
        Assert.InRange(db.GetScore("2", 11)!.Value - db.GetScore("1", 11)!.Value, 0.08, 0.2);
        AddGame(db, "3", Bad with { Fga = 30, Tov = 9 });
        Assert.Equal(PerformanceScore.Lowest, db.GetScore("3", 11));
    }

    // A teammate who played the most, so that the minutes of the others say something.
    private static readonly PlayerGameLine Busiest = Plain with { PlayerId = 20, Min = 38 };

    [Theory]
    [InlineData(18, 23, true)] // up to 24 minutes
    [InlineData(12, 15, true)]
    [InlineData(26, 35, true)]
    [InlineData(23, 25, false)] // over the edge: the next band asks for more
    [InlineData(35, 36.2, false)]
    public void Within_a_band_of_minutes_the_same_line_in_less_time_is_worth_more(double less, double more, bool higher)
    {
        var (shorter, longer) = (Of(Plain with { Min = less, Seconds = (int)(less * 60) }, Busiest), Of(Plain with { Min = more, Seconds = (int)(more * 60) }, Busiest));
        Assert.Equal(higher, shorter > longer);
    }

    [Fact]
    public void Whole_minutes_on_an_edge_count_for_half_on_either_side()
    {
        double At(double min, double exact) => Of(Plain with { Min = min, Seconds = (int)(exact * 60) }, Busiest);
        var whole = Of(Plain with { Min = 24 }, Busiest);
        Assert.InRange(whole, At(24, 23.9) + 0.05, At(24, 24.1) - 0.05);
        // Away from the edges they say all there is to know.
        Assert.Equal(At(20, 20), Of(Plain with { Min = 20 }, Busiest), 6);
    }

    [Fact]
    public void Exact_minutes_change_the_stored_score_and_go_when_the_minutes_are_corrected()
    {
        using var db = NewDb();
        db.UpsertPlayers([new Player(20, "Busiest", 2020, 2026)]);
        AddGame(db, "1", Plain with { Min = 24 }, Busiest);
        var whole = db.GetScore("1", 11);
        Assert.Equal(new DateOnly(2025, 11, 2), db.FirstGameWithoutExactMinutes(Season, DateOnly.MinValue));
        db.SetExactMinutes(Season, [("1", 11, 24 * 60 + 20), ("1", 20, 38 * 60), ("9", 11, 600)]); // a game Pivot doesn't have
        var exact = db.GetScore("1", 11);
        Assert.True(exact > whole);
        Assert.Null(db.FirstGameWithoutExactMinutes(Season, DateOnly.MinValue));
        AddGame(db, "1", Plain with { Min = 24 }, Busiest); // the same box score again
        Assert.Equal(exact, db.GetScore("1", 11));
        AddGame(db, "1", Plain with { Min = 27 });
        Assert.NotNull(db.FirstGameWithoutExactMinutes(Season, DateOnly.MinValue));
        db.SetExactMinutes(Season, [("1", 11, 600)]); // nowhere near 27 minutes: one of the two is wrong
        Assert.NotNull(db.FirstGameWithoutExactMinutes(Season, DateOnly.MinValue));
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
        db.Scalar("UPDATE player_game_lines SET score = 5 RETURNING 1");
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
    public void Each_thing_a_player_does_moves_the_score_the_right_way()
    {
        using var db = NewDb();
        double Score(PlayerGameLine line)
        {
            AddGame(db, "1", line with { PlayerId = 11 });
            return db.GetScore("1", 11)!.Value;
        }
        var plain = Score(Plain);
        foreach (var better in new[] { Plain with { Oreb = 2 }, Plain with { Dreb = 5 }, Plain with { Ast = 5 }, Plain with { Stl = 2 }, Plain with { Blk = 1 }, Plain with { Tov = 1 },
            Plain with { Pf = 1 }, Plain with { Fga = 10 }, Plain with { Fta = 2 }, Plain with { PlusMinus = 10 }, Plain with { Fg3m = 3 } })
            Assert.True(Score(better) > plain, better.ToString());
        // The sixth foul costs more than the second.
        Assert.True(Score(Plain with { Pf = 5 }) - Score(Plain with { Pf = 6 }) > 3 * (Score(Plain with { Pf = 1 }) - plain));
        // The same line is worth more in a game where nobody else did much, down to four fifths of it.
        PlayerGameLine[] Others(int each) => Enumerable.Range(30, 14).Select(i => Plain with { PlayerId = i, Pts = each, TeamId = 1 + i % 2, Min = 30 }).ToArray();
        Assert.True(Of(Huge, Others(4)) > Of(Huge, Others(13)) && Of(Huge, Others(13)) > Of(Huge, Others(20)));
        Assert.Equal(Of(Plain, Others(20)), Of(Plain, Others(30)), 6);
    }

    [Fact]
    public void Big_nights_get_something_on_top_and_awful_shooting_costs_more()
    {
        static double Step(PlayerGameLine under, PlayerGameLine at, PlayerGameLine over) => (Of(at) - Of(under)) - (Of(over) - Of(at));
        var star = Plain with { Pts = 38, Fgm = 12, Fga = 30, Fg3m = 4, Fg3a = 7, Ftm = 10, Fta = 10 };
        Assert.Equal(0.22, Step(star with { Ast = 11 }, star with { Ast = 12 }, star with { Ast = 13 }), 2);
        Assert.Equal(0.14, Step(star with { Stl = 4 }, star with { Stl = 5 }, star with { Stl = 6 }), 2);
        Assert.Equal(0.16, Step(star with { Blk = 4 }, star with { Blk = 5 }, star with { Blk = 6 }), 2);
        Assert.Equal(0.11, Step(star with { Dreb = 16 }, star with { Dreb = 17 }, star with { Dreb = 18 }), 2);
        Assert.Equal(0.19, Of(star with { Pts = 40 }) - Of(star with { Pts = 39 }), 2);
        // Three of 15 rather than four: more than the shot itself.
        var cold = star with { Fg3m = 0, Fg3a = 0, Fga = 15 };
        Assert.True(Of(cold with { Fgm = 4 }) - Of(cold with { Fgm = 3 }) > Of(cold with { Fgm = 5 }) - Of(cold with { Fgm = 4 }) + 0.15);
        Assert.True(Of(star with { Fg3m = 2, Fg3a = 7 }) - Of(star with { Fg3m = 1, Fg3a = 7 }) > Of(star with { Fg3m = 3, Fg3a = 7 }) - Of(star with { Fg3m = 2, Fg3a = 7 }) + 0.15);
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
    public void A_tidy_supporting_game_can_beat_a_star_who_missed_a_lot()
    {
        using var db = NewDb();
        // Wembanyama's and Vassell's lines of 20 December 2026 (7.8 and 8.5 on Sofascore), and a 40-point game on 24 shots.
        AddGame(db, "1", new PlayerGameLine("", 10, 1, 35, 27, 12, 2, 10, 1, 0, 4, 3, 4, 8, 17, 0, 4, 11, 12, 10),
            new PlayerGameLine("", 11, 1, 31, 21, 6, 1, 5, 5, 2, 0, 0, 2, 8, 15, 3, 7, 2, 2, 22));
        AddGame(db, "2", new PlayerGameLine("", 10, 1, 37, 40, 3, 0, 3, 8, 0, 1, 3, 2, 14, 24, 4, 8, 8, 11, -3));
        Assert.True(db.GetScore("1", 11) > db.GetScore("1", 10));
        Assert.InRange(db.GetScore("2", 10)!.Value, 8.5, 9.4);
    }

    [Theory]
    [InlineData(6.04, "6.0", ScoreTier.Normal)]
    [InlineData(9.94, "9.9", ScoreTier.Normal)]
    [InlineData(9.96, "10", ScoreTier.Ten)]
    [InlineData(11.9, "10", ScoreTier.Ten)]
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

    [Theory]
    [InlineData(3.0, false, ScoreStep.Plain)]
    [InlineData(6.94, false, ScoreStep.Plain)]
    [InlineData(6.96, false, ScoreStep.Seven)] // shown as 7.0
    [InlineData(6.96, true, ScoreStep.Plain)] // shown as 6.96
    [InlineData(7.94, false, ScoreStep.Seven)]
    [InlineData(8.0, true, ScoreStep.Eight)]
    [InlineData(9.94, false, ScoreStep.Nine)]
    [InlineData(9.96, false, ScoreStep.Ten)]
    [InlineData(12.0, false, ScoreStep.Legendary)]
    [InlineData(10.0, true, ScoreStep.Nine)]
    public void Each_whole_number_is_a_step(double score, bool average, ScoreStep step) => Assert.Equal(step, PerformanceScore.Step(score, average));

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
