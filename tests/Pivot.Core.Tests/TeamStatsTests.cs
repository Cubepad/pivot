using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class TeamStatsTests
{
    const string Reg = "Regular Season";
    const string S = "2007-08";
    static readonly DateOnly D0 = new(2007, 11, 1);

    static TeamGameLine Line(string gid, int team, bool home, bool won, int pts, int reb = 40, int oreb = 10, int ast = 20,
        int tov = 12, int fgm = 38, int fga = 85, int fg3m = 10, int fg3a = 25, int ftm = 14, int fta = 20) =>
        new(gid, team, home, won, pts, reb, oreb, reb - oreb, ast, 0, 0, tov, 0, fgm, fga, fg3m, fg3a, ftm, fta, 0);

    /// <summary>Both rows of a game; box lines are skipped when homeLine/awayLine are null.</summary>
    static TeamGameRow[] Game(string id, int day, int home, int away, int? hp, int? ap, string type = Reg,
        TeamGameLine? hl = null, TeamGameLine? al = null, double minutes = 240)
    {
        var date = D0.AddDays(day);
        return
        [
            new(home, id, S, type, date, true, away, "AWY", hp, ap, hl, al, minutes),
            new(away, id, S, type, date, false, home, "HOM", ap, hp, al, hl, minutes),
        ];
    }

    /// <summary>One team's rows: W/L per game, one day apart.</summary>
    static List<TeamGameRow> Results(string pattern, bool home = true, string type = Reg)
    {
        var rows = new List<TeamGameRow>();
        for (var i = 0; i < pattern.Length; i++)
            rows.Add(new(1, "G" + i, S, type, D0.AddDays(i), home, 2, "OPP",
                pattern[i] == 'W' ? 100 : 90, pattern[i] == 'W' ? 90 : 100, null, null, 240));
        return rows;
    }

    static StatValue Stat(IReadOnlyDictionary<int, IReadOnlyList<StatValue>> t, int team, string key) =>
        t[team].Single(s => s.Key == key);

    [Fact]
    public void Record_counts_final_regular_season_games_only()
    {
        var rows = Results("WWL");
        rows.Add(new(1, "NF", S, Reg, D0.AddDays(10), true, 2, "OPP", null, null, null, null, 240));
        rows.Add(new(1, "PO", S, "Playoffs", D0.AddDays(11), true, 2, "OPP", 100, 90, null, null, 240));
        var r = TeamStats.Record(rows);
        Assert.Equal(2, r.Wins);
        Assert.Equal(1, r.Losses);
        Assert.Equal(2 / 3.0, r.WinPct!.Value, 6);
        Assert.Equal("2-1", r.Home);
        Assert.Equal("0-0", r.Away);
        Assert.Equal("2-1", r.LastTen);
    }

    [Fact]
    public void Streak_reads_latest_run()
    {
        Assert.Equal("W3", TeamStats.Record(Results("LWWW")).Streak);
        Assert.Equal("L2", TeamStats.Record(Results("WWLL")).Streak);
    }

    [Fact]
    public void Streak_is_dash_without_games()
    {
        var r = TeamStats.Record([]);
        Assert.Equal("—", r.Streak);
        Assert.Null(r.WinPct);
        Assert.Equal("0-0", r.LastTen);
    }

    [Fact]
    public void Last_ten_and_home_away_split()
    {
        var rows = Results("LLLLLWWWWWWWWWW");
        Assert.Equal("10-0", TeamStats.Record(rows).LastTen);
        var mixed = Results("WL", home: true).Concat(Results("WWL", home: false).Select(r => r with { GameId = "A" + r.GameId, Date = r.Date.AddDays(5) })).ToList();
        var rec = TeamStats.Record(mixed);
        Assert.Equal("1-1", rec.Home);
        Assert.Equal("2-1", rec.Away);
    }

    [Fact]
    public void Win_pct_trend_steps_per_game()
    {
        var rows = Results("WLWW");
        rows.Add(new(1, "NF", S, Reg, D0.AddDays(10), true, 2, "OPP", null, null, null, null, 240));
        var t = TeamStats.WinPctTrend(rows);
        Assert.Equal([(1.0, 1.0), (2.0, 0.5), (3.0, 2 / 3.0), (4.0, 0.75)], t);
    }

    [Fact]
    public void Possessions_ratings_and_pace_match_hand_calculation()
    {
        // Team 1: 100 pts, FGA 85, OREB 10, TOV 12, FTA 20 -> 85-10+12+8.8 = 95.8
        // Team 2:  90 pts, FGA 80, OREB 8,  TOV 15, FTA 25 -> 80-8+15+11   = 98.0
        // Game possessions = 96.9. Team minutes 240 -> pace = 48*96.9/48 = 96.9
        var l1 = Line("G", 1, true, true, 100, reb: 40, oreb: 10, ast: 20, tov: 12, fgm: 38, fga: 85, fg3m: 10, fg3a: 25, ftm: 14, fta: 20);
        var l2 = Line("G", 2, false, false, 90, reb: 35, oreb: 8, ast: 15, tov: 15, fgm: 33, fga: 80, fg3m: 6, fg3a: 20, ftm: 18, fta: 25);
        var t = TeamStats.SeasonTable(Game("G", 0, 1, 2, 100, 90, hl: l1, al: l2));
        Assert.Equal(100, Stat(t, 1, "pts").Value);
        Assert.Equal(90, Stat(t, 1, "opp_pts").Value);
        Assert.Equal(40, Stat(t, 1, "reb").Value);
        Assert.Equal(20, Stat(t, 1, "ast").Value);
        Assert.Equal(12, Stat(t, 1, "tov").Value);
        Assert.Equal(0.447, Stat(t, 1, "fg_pct").Value);   // 38/85
        Assert.Equal(0.4, Stat(t, 1, "fg3_pct").Value);    // 10/25
        Assert.Equal(0.7, Stat(t, 1, "ft_pct").Value);     // 14/20
        Assert.Equal(0.506, Stat(t, 1, "efg_pct").Value);  // (38+5)/85
        Assert.Equal(103.2, Stat(t, 1, "ortg").Value);     // 100*100/96.9 = 103.199
        Assert.Equal(92.9, Stat(t, 1, "drtg").Value);      // 100*90/96.9 = 92.879
        Assert.Equal(10.3, Stat(t, 1, "net").Value);       // 10.320
        Assert.Equal(96.9, Stat(t, 1, "pace").Value);
        Assert.Equal(-10.3, Stat(t, 2, "net").Value);
    }

    static TeamGameRow[] League(int teams, Func<int, int> pts, Func<int, int> oppPts)
    {
        // team i hosts team i+1 (wrapping), so every team has one home game; scores set per home team
        var rows = new List<TeamGameRow>();
        for (var i = 1; i <= teams; i++)
        {
            var away = i % teams + 1;
            rows.AddRange(Game("G" + i, i, i, away, pts(i), oppPts(i)));
        }
        return rows.ToArray();
    }

    [Fact]
    public void Lower_is_better_for_drtg_tov_and_opp_pts()
    {
        var l1 = Line("G", 1, true, true, 100, tov: 10);
        var l2 = Line("G", 2, false, false, 90, tov: 20);
        var t = TeamStats.SeasonTable(Game("G", 0, 1, 2, 100, 90, hl: l1, al: l2));
        Assert.Equal(1, Stat(t, 1, "pts").Rank);
        Assert.Equal(2, Stat(t, 2, "pts").Rank);
        Assert.Equal(1, Stat(t, 1, "opp_pts").Rank);   // allows 90 vs 100
        Assert.Equal(1, Stat(t, 1, "tov").Rank);       // 10 vs 20
        Assert.Equal(1, Stat(t, 1, "drtg").Rank);
        Assert.Equal(2, Stat(t, 2, "drtg").Rank);
        Assert.Equal(1, Stat(t, 1, "net").Rank);
    }

    [Fact]
    public void Ties_share_a_rank()
    {
        // 4 teams in two games: pts 100,100 / 90,80 -> ranks 1,1 (tied), 3, 4
        var rows = Game("A", 0, 1, 2, 100, 100).Concat(Game("B", 1, 3, 4, 90, 80)).ToList();
        var t = TeamStats.SeasonTable(rows);
        Assert.Equal(1, Stat(t, 1, "pts").Rank);
        Assert.True(Stat(t, 1, "pts").Tied);
        Assert.Equal(1, Stat(t, 2, "pts").Rank);
        Assert.Equal(3, Stat(t, 3, "pts").Rank);
        Assert.False(Stat(t, 3, "pts").Tied);
        Assert.Equal(4, Stat(t, 4, "pts").Rank);
        Assert.Equal(4, Stat(t, 3, "pts").Of);
    }

    [Fact]
    public void Rank_text_formats_ordinals_and_ties()
    {
        Assert.Equal("1st of 30", TeamStats.RankText(1, false, 30));
        Assert.Equal("2nd of 30", TeamStats.RankText(2, false, 30));
        Assert.Equal("3rd of 30", TeamStats.RankText(3, false, 30));
        Assert.Equal("4th of 30", TeamStats.RankText(4, false, 30));
        Assert.Equal("11th of 30", TeamStats.RankText(11, false, 30));
        Assert.Equal("12th of 30", TeamStats.RankText(12, false, 30));
        Assert.Equal("13th of 30", TeamStats.RankText(13, false, 30));
        Assert.Equal("21st of 30", TeamStats.RankText(21, false, 30));
        Assert.Equal("22nd of 30", TeamStats.RankText(22, false, 30));
        Assert.Equal("23rd of 30", TeamStats.RankText(23, false, 30));
        Assert.Equal("T-4th of 30", TeamStats.RankText(4, true, 30));
        Assert.Equal("—", TeamStats.RankText(null, false, 30));
    }

    [Fact]
    public void Rank_is_out_of_teams_that_played()
    {
        // 29 teams: team 30 never appears. Teams 1..29 in a ring of 29 games.
        var t = TeamStats.SeasonTable(League(29, i => 100 + i, i => 90));
        Assert.Equal(29, t.Count);
        Assert.All(t.Values.SelectMany(v => v).Where(s => s.Key is "pts" or "opp_pts"), s => Assert.Equal(29, s.Of));
        Assert.Equal("1st of 29", TeamStats.RankText(Stat(t, 29, "pts").Rank, Stat(t, 29, "pts").Tied, Stat(t, 29, "pts").Of));
    }

    [Fact]
    public void Teams_without_a_value_are_not_ranked_or_counted()
    {
        // Team 3 and 4 only have a not-final game and no box lines.
        var rows = Game("A", 0, 1, 2, 100, 90).Concat(Game("B", 1, 3, 4, null, null)).ToList();
        var t = TeamStats.SeasonTable(rows);
        Assert.Equal(4, t.Count);
        Assert.Null(Stat(t, 3, "pts").Value);
        Assert.Null(Stat(t, 3, "pts").Rank);
        Assert.Equal(2, Stat(t, 1, "pts").Of);
        Assert.Equal(2, Stat(t, 2, "pts").Rank);
    }

    [Fact]
    public void Games_without_box_lines_count_for_points_but_not_box_stats()
    {
        var l1 = Line("A", 1, true, true, 100, reb: 40);
        var l2 = Line("A", 2, false, false, 90, reb: 30);
        var rows = Game("A", 0, 1, 2, 100, 90, hl: l1, al: l2).Concat(Game("B", 1, 1, 2, 80, 60)).ToList();
        var t = TeamStats.SeasonTable(rows);
        Assert.Equal(90, Stat(t, 1, "pts").Value);   // (100+80)/2
        Assert.Equal(40, Stat(t, 1, "reb").Value);   // only game A
    }

    [Fact]
    public void Empty_season_gives_null_values_not_nan()
    {
        Assert.Empty(TeamStats.SeasonTable([]));
        var t = TeamStats.SeasonTable(Game("A", 0, 1, 2, null, null));
        Assert.All(t.Values.SelectMany(v => v), s =>
        {
            Assert.Null(s.Value);
            Assert.Null(s.Rank);
            Assert.Equal(0, s.Of);
        });
        var zero = Line("A", 1, true, true, 0, fga: 0, fta: 0, fg3a: 0, oreb: 0, tov: 0);
        var zeroOpp = Line("A", 2, false, false, 0, fga: 0, fta: 0, fg3a: 0, oreb: 0, tov: 0);
        var z = TeamStats.SeasonTable(Game("A", 0, 1, 2, 0, 0, hl: zero, al: zeroOpp));
        Assert.Null(Stat(z, 1, "fg_pct").Value);
        Assert.Null(Stat(z, 1, "ortg").Value);
        Assert.Null(Stat(z, 1, "pace").Value);
    }

    [Fact]
    public void Visible_switches_black_on_dark()
    {
        var dark = Rgb.Parse("#202020");
        var light = Rgb.Parse("#FBFBFB");
        const int Bkn = 1610612751, Okc = 1610612760;
        Assert.Equal(Rgb.Parse("#FFFFFF"), TeamColors.Visible(Bkn, "2024-25", dark));
        Assert.Equal(Rgb.Parse("#000000"), TeamColors.Visible(Bkn, "2024-25", light));
        Assert.Equal(Rgb.Parse("#007AC1"), TeamColors.Visible(Okc, "2024-25", dark));
    }
}
