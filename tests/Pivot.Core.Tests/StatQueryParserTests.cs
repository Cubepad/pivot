using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Tests;

public sealed class StatSearchDb : IDisposable
{
    public const int Lal = 1610612747, Bos = 1610612738, Por = 1610612757, Phi = 1610612755, Lac = 1610612746, Was = 1610612764;
    public const int LeBron = 2544, Jokic = 203999, Steph = 201939, Seth = 203552, Shaq = 406, Green = 1, Rook = 2;
    public PivotDb Db { get; }

    public StatSearchDb()
    {
        Db = new PivotDb("Data Source=:memory:");
        Db.Migrate();
        Db.UpsertTeamSeasons([
            new(Lal, "2026-27", "", "Los Angeles Lakers", "LAL"), new(Lac, "2026-27", "", "LA Clippers", "LAC"),
            new(Bos, "2026-27", "", "Boston Celtics", "BOS"), new(Por, "2026-27", "", "Portland Trail Blazers", "POR"),
            new(Phi, "2026-27", "", "Philadelphia 76ers", "PHI"), new(Was, "2026-27", "", "Washington Wizards", "WAS"),
        ]);
        Db.UpsertPlayers([
            new(LeBron, "LeBron James", 2003, 2026), new(Jokic, "Nikola Jokić", 2015, 2026), new(Steph, "Stephen Curry", 2009, 2026),
            new(Seth, "Seth Curry", 2013, 2025), new(Shaq, "Shaquille O'Neal", 1992, 2010), new(Green, "Draymond Green", 2012, 2026),
            new(Rook, "New Rook", 2026, 2026), new(3, "Jaren Jackson Jr.", 2018, 2026), new(4, "LaMelo Ball", 2020, 2026), new(5, "Gerald Glass", 1990, 1995),
        ]);
        Db.UpsertGames([
            Game("A", new(2026, 12, 5), Lal, Bos, 120, 110), Game("B", new(2026, 12, 10), Bos, Lal, 101, 99),
            Game("C", new(2026, 11, 2), Lal, Por, 90, 100), new("D", "2004-05", "Playoffs", new(2005, 5, 1), Lal, Bos, 100, 80),
            Game("E", new(2026, 12, 25), Lal, Bos, null, null),
        ]);
        foreach (var (g, home, away, h, a) in new[] { ("A", Lal, Bos, 120, 110), ("B", Bos, Lal, 101, 99), ("C", Lal, Por, 90, 100), ("D", Lal, Bos, 100, 80) })
            Db.UpsertTeamGameLines([TeamLine(g, home, true, h, a), TeamLine(g, away, false, a, h)]);
        Db.UpsertPlayerGameLines([
            Line("A", LeBron, Lal, 28, 10, 10, fgm: 10, fga: 14, ftm: 5, fta: 6), Line("B", LeBron, Lal, 40, 5, 5, fgm: 15, fga: 30, ftm: 5, fta: 8),
            Line("C", LeBron, Lal, 12, 3, 2, fgm: 5, fga: 15, ftm: 2, fta: 2),
            Line("A", Steph, Bos, 33, 4, 6, fgm: 11, fga: 20, fg3m: 8, fg3a: 12, ftm: 3, fta: 3), Line("B", Steph, Bos, 20, 2, 12, fgm: 7, fga: 12, fg3m: 4, fg3a: 8, ftm: 2, fta: 2),
            Line("A", Rook, Bos, 2, 0, 0, fgm: 1, fga: 1), Line("C", Rook, Por, 15, 11, 1, fgm: 6, fga: 9, ftm: 3, fta: 4),
            Line("B", Green, Bos, 0, 0, 0, min: 0), Line("D", Shaq, Lal, 30, 15, 2, fgm: 13, fga: 20, ftm: 4, fta: 10),
            Line("C", Seth, Por, 5, 0, 0, fgm: 2, fga: 4, fg3m: 1, fg3a: 2),
        ]);
    }

    private static Game Game(string id, DateOnly date, int home, int away, int? h, int? a) => new(id, "2026-27", "Regular Season", date, home, away, h, a);

    private static TeamGameLine TeamLine(string g, int team, bool home, int pts, int opp) =>
        new(g, team, home, pts > opp, pts, 40, 10, 30, 25, 8, 5, 12, 20, 40, 85, 12, 30, 18, 22, pts - opp);

    private static PlayerGameLine Line(string g, int player, int team, int pts, int reb, int ast, int fgm = 0, int fga = 0, int fg3m = 0, int fg3a = 0,
        int ftm = 0, int fta = 0, double min = 30) => new(g, player, team, min, pts, reb, 0, reb, ast, 1, 0, 2, 2, fgm, fga, fg3m, fg3a, ftm, fta, 5);

    public void Dispose() => Db.Dispose();
}

public class StatQueryParserTests(StatSearchDb data) : IClassFixture<StatSearchDb>
{
    private static readonly DateOnly Today = new(2026, 12, 21); // a Monday

