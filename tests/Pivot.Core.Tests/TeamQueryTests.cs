using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class TeamQueryTests
{
    private const int Sea = 1610612760, Lal = 1610612747;
    private const string Reg = "Regular Season";

    private static PivotDb Seed()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Sea, "2007-08", "Seattle", "SuperSonics", "SEA"),
            new TeamSeason(Lal, "2007-08", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertPlayers(new[] { new Player(1, "Kevin Durant", 2007, 2025), new Player(9, "Traded Guy", 2000, 2010) });
        db.UpsertGames(new[]
        {
            new Game("G1", "2007-08", Reg, new DateOnly(2008, 1, 5), Sea, Lal, 100, 98),
            new Game("G2", "2007-08", Reg, new DateOnly(2008, 1, 7), Lal, Sea, null, null),
            new Game("G3", "2007-08", Reg, new DateOnly(2008, 1, 9), Lal, Sea, 90, 80),
            new Game("G4", "2007-08", "Playoffs", new DateOnly(2008, 4, 20), Sea, Lal, 95, 90),
            new Game("G5", "2007-08", Reg, new DateOnly(2008, 1, 12), Sea, 888, 90, 80),
        });
        db.UpsertTeamGameLines(new[]
        {
            Team("G1", Sea, true, 100), Team("G1", Lal, false, 98), Team("G3", Lal, true, 90), Team("G3", Sea, false, 80),
        });
        db.UpsertPlayerGameLines(new[]
        {
            Pl("G1", 1, Sea, 30), Pl("G1", 3, Sea, 35), Pl("G1", 4, Sea, 30), Pl("G1", 9, Sea, 20), Pl("G1", 5, Lal, 10),
            Pl("G3", 9, Lal, 25), Pl("G3", 1, Sea, 40),
            Pl("G2", 1, Sea, 99), Pl("G4", 1, Sea, 99),
        });
        return db;
    }

    private static TeamGameLine Team(string g, int t, bool home, int pts) =>
        new(g, t, home, home, pts, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0);

    private static PlayerGameLine Pl(string g, int p, int t, double min) =>
        new(g, p, t, min, 20, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 4);

    [Fact]
    public void Team_games_include_opponent_and_both_lines()
    {
        using var db = Seed();
        var rows = db.GetTeamGames(Sea, "2007-08");
        Assert.Equal(new[] { "G1", "G3", "G5", "G4" }, rows.Select(r => r.GameId)); // G2 has no score yet
        var g1 = rows[0];
        Assert.True(g1.IsHome);
        Assert.Equal(Lal, g1.OppTeamId);
        Assert.Equal("LAL", g1.OppAbbr);
        Assert.Equal(100, g1.Pts);
        Assert.Equal(98, g1.OppPts);
        Assert.Equal(Sea, g1.Line!.TeamId);
        Assert.Equal(100, g1.Line.Pts);
        Assert.Equal(98, g1.OppLine!.Pts);
        Assert.Equal(new DateOnly(2008, 1, 5), g1.Date);
        Assert.Equal("Playoffs", rows[3].SeasonType);
        Assert.False(rows[1].IsHome);
        Assert.Equal("888", rows[2].OppAbbr);
        Assert.Empty(db.GetTeamGames(Sea, "2001-02"));

        var all = db.GetSeasonTeamGames("2007-08", Reg);
        Assert.Equal(6, all.Count); // 3 played regular games x 2 sides
        Assert.Equal(2, all.Count(r => r.GameId == "G1"));
        Assert.Contains(all, r => r.GameId == "G1" && r.IsHome && r.Pts == 100);
        Assert.Contains(all, r => r.GameId == "G1" && !r.IsHome && r.Pts == 98 && r.OppAbbr == "SEA");
        Assert.DoesNotContain(all, r => r.GameId == "G4");
    }

    [Fact]
    public void Team_minutes_sum_players_with_a_240_floor()
    {
        using var db = Seed();
        // G3: Sea 40 + 60 = 100 (incomplete lines) → floored to 240. G1: Lal 10 + 255 = 265 (overtime) → kept.
        db.UpsertPlayerGameLines(new[] { Pl("G3", 3, Sea, 60), Pl("G1", 6, Lal, 255) });
        var rows = db.GetTeamGames(Sea, "2007-08");
        Assert.Equal(240, rows.Single(r => r.GameId == "G1").TeamMinutes); // 30+35+30+20 = 115
        Assert.Equal(240, rows.Single(r => r.GameId == "G3").TeamMinutes); // only Sea's players counted: 100
        Assert.Equal(240, rows.Single(r => r.GameId == "G5").TeamMinutes); // no lines
        var lal = db.GetSeasonTeamGames("2007-08", Reg).Single(r => r.GameId == "G1" && !r.IsHome);
        Assert.Equal(265, lal.TeamMinutes);
        var lalG3 = db.GetSeasonTeamGames("2007-08", Reg).Single(r => r.GameId == "G3" && r.IsHome);
        Assert.Equal(240, lalG3.TeamMinutes); // 25
    }

    [Fact]
    public void Roster_counts_only_games_for_this_team()
    {
        using var db = Seed();
        var sea = db.GetRoster(Sea, "2007-08");
        var seaTraded = sea.Single(p => p.PlayerId == 9);
        Assert.Equal(1, seaTraded.Games);
        Assert.Equal(20, seaTraded.Min);
        Assert.Equal(20, seaTraded.Pts);
        Assert.Equal("Traded Guy", seaTraded.Name);
        var lalTraded = db.GetRoster(Lal, "2007-08").Single(p => p.PlayerId == 9);
        Assert.Equal(1, lalTraded.Games);
        Assert.Equal(25, lalTraded.Min);
        Assert.Equal(4, lalTraded.PlusMinus);
        // ordered by minutes desc; unknown names fall back to the id
        Assert.Equal(new[] { 1, 3, 4, 9 }, sea.Select(p => p.PlayerId));
        Assert.Equal("3", sea.Single(p => p.PlayerId == 3).Name);
        Assert.Equal(70, sea.Single(p => p.PlayerId == 1).Min);
        Assert.Equal(40, sea.Single(p => p.PlayerId == 1).Pts);
    }

    [Fact]
    public void Roster_has_positions_once_stored_and_a_later_player_sync_keeps_them()
    {
        using var db = Seed();
        Assert.Equal("", db.GetRoster(Sea, "2007-08").Single(p => p.PlayerId == 9).Position);
        db.SetPlayerPositions([(9, "G-F"), (424242, "C")]); // the second isn't stored, and stays out
        db.UpsertPlayers([new Player(9, "Traded Guy", 2000, 2010)]);
        var roster = db.GetRoster(Sea, "2007-08");
        Assert.Equal("G", roster.Single(p => p.PlayerId == 9).Position); // the first, until the main one is worked out
        db.SetMainPositions([(9, "F")]);
        Assert.Equal(("F", "F"), (db.GetRoster(Sea, "2007-08").Single(p => p.PlayerId == 9).Position, db.GetMainPosition(9)));
        Assert.Equal("", db.GetMainPosition(424242));
        Assert.Equal("", roster.Single(p => p.PlayerId == 3).Position); // no players row at all
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM players WHERE player_id = 424242"));
    }

    [Theory]
    [InlineData("G", "Guard")]
    [InlineData("F-C", "Forward-Center")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("X", "X")]
    public void Positions_are_spelled_out(string? stored, string shown) => Assert.Equal(shown, Pivot.Core.Players.Positions.Name(stored));

    [Fact]
    public void Roster_skips_playoffs_and_not_final()
    {
        using var db = Seed();
        var kd = db.GetRoster(Sea, "2007-08").Single(p => p.PlayerId == 1);
        Assert.Equal(2, kd.Games); // G1 + G3; not G2 (not final) or G4 (playoffs)
        Assert.Equal(70, kd.Min);
        Assert.Empty(db.GetRoster(Sea, "2001-02"));
    }

    [Fact]
    public void Franchise_history_merges_seasons_and_splits_on_rename()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        var rows = new List<TeamSeason>();
        for (var y = 1996; y <= 2007; y++) rows.Add(new TeamSeason(Sea, $"{y}-{(y + 1) % 100:00}", "Seattle", "SuperSonics", "SEA"));
        rows.Add(new TeamSeason(Sea, "2008-09", "Oklahoma City", "Thunder", "OKC"));
        rows.Add(new TeamSeason(Sea, "2009-10", "Oklahoma City", "Thunder", "OKC"));
        rows.Add(new TeamSeason(Lal, "2009-10", "Los Angeles", "Lakers", "LAL"));
        db.UpsertTeamSeasons(rows);
        var h = db.GetFranchiseHistory(Sea);
        Assert.Equal(new[]
        {
            new FranchiseSpan("Seattle", "SuperSonics", "SEA", "1996-97", "2007-08"),
            new FranchiseSpan("Oklahoma City", "Thunder", "OKC", "2008-09", "2009-10"),
        }, h);
        Assert.Single(db.GetFranchiseHistory(Lal));
        Assert.Empty(db.GetFranchiseHistory(42));
    }

    [Fact]
    public void Team_seasons_newest_first_and_teams_in_season()
    {
        using var db = Seed();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Sea, "2008-09", "Oklahoma City", "Thunder", "OKC"),
            new TeamSeason(Lal, "2008-09", "Los Angeles", "Lakers", "LAL"),
            new TeamSeason(555, "2007-08", "Zed", "NoGames", "ZED"),
        });
        db.UpsertGames(new[] { new Game("G9", "2008-09", Reg, new DateOnly(2008, 11, 1), Lal, Sea, 1, 2) });
        Assert.Equal(new[] { "2008-09", "2007-08" }, db.GetTeamSeasons(Sea));
        Assert.Empty(db.GetTeamSeasons(555));

        var teams = db.GetTeamsInSeason("2007-08");
        Assert.Equal(new[] { Lal, Sea }, teams.Select(t => t.TeamId)); // Los Angeles before Seattle; 555 has no games
        Assert.Equal("SuperSonics", teams[1].Name);
        Assert.Equal("Thunder", db.GetTeamsInSeason("2008-09").Single(t => t.TeamId == Sea).Name);
    }

    [Fact]
    public void Flow_jsons_batch_returns_only_cached()
    {
        using var db = Seed();
        Assert.Empty(db.GetFlowJsons(Array.Empty<string>()));
        db.SaveFlowJson("G1", "{\"a\":1}", DateTimeOffset.UtcNow);
        db.SaveFlowJson("G3", "{\"b\":2}", DateTimeOffset.UtcNow);
        var got = db.GetFlowJsons(new[] { "G1", "G2", "G3" });
        Assert.Equal(2, got.Count);
        Assert.Equal("{\"a\":1}", got["G1"]);
        Assert.False(got.ContainsKey("G2"));

        var many = Enumerable.Range(0, 1200).Select(i => $"X{i}").Append("G3").ToList();
        for (var i = 0; i < 1200; i += 400) db.SaveFlowJson($"X{i}", "{}", DateTimeOffset.UtcNow);
        Assert.Equal(4, db.GetFlowJsons(many).Count); // X0, X400, X800 (second chunk) + G3
    }

    // G2 (2007-08) has no score; S1 and S2 come from the league schedule; 2008-09 has nothing played.
    private static PivotDb SeedWithSchedule()
    {
        var db = Seed();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Sea, "2008-09", "Oklahoma City", "Thunder", "OKC"),
            new TeamSeason(Lal, "2008-09", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertSchedule(new[]
        {
            new ScheduledGame("S1", "2007-08", Reg, new DateOnly(2008, 2, 1), Sea, Lal, null, 1),
            new ScheduledGame("S2", "2008-09", Reg, new DateOnly(2008, 11, 1), Lal, Sea, null, 1),
        });
        return db;
    }

    [Fact]
    public void Team_games_leave_out_unplayed_games()
    {
        // Team record, trend, splits, schedule tab, team compare and head-to-head all read these.
        using var db = SeedWithSchedule();
        Assert.DoesNotContain(db.GetTeamGames(Sea, "2007-08"), r => r.GameId is "S1" or "G2");
        Assert.DoesNotContain(db.GetSeasonTeamGames("2007-08", Reg), r => r.GameId is "S1" or "G2");
        Assert.Empty(db.GetTeamGames(Sea, "2008-09"));
        Assert.Empty(db.GetSeasonTeamGames("2008-09", Reg));
    }

    [Fact]
    public void Team_seasons_leave_out_a_season_with_only_a_schedule()
    {
        using var db = SeedWithSchedule();
        Assert.Equal(new[] { "2007-08" }, db.GetTeamSeasons(Sea));
    }

    [Fact]
    public void Teams_in_season_leave_out_a_season_with_only_a_schedule()
    {
        using var db = SeedWithSchedule();
        Assert.Empty(db.GetTeamsInSeason("2008-09"));
        Assert.Equal(new[] { Lal, Sea }, db.GetTeamsInSeason("2007-08").Select(t => t.TeamId));
    }

    [Fact]
    public void Latest_season_with_games_ignores_a_season_with_only_a_schedule()
    {
        using var db = SeedWithSchedule();
        Assert.Equal("2007-08", db.LatestSeasonWithGames());
    }

    [Fact]
    public void Roster_and_league_averages_already_ignore_unplayed_games()
    {
        using var db = Seed();
        var roster = db.GetRoster(Sea, "2007-08");
        var averages = db.GetLeagueAverages();
        using var withSchedule = SeedWithSchedule();
        Assert.Equal(roster, withSchedule.GetRoster(Sea, "2007-08"));
        Assert.Equal(averages.Ts("2007-08", Reg), withSchedule.GetLeagueAverages().Ts("2007-08", Reg));
    }

    [Fact]
    public void Last_results_are_regular_season_only_and_oldest_first()
    {
        using var db = Seed();
        db.UpsertGames(new[]
        {
            new Game("C1", "2007-08", SeasonTypes.Cup, new DateOnly(2008, 1, 20), Sea, Lal, 70, 99),
            new Game("X1", "2006-07", Reg, new DateOnly(2007, 1, 20), Sea, Lal, 70, 99),
        });
        // G1 won, G3 lost, G5 won. G2 has no score, G4 is a playoff game, C1 the Cup final, X1 another season.
        var results = db.GetLastResults("2007-08", 10);
        Assert.Equal(new[] { true, false, true }, results[Sea]);
        Assert.Equal(new[] { false, true }, results[Lal]);
        Assert.Equal(new[] { false, true }, db.GetLastResults("2007-08", 2)[Sea]); // the newest two, still oldest first
        Assert.Empty(db.GetLastResults("1999-00", 10));
    }
}
