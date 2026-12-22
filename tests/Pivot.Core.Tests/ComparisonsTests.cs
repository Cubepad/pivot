using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Tests;

public class ComparisonsTests
{
    private const string Reg = "Regular Season";

    private static PlayerGameRow Row(int pid, int team, string gameId, string date, int pts, double min = 30,
        string season = "2024-25", string type = Reg, int tov = 1, int ast = 0, int pf = 0)
    {
        var line = new PlayerGameLine(gameId, pid, team, min, pts, 0, 0, 0, ast, 0, 0, tov, pf, 0, 10, 0, 0, 0, 0, 0);
        return new PlayerGameRow(line, season, type, DateOnly.Parse(date), 99, true, true, 80, 20, 12, 240);
    }

    private static ComparedPlayer P(int id, int fromYear, DateOnly? birth, params PlayerGameRow[] games)
        => new(id, $"P{id}", fromYear, games, birth);

    private static IReadOnlyList<string> Same(int players, string season = "2024-25") => Enumerable.Repeat(season, players).ToList();

    private static StatRow Find(IReadOnlyList<StatRow> rows, string key) => rows.Single(r => r.Key == key);

    [Fact]
    public void This_season_combines_teams_for_traded_player()
    {
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20), Row(1, 20, "g2", "2024-12-01", 30));
        var b = P(2, 2015, null, Row(2, 10, "g1", "2024-11-01", 10));
        var r = Comparisons.ThisSeason([a, b], Same(2), StatView.PerGame, "PTS", LeagueAverages.Empty);
        Assert.Equal(25.0, Find(r.Rows, "PTS").Values[0]);
        Assert.Equal([2, 1], r.GamesPlayed);
    }

    [Fact]
    public void This_season_uses_each_players_own_season()
    {
        var a = P(1, 1996, null,
            Row(1, 10, "a1", "2005-11-01", 30, season: "2005-06"), Row(1, 10, "a2", "2005-12-01", 40, season: "2005-06"),
            Row(1, 10, "a3", "2015-11-01", 10, season: "2015-16"));
        var b = P(2, 2009, null,
            Row(2, 20, "b1", "2005-11-01", 2, season: "2005-06"), Row(2, 20, "b2", "2015-11-01", 30, season: "2015-16"));
        var r = Comparisons.ThisSeason([a, b], ["2005-06", "2015-16"], StatView.PerGame, "PTS", LeagueAverages.Empty);
        Assert.Equal([35.0, 30.0], Find(r.Rows, "PTS").Values);
        Assert.Equal([2, 1], r.GamesPlayed);
        Assert.Equal([(1.0, 30.0), (2.0, 40.0)], r.LastTen[0].Points);
        Assert.Equal([(1.0, 30.0)], r.LastTen[1].Points);
    }

    [Fact]
    public void Row_order_is_basic_then_percentages_then_advanced()
    {
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20));
        var r = Comparisons.ThisSeason([a], Same(1), StatView.Totals, "PTS", LeagueAverages.Empty);
        var expected = StatKeys.Basic.Concat(["FG%", "3P%", "FT%"]).Concat(StatKeys.Advanced).ToList();
        Assert.Equal(expected, r.Rows.Select(x => x.Key).ToList());
    }

    [Fact]
    public void Leaders_respect_lower_is_better_and_ties()
    {
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20, tov: 2, pf: 3));
        var b = P(2, 2015, null, Row(2, 10, "g1", "2024-11-01", 20, tov: 5, pf: 3));
        var c = P(3, 2015, null, Row(3, 10, "g1", "2024-11-01", 10, tov: 2, pf: 3));
        var r = Comparisons.ThisSeason([a, b, c], Same(3), StatView.PerGame, "PTS", LeagueAverages.Empty);
        Assert.Equal([0, 1], Find(r.Rows, "PTS").LeaderIndexes);
        Assert.Equal([0, 2], Find(r.Rows, "TOV").LeaderIndexes);
        Assert.Equal([0, 1, 2], Find(r.Rows, "PF").LeaderIndexes);

        var alone = Comparisons.ThisSeason([a, P(9, 2015, null)], Same(2), StatView.PerGame, "PTS", LeagueAverages.Empty);
        Assert.Empty(Find(alone.Rows, "PTS").LeaderIndexes);
        Assert.Null(Find(alone.Rows, "PTS").Values[1]);
    }

    [Fact]
    public void Last_ten_is_chronological_and_capped()
    {
        var rows = Enumerable.Range(1, 12)
            .Select(i => Row(1, 10, $"g{i:00}", $"2024-11-{i:00}", i, type: i % 2 == 0 ? "Playoffs" : Reg))
            .Reverse().Append(Row(1, 10, "gdnp", "2024-11-20", 99, min: 0)).ToArray();
        var short1 = P(2, 2015, null, Row(2, 10, "g01", "2024-11-01", 7), Row(2, 10, "h", "2023-11-01", 50, season: "2023-24"));
        var r = Comparisons.ThisSeason([P(1, 2015, null, rows), short1], Same(2), StatView.PerGame, "PTS", LeagueAverages.Empty);
        var pts = r.LastTen[0].Points;
        Assert.Equal(10, pts.Count);
        Assert.Equal((1.0, 3.0), pts[0]);
        Assert.Equal((10.0, 12.0), pts[9]);
        Assert.Equal([(1.0, 7.0)], r.LastTen[1].Points);
    }

    [Fact]
    public void H2H_counts_games_against_former_team()
    {
        // Player 1 was on team 10 then traded to 20; player 2 is on team 10 throughout.
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20), Row(1, 20, "g2", "2024-12-01", 30));
        var b = P(2, 2015, null, Row(2, 10, "g1", "2024-11-01", 10), Row(2, 10, "g2", "2024-12-01", 14));
        var r = Comparisons.HeadToHead([a, b], StatView.PerGame, LeagueAverages.Empty);
        var g = Assert.Single(r.Games);
        Assert.Equal("g2", g.GameId);
        Assert.Equal([20, 10], g.TeamIds);
        Assert.Equal([30, 14], g.Points);
        Assert.Equal(30.0, Find(r.Rows, "PTS").Values[0]);
        Assert.Equal(14.0, Find(r.Rows, "PTS").Values[1]);
    }

    [Fact]
    public void H2H_teammates_only_is_empty()
    {
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20));
        var b = P(2, 2015, null, Row(2, 10, "g1", "2024-11-01", 10));
        var r = Comparisons.HeadToHead([a, b], StatView.PerGame, LeagueAverages.Empty);
        Assert.Empty(r.Games);
        Assert.All(r.Rows, row => Assert.All(row.Values, v => Assert.Null(v)));
    }

    [Fact]
    public void H2H_three_players_needs_all_present_and_not_all_same_team()
    {
        var a = P(1, 2015, null,
            Row(1, 10, "g1", "2024-11-01", 1), Row(1, 10, "g2", "2024-11-02", 2), Row(1, 10, "g3", "2024-11-03", 3, type: "Playoffs"));
        var b = P(2, 2015, null,
            Row(2, 20, "g1", "2024-11-01", 1), Row(2, 10, "g2", "2024-11-02", 2), Row(2, 20, "g3", "2024-11-03", 3, type: "Playoffs"));
        var c = P(3, 2015, null,
            Row(3, 10, "g1", "2024-11-01", 1), Row(3, 10, "g2", "2024-11-02", 2));
        var r = Comparisons.HeadToHead([c, b, a], StatView.Totals, LeagueAverages.Empty);
        Assert.Equal(["g1"], r.Games.Select(g => g.GameId));
        Assert.Equal([10, 20, 10], r.Games[0].TeamIds);

        var two = Comparisons.HeadToHead([a, b], StatView.Totals, LeagueAverages.Empty);
        Assert.Equal(["g1", "g3"], two.Games.Select(g => g.GameId));
        Assert.Empty(Comparisons.HeadToHead([a], StatView.Totals, LeagueAverages.Empty).Games);
    }

    [Fact]
    public void Career_axis_is_age_when_all_birthdates_known()
    {
        var a = P(1, 2015, new DateOnly(1995, 6, 1),
            Row(1, 10, "g1", "2023-11-01", 10, season: "2023-24"), Row(1, 10, "g2", "2024-11-01", 20), Row(1, 10, "g3", "2024-11-02", 30),
            Row(1, 10, "po", "2025-04-20", 99, season: "2024-25", type: "Playoffs"));
        var b = P(2, 2015, new DateOnly(1990, 1, 1), Row(2, 10, "g1", "2024-11-01", 5));
        var r = Comparisons.Career([a, b], StatView.PerGame, Reg, "PTS", LeagueAverages.Empty);
        Assert.Equal(CareerAxis.Age, r.Axis);
        Assert.Equal([(28.0, 10.0), (29.0, 25.0)], r.BySeason[0].Points);
        Assert.Equal([(35.0, 5.0)], r.BySeason[1].Points);
        Assert.Equal(20.0, Find(r.Rows, "PTS").Values[0]);
    }

    [Fact]
    public void Career_falls_back_to_season_of_career_when_a_birthdate_is_missing()
    {
        var a = P(1, 2015, new DateOnly(1995, 6, 1),
            Row(1, 10, "g1", "2022-11-01", 10, season: "2022-23"), Row(1, 10, "g2", "2024-11-01", 20));
        var b = P(2, 2015, null, Row(2, 10, "g1", "2024-11-01", 5));
        var empty = P(3, 2015, null);
        var r = Comparisons.Career([a, b, empty], StatView.PerGame, Reg, "PTS", LeagueAverages.Empty);
        Assert.Equal(CareerAxis.SeasonOfCareer, r.Axis);
        Assert.Equal([(1.0, 10.0), (2.0, 20.0)], r.BySeason[0].Points);
        Assert.Equal([(1.0, 5.0)], r.BySeason[1].Points);
        Assert.Empty(r.BySeason[2].Points);

        // A player with no games and no birth date does not force the fallback.
        var r2 = Comparisons.Career([a, empty], StatView.PerGame, Reg, "PTS", LeagueAverages.Empty);
        Assert.Equal(CareerAxis.Age, r2.Axis);
    }

    [Fact]
    public void Career_flags_players_whose_first_seasons_are_missing()
    {
        var old = P(1, 1990, null, Row(1, 10, "g1", "2024-11-01", 10)) with { Partial = true };
        var young = P(2, 1996, null, Row(2, 10, "g1", "2024-11-01", 10));
        var r = Comparisons.Career([old, young], StatView.PerGame, Reg, "PTS", LeagueAverages.Empty);
        Assert.Equal([1], r.PartialCareerPlayerIds);
    }

    [Fact]
    public void Last_ten_accepts_percentage_stat_and_skips_null_points()
    {
        var withFga = Row(1, 10, "g1", "2024-11-01", 5);
        var noFga = Row(1, 10, "g2", "2024-11-02", 5) with { Line = Row(1, 10, "g2", "2024-11-02", 5).Line with { Fga = 0 } };
        var withFga3 = Row(1, 10, "g3", "2024-11-03", 5);
        var r = Comparisons.ThisSeason([P(1, 2015, null, withFga, noFga, withFga3)], Same(1), StatView.PerGame, "FG%", LeagueAverages.Empty);
        Assert.Equal([(1.0, 0.0), (3.0, 0.0)], r.LastTen[0].Points);
    }

    [Fact]
    public void Career_age_axis_skips_season_without_age()
    {
        var a = P(1, 2015, new DateOnly(1995, 6, 1),
            Row(1, 10, "g1", "2023-11-01", 10, season: "bad"), Row(1, 10, "g2", "2024-11-01", 20));
        var r = Comparisons.Career([a], StatView.PerGame, Reg, "PTS", LeagueAverages.Empty);
        Assert.Equal(CareerAxis.Age, r.Axis);
        Assert.Equal([(29.0, 20.0)], r.BySeason[0].Points);
    }

    [Fact]
    public void Relative_true_shooting_row_uses_the_league_and_leads_high()
    {
        // Each row has 10 FGA and no FTA, so TS = pts ÷ 20.
        var a = P(1, 2015, null, Row(1, 10, "g1", "2024-11-01", 20));
        var b = P(2, 2015, null, Row(2, 20, "g1", "2024-11-01", 10));
        var league = new LeagueAverages(new Dictionary<(string, string), double> { [("2024-25", Reg)] = 0.55 });

        var row = Find(Comparisons.ThisSeason([a, b], Same(2), StatView.PerGame, "PTS", league).Rows, "rTS%");
        Assert.Equal(1.0 - 0.55, row.Values[0]!.Value, 10);
        Assert.Equal(0.5 - 0.55, row.Values[1]!.Value, 10);
        Assert.Equal([0], row.LeaderIndexes);

        var career = Find(Comparisons.Career([a, b], StatView.PerGame, Reg, "PTS", league).Rows, "rTS%");
        Assert.Equal(1.0 - 0.55, career.Values[0]!.Value, 10);
        var h2h = Find(Comparisons.HeadToHead([a, b], StatView.PerGame, league).Rows, "rTS%");
        Assert.Equal(0.5 - 0.55, h2h.Values[1]!.Value, 10);

        var unknown = Find(Comparisons.ThisSeason([a, b], Same(2), StatView.PerGame, "PTS", LeagueAverages.Empty).Rows, "rTS%");
        Assert.Equal([null, null], unknown.Values);
        Assert.Empty(unknown.LeaderIndexes);
    }
}