    private StatParse Parse(string text) => StatQueryParser.Parse(data.Db, text, Today);

    private static string Limits(StatQuery q) => string.Join(" & ", q.Conditions.Where(c => !c.Implied).Select(StatNames.Describe));

    [Fact]
    public void TheUsersExample()
    {
        var p = Parse("players that scored under 30 points with over 70% true shooting this month");
        Assert.Empty(p.Unread);
        Assert.Equal((false, StatShow.Games), (p.Query.Teams, p.Query.Show));
        Assert.Equal([new StatCondition("PTS", StatOp.Under, 30), new StatCondition("TS%", StatOp.Over, 0.7)], p.Query.Conditions);
        Assert.Equal(new StatPeriod("This month", new(2026, 12, 1), Today), p.Query.Period);
        Assert.Equal(("PTS", true), (p.Query.Sort, p.Query.Descending));
    }

    [Theory]
    [InlineData("best performances last night", StatShow.Games, "SCORE", true)]
    [InlineData("best player this month", StatShow.Averages, "SCORE", true)]
    [InlineData("worst performances this week", StatShow.Games, "SCORE", false)]
    [InlineData("mvp ladder", StatShow.Averages, "SCORE", true)]
    [InlineData("lebron best games", StatShow.Games, "SCORE", true)]
    [InlineData("best season by a player", StatShow.Averages, "SCORE", true)]
    [InlineData("top players in steals", StatShow.Averages, "STL", true)]
    [InlineData("best games with 5 blocks", StatShow.Games, "SCORE", true)]
    [InlineData("best teams this season", StatShow.Averages, "PLUS_MINUS", true)]
    [InlineData("best defensive teams", StatShow.Averages, "OPP_PTS", false)]
    [InlineData("who is leading the league in scoring", StatShow.Averages, "PTS", true)]
    [InlineData("who leads the lakers in assists", StatShow.Averages, "AST", true)]
    [InlineData("scoring champion", StatShow.Averages, "PTS", true)]
    [InlineData("who fouls the most", StatShow.Totals, "PF", true)]
    [InlineData("who turns the ball over the most", StatShow.Totals, "TOV", true)]
    [InlineData("who takes the most threes", StatShow.Totals, "FG3A", true)]
    [InlineData("least efficient scorers taking 15 shots", StatShow.Averages, "TS%", false)]
    [InlineData("top 5 players by true shooting min 20 ppg", StatShow.Averages, "TS%", true)]
    [InlineData("compare lebron and jokic", StatShow.Averages, "PTS", true)]
    [InlineData("players with three 40 point games", StatShow.Counts, "GAMES", true)]
    [InlineData("players who scored 30 points twice this month", StatShow.Counts, "GAMES", true)]
    public void EverydayQuestions_AreUnderstood(string text, StatShow show, string sort, bool descending)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.True(p.Meaningful);
        Assert.Equal((show, sort, descending), (p.Query.Show, p.Query.Sort, p.Query.Descending));
    }

    [Theory]
    // One game back, over all seasons, newest first; the teams themselves when only teams are named.
    [InlineData("last game lakers beat the celtics", "LAL v BOS won")]
    [InlineData("lakers last win against the celtics", "LAL v BOS won")]
    [InlineData("when did the lakers last beat the celtics", "LAL v BOS won")]
    [InlineData("last time the lakers beat the celtics", "LAL v BOS won")]
    [InlineData("last time the lakers defeated the celtics", "LAL v BOS won")]
    [InlineData("latest lakers win over the celtics", "LAL v BOS won")]
    [InlineData("last time the celtics lost to the lakers", "BOS v LAL lost")]
    [InlineData("most recent celtics loss to the lakers", "BOS v LAL lost")]
    [InlineData("when were the celtics last beaten by the lakers", "BOS v LAL lost")]
    [InlineData("last lakers celtics game", "LAL v BOS")]
    [InlineData("last game between the lakers and the celtics", "LAL v BOS")]
    [InlineData("when did the lakers and celtics last meet", "LAL v BOS")]
    [InlineData("who won the last lakers celtics game", "LAL v BOS")]
    [InlineData("when did the lakers last play the celtics", "LAL v BOS")]
    [InlineData("lakers last game", "LAL")]
    [InlineData("last lakers win", "LAL won")]
    [InlineData("last game lebron beat the celtics", "LeBron James v BOS won")]
    [InlineData("lebron last game", "LeBron James")]
    [InlineData("last game lebron scored 50", "LeBron James")]
    public void TheLastGame_IsNewestFirst_OverAllSeasons(string text, string expected)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        var q = p.Query;
        Assert.Equal(expected, Sides(q));
        Assert.Equal((q.Players.Count == 0, StatShow.Games, "DATE", true, "All seasons"), (q.Teams, q.Show, q.Sort, q.Descending, q.Period.Label));
    }

    [Theory]
    [InlineData("lakers celtics", "LAL v BOS", "This season", "PTS")]
    [InlineData("lakers celtics this season", "LAL v BOS", "This season", "PTS")]
    [InlineData("lakers celtics last 5 games", "LAL v BOS", "Last 5 games", "PTS")]
    [InlineData("lakers last 5 games", "LAL", "Last 5 games", "PTS")]
    [InlineData("lakers beat celtics last season", "LAL v BOS won", "Last season", "PTS")]
    [InlineData("first time the lakers beat the celtics", "LAL v BOS won", "All seasons", "DATE")]
    [InlineData("last game lakers beat celtics by 20", "LAL v BOS won", "All seasons", "DATE")]
    public void TwoTeamsSideBySide_AreOneAgainstTheOther(string text, string expected, string period, string sort)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.True(p.Query.Teams);
        Assert.Equal((expected, period, sort), (Sides(p.Query), p.Query.Period.Label, p.Query.Sort));
    }

    private static string Sides(StatQuery q)
    {
        static string Short(NamedId t) => t.Id switch { StatSearchDb.Lal => "LAL", StatSearchDb.Bos => "BOS", _ => t.Name };
        return string.Join(", ", q.Players.Select(x => x.Name).Concat(q.Team is { } t ? [Short(t)] : [])) + (q.Opponent is { } o ? " v " + Short(o) : "")
            + (q.Won switch { true => " won", false => " lost", _ => "" });
    }

    [Theory]
    [InlineData("players averaging 25 5 and 5", "At least 25 points & At least 5 rebounds & At least 5 assists")]
    [InlineData("players averaging 20/10", "At least 20 points & At least 10 rebounds")]
    [InlineData("averaging 20 points and 10 assists", "At least 20 points & At least 10 assists")]
    [InlineData("who dropped 40 in a loss", "At least 40 points")]
    [InlineData("games where a player had 50", "At least 50 points")]
    [InlineData("50 piece", "At least 50 points")]
    [InlineData("lebron 61", "At least 61 points")]
    [InlineData("20 points on 80% shooting", "At least 20 points & At least 80% field goal shooting")]
    [InlineData("didn't miss a free throw with 10 attempts", "At least 100% free throw shooting & At least 10 free throw attempts")]
    [InlineData("50/40/90 seasons", "At least 50% field goal shooting & At least 40% three-point shooting & At least 90% free throw shooting")]
    [InlineData("5x5 games", "At least 5 points & At least 5 rebounds & At least 5 assists & At least 5 steals & At least 5 blocks")]
    [InlineData("points 30 rebounds 10", "At least 30 points & At least 10 rebounds")]
    [InlineData("double digit assists", "At least 10 assists")]
    [InlineData("players rated over 9 last night", "Over 9 performance score")]
    [InlineData("games decided by 3 or less", "At most 3 plus-minus")]
    [InlineData("most asists with 30 ponts", "At least 30 points")] // typing slips
    public void EverydayLimits_AreUnderstood(string text, string expected)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal(expected, Limits(p.Query));
    }

    [Theory]
    [InlineData("best player lately", "Last 2 weeks")]
    [InlineData("60 point games this decade", "The 2020s")]
    [InlineData("scoring leaders 2016", "2015-16")]
    [InlineData("40 point games on christmas", "25 December 2025")]
    [InlineData("50/40/90 seasons", "All seasons")]
    public void EverydayPeriods_AreUnderstood(string text, string label) => Assert.Equal(label, Parse(text).Query.Period.Label);

    [Theory]
    [InlineData("leborn 30 points", "LeBron James")]
    [InlineData("jokich rebouns", "Nikola Joki\u0107")]
    public void NamesWithATypingSlip_AreFound(string text, string name)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal(name, Assert.Single(p.Query.Players).Name);
    }

    [Theory]
    [InlineData("starters with 20 points", "starters")]
    [InlineData("canadian players with 20 points", "canadian")]
    public void WhatCannotBeDone_IsSaid(string text, string unread) => Assert.Equal([unread], Parse(text).Unread);

    /// <summary>Obvious typing slips, short words and somebody's name among them, read as what was meant.</summary>
    [Theory]
    [InlineData("most 60 point or higher games all ime", "most 60 point games all time")] // Ime Udoka is a player
    [InlineData("most 50 point gmaes all tiem", "most 50 point games all time")]
    [InlineData("most 40 point games alltime", "most 40 point games all time")]
    [InlineData("triple doubles ths week", "triple doubles this week")]
    [InlineData("most asists lst season", "most assists last season")]
    [InlineData("lebron 30points gams", "lebron 30 points games")]
    [InlineData("most stels in a game", "most steals in a game")]
    [InlineData("lastnight top scorers", "last night top scorers")]
    [InlineData("lakers gams at hme", "lakers games at home")]
    [InlineData("step curry most threes in a game", "steph curry most threes in a game")]
    [InlineData("50 point games in te playoffs", "50 point games in the playoffs")]
    [InlineData("players with 20 points and higher", "players with at least 20 points")]
    [InlineData("30 points or less with 10 assists", "at most 30 points with 10 assists")]
    public void TypingSlips_ReadAsWhatWasMeant(string typed, string meant)
    {
        var (a, b) = (Parse(typed), Parse(meant));
        Assert.Empty(a.Unread);
        Assert.False(a.Puzzling);
        Assert.Equal((b.Query.Show, b.Query.Sort, b.Query.Period, Limits(b.Query), b.Query.Home), (a.Query.Show, a.Query.Sort, a.Query.Period, Limits(a.Query), a.Query.Home));
        Assert.Equal(b.Query.Players.Select(p => p.Name), a.Query.Players.Select(p => p.Name));
    }

    [Theory]
    [InlineData("hall of fame players with 40 points", "fame")] // not "game"
    [InlineData("a nice hope with 20 points", "nice, hope")]
    public void RealWords_AreNotTakenForSlips(string text, string unread) => Assert.Equal(unread, string.Join(", ", Parse(text).Unread));

    /// <summary>Questions people really typed or would, each once misread.</summary>
    [Theory]
    [InlineData("players with over 2000 threes", StatShow.Totals, "FG3M", "Over 2000 threes made", "All seasons")]
    [InlineData("who has scored over 30000 points", StatShow.Totals, "PTS", "Over 30000 points", "All seasons")]
    [InlineData("20/10 guys this season", StatShow.Averages, "PTS", "At least 20 points & At least 10 rebounds", "This season")]
    [InlineData("20 20 games", StatShow.Games, "PTS", "At least 20 points & At least 20 rebounds", "This season")]
    [InlineData("35+ 10+ 10+", StatShow.Games, "PTS", "At least 35 points & At least 10 rebounds & At least 10 assists", "This season")]
    [InlineData("best three point percentage last season min 5 attempts", StatShow.Averages, "3P%", "At least 5 three-point attempts", "Last season")]
    [InlineData("players shooting 40% from 3 and 90% from the line", StatShow.Averages, "3P%", "At least 40% three-point shooting & At least 90% free throw shooting", "This season")]
    [InlineData("top 10 in assists last season", StatShow.Totals, "AST", "", "Last season")]
    [InlineData("30 point seasons", StatShow.Averages, "PTS", "At least 30 points", "All seasons")]
    [InlineData("biggest win this season", StatShow.Games, "PLUS_MINUS", "", "This season")]
    [InlineData("best road record", StatShow.Counts, "GAMES", "", "This season")]
    [InlineData("teams with the best record", StatShow.Counts, "GAMES", "", "This season")]
    [InlineData("who fouls out the most", StatShow.Counts, "GAMES", "At least 6 fouls", "This season")]
    [InlineData("who played the most games all time", StatShow.Totals, "GAMES", "", "All seasons")]
    [InlineData("most points without making a three", StatShow.Games, "PTS", "No threes made", "This season")]
    [InlineData("who gets to the line the most", StatShow.Totals, "FTA", "", "This season")]
    [InlineData("rookie of the year race", StatShow.Averages, "SCORE", "", "This season")]
    [InlineData("most points in a playoff game", StatShow.Games, "PTS", "", "All seasons")]
    [InlineData("lebron swatting everything, 7 or more", StatShow.Games, "BLK", "At least 7 blocks", "This season")]
    [InlineData("last time lebron scored under 10", StatShow.Games, "DATE", "Under 10 points", "All seasons")]
    [InlineData("last triple double by lebron", StatShow.Games, "DATE", "Triple-double", "All seasons")]
    [InlineData("lebron last 5 games", StatShow.Games, "PTS", "", "Last 5 games")]
    [InlineData("shaq vs lebron", StatShow.Averages, "PTS", "", "All seasons")]
    [InlineData("games on christmas", StatShow.Games, "SCORE", "", "25 December 2025")]
    [InlineData("who keeps coughing up the rock", StatShow.Totals, "TOV", "", "This season")]
    [InlineData("30 points yesterday or today", StatShow.Games, "PTS", "At least 30 points", "Last 1 day")]
    public void RealQuestions_AreUnderstood(string text, StatShow show, string sort, string limits, string period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.True(p.Meaningful && !p.Puzzling);
        Assert.Equal((show, sort, limits, period), (p.Query.Show, p.Query.Sort, Limits(p.Query), p.Query.Period.Label));
    }

    [Theory]
    [InlineData("centers with the most assists", "C", null, null)]
    [InlineData("point guards averaging 8 assists", "G", null, null)]
    [InlineData("power forwards with 20 rebounds", "F", null, null)]
    [InlineData("in the 2016 finals", null, 4, "2015-16")]
    [InlineData("lebron finals averages", null, 4, "All seasons")]
    [InlineData("western conference finals 40 point games", null, 3, "All seasons")]
    [InlineData("first round 50 point games", null, 1, "All seasons")]
    public void PositionsAndPlayoffRounds(string text, string? position, int? round, string? period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((position, round), (p.Query.Position, p.Query.Round));
        if (period is not null) Assert.Equal(period, p.Query.Period.Label);
        Assert.Equal(round is null, p.Query.SeasonType != "Playoffs");
    }

    [Theory]
    [InlineData("best nba seasons in the 2010s", StatShow.Averages, "SCORE", "The 2010s")]
    [InlineData("best single season", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("best nba season by lebron", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("lebron's worst season", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("best scoring season ever", StatShow.Averages, "PTS", "All seasons")]
    [InlineData("best 3 seasons by curry", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("best rookie seasons", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("seasons averaging 30 points", StatShow.Averages, "PTS", "All seasons")]
    [InlineData("how many seasons did lebron average 27 points", StatShow.Averages, "PTS", "All seasons")]
    [InlineData("curry season averages", StatShow.Averages, "DATE", "All seasons")]
    [InlineData("best playoff runs", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("best finals averages", StatShow.Averages, "SCORE", "All seasons")]
    [InlineData("most points in a season", StatShow.Totals, "PTS", "All seasons")]
    [InlineData("most triple doubles in a season", StatShow.Counts, "GAMES", "All seasons")]
    [InlineData("lakers best season", StatShow.Averages, "PLUS_MINUS", "All seasons")]
    [InlineData("best defensive season by a team", StatShow.Averages, "OPP_PTS", "All seasons")]
    [InlineData("most wins in a season", StatShow.Counts, "GAMES", "All seasons")]
    [InlineData("seasons with 70 wins", StatShow.Counts, "GAMES", "All seasons")]
    public void QuestionsAboutSeasons_ListSeasons(string text, StatShow show, string sort, string period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((show, sort, period, true), (p.Query.Show, p.Query.Sort, p.Query.Period.Label, p.Query.BySeason));
    }

    [Theory]
    [InlineData("curry 2016 season", "2015-16")]
    [InlineData("lebron this season", "This season")]
    [InlineData("lebron 2012", "2011-12")]
    [InlineData("lebron career stats", "All seasons")]
    [InlineData("lebron rookie season", "All seasons")]
    public void APlayerAndASeason_GivesTheAverages(string text, string period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((StatShow.Averages, period, false), (p.Query.Show, p.Query.Period.Label, p.Query.BySeason));
    }

    [Theory]
    [InlineData("2016 and 2022 curry seasons", "2015-16 and 2021-22")]
    [InlineData("curry 2016 and 2022", "2015-16 and 2021-22")]
    [InlineData("curry 2016 vs 2022", "2015-16 and 2021-22")]
    [InlineData("curry 2016 vs curry 2022", "2015-16 and 2021-22")]
    [InlineData("curry 2016/2022 seasons", "2015-16 and 2021-22")]
    [InlineData("curry 2015-16 and 2021-22 seasons", "2015-16 and 2021-22")]
    [InlineData("compare curry 2016, 2017 and 2022", "2015-16, 2016-17 and 2021-22")]
    [InlineData("curry 2015 to 2018 seasons", "2014-15 to 2017-18")]
    [InlineData("curry seasons from 2015 to 2018", "2014-15 to 2017-18")]
    [InlineData("2015-2018 curry seasons", "2014-15 to 2017-18")]
    public void SeveralSeasons_AreListedOneByOne_InOrder(string text, string period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal(("Stephen Curry", period, StatShow.Averages, true, "DATE", false),
            (Assert.Single(p.Query.Players).Name, p.Query.Period.Label, p.Query.Show, p.Query.BySeason, p.Query.Sort, p.Query.Descending));
    }

    [Theory]
    [InlineData("curry 2015/2016", "2015-16")]
    [InlineData("curry 2015-16", "2015-16")]
    [InlineData("30 points between 2016 and 2018", "2016 to 2018")]
    [InlineData("lebron 2012 finals vs 2016 finals", "2011-12 and 2015-16")]
    public void OtherYears(string text, string period) => Assert.Equal(period, Parse(text).Query.Period.Label);

    [Theory]
    [InlineData("best games this season")]
    [InlineData("best game of the season")]
    [InlineData("players with over 40 points this season")]
    [InlineData("lebron games this season")]
    [InlineData("season high points for lebron")]
    public void GamesOfASeason_StayGames(string text) => Assert.Equal(StatShow.Games, Parse(text).Query.Show);

    [Theory]
    [InlineData("lebron game 6 against boston 2012", 6, null, null, "2011-12")]
    [InlineData("best game 7 performances", 7, null, null, "All seasons")]
    [InlineData("most points in a game seven", 7, null, null, "All seasons")]
    [InlineData("40 point game 7s", 7, null, null, "All seasons")]
    [InlineData("curry game 6 2016 wcf", 6, 3, "West", "2015-16")]
    [InlineData("game 1 of the 2018 finals", 1, 4, null, "2017-18")]
    [InlineData("eastern conference finals 2012", null, 3, "East", "2011-12")]
    [InlineData("lebron in the finals", null, 4, null, "All seasons")]
    [InlineData("last finals", null, 4, null, "Last season")]
    public void WhichPlayoffGame(string text, int? game, int? round, string? side, string period)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((game, round, side, period, "Playoffs"), (p.Query.SeriesGame, p.Query.Round, p.Query.Side, p.Query.Period.Label, p.Query.SeasonType));
        Assert.Equal(StatShow.Games, p.Query.Show);
    }

    [Theory]
    [InlineData("20 points in 5 games")]
    [InlineData("players averaging 25 points per game 5 rebounds per game")]
    [InlineData("lebron last 5 games")]
    [InlineData("players with at least 5 games of 30 points")]
    public void OrdinaryNumbersOfGames_AreNotAPlayoffGame(string text) => Assert.Null(Parse(text).Query.SeriesGame);

    [Fact]
    public void StakesSeriesFaceOffsAndTheCup()
    {
        Assert.Equal(StatStakes.Elimination, Parse("lebron facing elimination").Query.Stakes);
        Assert.Equal(StatStakes.Closeout, Parse("best closeout games").Query.Stakes);
        Assert.Equal((StatStakes.Closeout, true), (Parse("series clinching games by curry").Query.Stakes!.Value, Parse("series clinching games by curry").Query.Won!.Value));
        Assert.Equal((true, false, StatShow.Averages), (Parse("best series by lebron").Query.BySeries, Parse("best series by lebron").Query.BySeason, Parse("best series by lebron").Query.Show));
        Assert.Equal((true, StatShow.Totals), (Parse("most points in a playoff series").Query.BySeries, Parse("most points in a playoff series").Query.Show));
        Assert.True(Parse("lebron vs curry").Query.FaceOff);
        Assert.Equal(("NBA Cup", 4), (Parse("nba cup final").Query.SeasonType, Parse("nba cup final").Query.Round!.Value));
        Assert.Equal((true, true), (Parse("who won the 2016 finals").Query.Teams, Parse("who won the 2016 finals").Query.Won!.Value));
        Assert.Contains("not months", Parse("best month by lebron").Missing[0]);
    }

    [Theory]
    [InlineData("players with more assists than points", "More assists than points")]
    [InlineData("fewer points than rebounds and 10 assists", "Fewer points than rebounds & At least 10 assists")]
    public void OneStatAgainstAnother(string text, string limits)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal(limits, Limits(p.Query));
    }

    [Theory]
    [InlineData("players over 35 averaging 20", "age 35", "age")]
    [InlineData("tallest players with 20 points", "tallest", "height")]
    [InlineData("30 points off the bench", "bench", "started")]
    [InlineData("most points in the clutch", "clutch", "last minutes")]
    [InlineData("most points in an overtime game", "overtime", "games that went to it")]
    [InlineData("best performance score in a quarter", "performance score", "whole games")]
    [InlineData("best defensive players", "defensive", "defence")]
    public void WhatPivotHasNoDataFor_SaysWhy(string text, string unread, string why)
    {
        var p = Parse(text);
        Assert.Equal([unread], p.Unread);
        Assert.Contains(why, Assert.Single(p.Missing));
        Assert.False(p.Puzzling); // so the AI isn't asked for the impossible
    }

    [Fact]
    public void ATeamThePlayerWasNeverOn_IsTheOpponent()
    {
        var q = Parse("lebron torching the celtics with 30 points").Query;
        Assert.Equal((null, StatSearchDb.Bos), (q.Team?.Id, q.Opponent?.Id));
        Assert.Equal(StatSearchDb.Lal, Parse("lebron lakers games with 30 points").Query.Team?.Id);
    }

    [Theory]
    [InlineData("10 rebounds on the glass last week")]
    [InlineData("no turnovers with the ball this season")]
    public void EverydayWords_AreNotPlayers(string text) => Assert.Empty(Parse(text).Query.Players);

    [Fact]
    public void ASurnameThatIsAlsoAWord_StillFindsThePlayer() => Assert.Equal("LaMelo Ball", Assert.Single(Parse("ball 30 points").Query.Players).Name);

    [Theory]
    [InlineData("30+ point games", "At least 30 points")]
    [InlineData("who had 30 points and 10 assists last night", "At least 30 points & At least 10 assists")]
    [InlineData("more than 5 threes", "Over 5 threes made")]
    [InlineData("at least five three-pointers", "At least 5 threes made")]
    [InlineData("five 3 pointers and 20 points", "At least 5 threes made & At least 20 points")]
    [InlineData("53 points", "At least 53 points")]
    [InlineData("points over 30 rebounds over 10", "Over 30 points & Over 10 rebounds")]
    [InlineData("rebounds above 15, steals of at least 3", "Over 15 rebounds & At least 3 steals")]
    [InlineData("between 20 and 30 points", "At least 20 points & At most 30 points")]
    [InlineData("20-30 points", "At least 20 points & At most 30 points")]
    [InlineData("30 or more points with no turnovers", "No turnovers & At least 30 points")]
    [InlineData("20 points without a turnover", "No turnovers & At least 20 points")]
    [InlineData("10 rebounds or fewer", "At most 10 rebounds")]
    [InlineData("shooting over 50% from three with 20 points", "Over 50% three-point shooting & At least 20 points")]
    [InlineData("shot better than 60% from the field and scored 25", "Over 60% field goal shooting & At least 25 points")]
    [InlineData("scored 40", "At least 40 points")]
    [InlineData("scoring over 40", "Over 40 points")]
    [InlineData("over .700 true shooting and 20 points", "Over 70% true shooting & At least 20 points")]
    [InlineData("ts% over 65 percent and 25 pts", "Over 65% true shooting & At least 25 points")]
    [InlineData("triple-doubles", "Triple-double")]
    [InlineData("double doubles with 5 blocks", "Double-double & At least 5 blocks")]
    [InlineData("25-10-10 games", "At least 25 points & At least 10 rebounds & At least 10 assists")]
    [InlineData("less than 10 shots and more than 20 points", "Under 10 field goal attempts & Over 20 points")]
    [InlineData("35 points under 25 minutes", "Under 25 minutes & At least 35 points")]
    [InlineData("over 50% from three with 5 attempts", "Over 50% three-point shooting & At least 5 three-point attempts")]
    [InlineData("under 60% free throw shooting with 10 attempts", "Under 60% free throw shooting & At least 10 free throw attempts")]
    [InlineData("at most 3 fouls and 30 minutes", "At most 3 fouls & At least 30 minutes")]
    public void Limits_ReadManyWordings(string text, string expected) => Assert.Equal(expected, Limits(Parse(text).Query));

    [Theory]
    [InlineData("30 points today", "Today")]
    [InlineData("30 points last night", "Yesterday")]
    [InlineData("30 points this week", "This week")]
    [InlineData("30 points last week", "Last week")]
    [InlineData("30 points last month", "Last month")]
    [InlineData("30 points in the past 7 days", "Last 7 days")]
    [InlineData("30 points in the last two weeks", "Last 2 weeks")]
    [InlineData("30 points in november", "November 2026")]
    [InlineData("30 points in january 2024", "January 2024")]
    [InlineData("30 points on dec 10", "10 December 2026")]
    [InlineData("30 points on 25 december", "25 December 2025")]
    [InlineData("30 points", "This season")]
    [InlineData("30 points this season", "This season")]
    [InlineData("30 points last season", "Last season")]
    [InlineData("30 points in 2023-24", "2023-24")]
    [InlineData("30 points in the 2024 playoffs", "2023-24")]
    [InlineData("30 points in the playoffs", "Last season")]
    [InlineData("30 points since 2020", "Since 2020")]
    [InlineData("30 points in the 2010s", "The 2010s")]
    [InlineData("30 points all time", "All seasons")]
    [InlineData("averaging 30 points in the last 3 seasons", "Last 3 seasons")]
    [InlineData("averaging 30 points in the last 10 games", "Last 10 games")]
    public void Periods(string text, string label)
    {
        var p = Parse(text);
        Assert.Equal(label, p.Query.Period.Label);
        Assert.Empty(p.Unread);
        Assert.Contains(p.Query.Conditions, c => c.Stat == "PTS");
    }

    [Theory]
    [InlineData("players averaging over 25 points", StatShow.Averages, "PTS", true)]
    [InlineData("top 10 scorers this season", StatShow.Averages, "PTS", true)]
    [InlineData("leading rebounders", StatShow.Averages, "REB", true)]
    [InlineData("who has the most steals this season", StatShow.Totals, "STL", true)]
    [InlineData("most points in a game this season", StatShow.Games, "PTS", true)]
    [InlineData("highest scoring games this month", StatShow.Games, "PTS", true)]
    [InlineData("best three point shooters", StatShow.Averages, "3P%", true)]
    [InlineData("worst free throw percentage", StatShow.Averages, "FT%", false)]
    [InlineData("most 30 point games this season", StatShow.Counts, "GAMES", true)]
    [InlineData("who has the most triple doubles", StatShow.Counts, "GAMES", true)]
    [InlineData("players with at least 5 games of 30 points", StatShow.Counts, "GAMES", true)]
    [InlineData("over 2000 points in a season", StatShow.Totals, "PTS", true)]
    [InlineData("most points in a season", StatShow.Totals, "PTS", true)]
    [InlineData("players averaging over 30", StatShow.Averages, "PTS", true)]
    [InlineData("worst shooting games with at least 20 shots", StatShow.Games, "FG%", false)]
    [InlineData("teams that allowed the fewest points", StatShow.Averages, "OPP_PTS", false)]
    [InlineData("30 ppg", StatShow.Averages, "PTS", true)]
    [InlineData("averaging a triple double", StatShow.Averages, "PTS", true)]
    [InlineData("20 points sorted by true shooting", StatShow.Games, "TS%", true)]
    public void ShowAndSort(string text, StatShow show, string sort, bool descending)
    {
        var q = Parse(text).Query;
        Assert.Equal((show, sort, descending), (q.Show, q.Sort, q.Descending));
        Assert.Empty(Parse(text).Unread);
    }

    [Fact]
    public void TopNumber_LimitsTheList()
    {
        Assert.Equal(10, Parse("top 10 scorers this season").Query.Limit);
        Assert.Equal(StatQuery.DefaultLimit, Parse("30 point games").Query.Limit);
    }

    [Theory]
    [InlineData("LeBron 30 point games", "LeBron James")]
    [InlineData("how many triple doubles does Jokic have this season", "Nikola Jokić")]
    [InlineData("Jokić's games with 10 assists", "Nikola Jokić")]
    [InlineData("curry games with 5 threes", "Stephen Curry")]
    [InlineData("seth curry games with 1 three pointer", "Seth Curry")]
    [InlineData("shaquille o'neal 30 points", "Shaquille O'Neal")]
    [InlineData("shaq 30 points", "Shaquille O'Neal")]
    [InlineData("jaren jackson 20 points", "Jaren Jackson Jr.")]
    public void Players_AreFound(string text, string name)
    {
        var p = Parse(text);
        Assert.Equal(name, Assert.Single(p.Query.Players).Name);
        Assert.Empty(p.Unread);
    }

    [Fact]
    public void ARetiredPlayer_SearchesAllSeasons_ACurrentOneThisSeason()
    {
        Assert.Equal(StatPeriod.AllTime, Parse("shaq 30 point games").Query.Period);
        Assert.Equal("This season", Parse("lebron 30 point games").Query.Period.Label);
    }

    [Fact]
    public void Teams_AndSides()
    {
        var q = Parse("Lakers players with 20 points against the Celtics at home").Query;
        Assert.Equal((false, StatSearchDb.Lal, StatSearchDb.Bos, true), (q.Teams, q.Team!.Id, q.Opponent!.Id, q.Home));
        Assert.Equal(StatSearchDb.Phi, Parse("30 points vs the 76ers").Query.Opponent!.Id);
        Assert.Equal(StatSearchDb.Por, Parse("30 points against the blazers in a loss").Query.Opponent!.Id);
        Assert.False(Parse("30 points against the blazers in a loss").Query.Won);
        Assert.Equal(StatSearchDb.Bos, Parse("30 points for BOS").Query.Team!.Id);
        Assert.Null(Parse("who was over 30 points").Query.Team); // "was" is not Washington
    }

    [Theory]
    [InlineData("teams that scored over 130 points", "Over 130 points")]
    [InlineData("teams that allowed under 90 points this month", "Under 90 points allowed")]
    [InlineData("teams that held opponents to under 90 points", "Under 90 points allowed")]
    [InlineData("teams that won by 30 or more", "At least 30 plus-minus")]
    [InlineData("lakers losses by more than 20", "Under \u221220 plus-minus")]
    [InlineData("teams with 20 threes", "At least 20 threes made")]
    public void TeamQuestions(string text, string limits)
    {
        var p = Parse(text);
        Assert.True(p.Query.Teams);
        Assert.Equal((StatShow.Games, limits), (p.Query.Show, Limits(p.Query)));
        Assert.Empty(p.Unread);
    }

    [Fact]
    public void MostWins_CountsTeamWins()
    {
        var q = Parse("teams with the most wins this month").Query;
        Assert.Equal((true, StatShow.Counts, true), (q.Teams, q.Show, q.Won));
    }

    [Theory]
    [InlineData("left handed centers with 30 points", "left handed")]
    [InlineData("30 points or 10 assists", "or")]
    [InlineData("what is the weather", "weather")]
    public void WordsItCannotRead_AreReported(string text, string unread) => Assert.Equal(unread, string.Join(' ', Parse(text).Unread));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ABC} <gt> ~ %%% ((")]
    [InlineData("what is the weather")]
    [InlineData("'; DROP TABLE games; --")]
    public void Nonsense_IsNotMeaningful_AndNeverThrows(string text) => Assert.False(Parse(text).Meaningful);

    [Fact]
    public void LongText_IsCut() => Assert.NotNull(Parse(new string('9', 5000) + " points"));

    [Fact]
    public void APercentageAlone_GetsAVisibleMinimum()
    {
        Assert.Contains(new StatCondition("FGA", StatOp.AtLeast, 10, Implied: true), Parse("over 70% true shooting").Query.Conditions);
        Assert.DoesNotContain(Parse("over 70% true shooting and 20 points").Query.Conditions, c => c.Implied);
    }
}
