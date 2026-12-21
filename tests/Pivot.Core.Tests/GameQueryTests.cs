using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class GameQueryTests
{
    private const int Sea = 1610612760, Lal = 1610612747;

    private static PivotDb Seed()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Sea, "2007-08", "Seattle", "SuperSonics", "SEA"),
            new TeamSeason(Lal, "2007-08", "Los Angeles", "Lakers", "LAL"),
        });
        db.UpsertPlayers(new[] { new Player(1, "Kevin Durant", 2007, 2025), new Player(2, "Kobe Bryant", 1996, 2016) });
        db.UpsertGames(new[]
        {
            new Game("G1", "2007-08", "Regular Season", new DateOnly(2008, 1, 5), Sea, Lal, 100, 98),
            new Game("G2", "2007-08", "Regular Season", new DateOnly(2008, 1, 5), Lal, Sea, null, null),
            new Game("G3", "2007-08", "Regular Season", new DateOnly(2008, 1, 9), Lal, Sea, 90, 80),
            new Game("G4", "2007-08", "Regular Season", new DateOnly(2008, 1, 12), 777, 888, 90, 80),
        });
        db.UpsertTeamGameLines(new[] { Team("G1", Sea, true), Team("G1", Lal, false) });
        db.UpsertPlayerGameLines(new[]
        {
            Pl("G1", 2, Lal, 40), Pl("G1", 1, Sea, 30), Pl("G1", 3, Sea, 35), Pl("G1", 4, Sea, 30), Pl("G1", 5, Lal, 10),
        });
        return db;
    }

    private static TeamGameLine Team(string g, int t, bool home) =>
        new(g, t, home, home, 100, 40, 10, 30, 20, 7, 5, 12, 18, 38, 80, 10, 25, 14, 20, 0);

    private static PlayerGameLine Pl(string g, int p, int t, double min) =>
        new(g, p, t, min, 20, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 0);

    [Fact]
    public void Get_game_uses_season_team_names()
    {
        using var db = Seed();
        var g = db.GetGame("G1")!;
        Assert.Equal("SEA", g.HomeAbbr);
        Assert.Equal("SuperSonics", g.HomeName);
        Assert.Equal("LAL", g.AwayAbbr);
        Assert.Equal(100, g.HomePts);
        Assert.Equal(new DateOnly(2008, 1, 5), g.Date);
        var missing = db.GetGame("G4")!;
        Assert.Equal("777", missing.HomeAbbr);
        Assert.Equal("888", missing.AwayName);
        Assert.Null(db.GetGame("G2")!.HomePts);
    }

    [Fact]
    public void Games_on_date_and_adjacent_dates_skip_empty_days()
    {
        using var db = Seed();
        Assert.Equal(new[] { "G1", "G2" }, db.GetGamesOn(new DateOnly(2008, 1, 5)).Select(g => g.GameId));
        Assert.Empty(db.GetGamesOn(new DateOnly(2008, 1, 6)));
        Assert.Equal(new DateOnly(2008, 1, 9), db.LatestGameDateOnOrBefore(new DateOnly(2008, 1, 11)));
        Assert.Equal(new DateOnly(2008, 1, 9), db.LatestGameDateOnOrBefore(new DateOnly(2008, 1, 9)));
        Assert.Null(db.LatestGameDateOnOrBefore(new DateOnly(2008, 1, 1)));
        Assert.Equal(new DateOnly(2008, 1, 9), db.AdjacentGameDate(new DateOnly(2008, 1, 5), 1));
        Assert.Equal(new DateOnly(2008, 1, 5), db.AdjacentGameDate(new DateOnly(2008, 1, 9), -1));
        Assert.Equal(new DateOnly(2008, 1, 5), db.AdjacentGameDate(new DateOnly(2008, 1, 7), -1));
        Assert.Null(db.AdjacentGameDate(new DateOnly(2008, 1, 12), 1));
        Assert.Null(db.AdjacentGameDate(new DateOnly(2008, 1, 5), -1));
    }

    [Fact]
    public void Unknown_game_is_null()
    {
        using var db = Seed();
        Assert.Null(db.GetGame("nope"));
        Assert.Empty(db.GetBoxScore("nope"));
        Assert.Null(db.GetTeamLine("nope", Sea));
        Assert.Empty(db.GetStarters("nope"));
        Assert.Null(db.GetFlowJson("nope"));
    }

    [Fact]
    public void Box_score_names_fall_back_to_id()
    {
        using var db = Seed();
        var box = db.GetBoxScore("G1");
        Assert.Equal(5, box.Count);
        // team_id ASC (Lakers 1610612747 first), then minutes desc.
        Assert.Equal(new[] { 2, 5, 3, 1, 4 }, box.Select(b => b.Line.PlayerId));
        Assert.Equal(new[] { "Kobe Bryant", "5", "3", "Kevin Durant", "4" }, box.Select(b => b.Name));
        Assert.Equal(Sea, db.GetTeamLine("G1", Sea)!.TeamId);
        Assert.True(db.GetTeamLine("G1", Sea)!.IsHome);
    }

    [Fact]
    public void Starters_replace_and_mark_fetched()
    {
        using var db = Seed();
        Assert.Equal(new GameDetailsState(false, false, false), db.GetDetailsState("G1"));
        var at = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        db.SaveStarters("G1", new[] { new StarterInfo(1, Sea, true, "F"), new StarterInfo(2, Lal, false, "") }, at);
        Assert.Equal(2, db.GetStarters("G1").Count);
        Assert.True(db.GetDetailsState("G1").StartersCached);
        db.SaveStarters("G1", new[] { new StarterInfo(1, Sea, true, "G") }, at);
        var s = Assert.Single(db.GetStarters("G1"));
        Assert.Equal("G", s.Position);
        Assert.True(s.Starter);
    }

    [Fact]
    public void Flow_round_trips_and_unavailable_flag()
    {
        using var db = Seed();
        var at = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        db.SaveStarters("G1", new[] { new StarterInfo(1, Sea, true, "F") }, at);
        db.SaveFlowJson("G1", "{\"a\":1}", at);
        Assert.Equal("{\"a\":1}", db.GetFlowJson("G1"));
        var st = db.GetDetailsState("G1");
        Assert.True(st.FlowCached);
        Assert.True(st.StartersCached);
        Assert.False(st.FlowUnavailable);
        db.SaveFlowJson("G1", "{\"a\":2}", at);
        Assert.Equal("{\"a\":2}", db.GetFlowJson("G1"));

        db.MarkFlowUnavailable("G2", at);
        var u = db.GetDetailsState("G2");
        Assert.True(u.FlowUnavailable);
        Assert.False(u.FlowCached);
        Assert.False(u.StartersCached);
        db.SaveStarters("G2", new[] { new StarterInfo(1, Sea, true, "F") }, at);
        Assert.True(db.GetDetailsState("G2").FlowUnavailable);
    }

    [Fact]
    public void Unscored_team_games_between_dates_in_order()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        var d = new DateOnly(2025, 2, 10);
        db.UpsertGames(new[]
        {
            new Game("DONE", "2024-25", "Regular Season", d, Sea, Lal, 100, 90),
            new Game("OUT", "2024-25", "Regular Season", d.AddDays(5), Sea, Lal, null, null),
            new Game("NOTIME", "2024-25", "Regular Season", d, Lal, Sea, null, null),
            new Game("OTHER", "2024-25", "Regular Season", d, 777, 888, null, null),
        });
        db.UpsertSchedule(new[]
        {
            new ScheduledGame("LATE", "2024-25", "Regular Season", d, Sea, Lal, new DateTimeOffset(2025, 2, 10, 23, 0, 0, TimeSpan.Zero), GameStatus.Scheduled),
            new ScheduledGame("EARLY", "2024-25", "Regular Season", d, Sea, Lal, new DateTimeOffset(2025, 2, 10, 18, 0, 0, TimeSpan.Zero), GameStatus.Scheduled),
            new ScheduledGame("NEXTDAY", "2024-25", "Regular Season", d.AddDays(1), Sea, Lal, null, GameStatus.Scheduled),
        });

        var got = db.GetUnscoredTeamGames(Sea, d, d.AddDays(2)).Select(g => g.GameId).ToArray();
        Assert.Equal(new[] { "EARLY", "LATE", "NOTIME", "NEXTDAY" }, got);
    }

    [Fact]
    public void Latest_finished_team_game()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertGames(new[]
        {
            new Game("OLD", "2023-24", "Regular Season", new DateOnly(2024, 4, 1), Sea, Lal, 100, 90),
            new Game("NEW", "2024-25", "Regular Season", new DateOnly(2025, 1, 5), Lal, Sea, 100, 90),
            new Game("SCHED", "2024-25", "Regular Season", new DateOnly(2025, 3, 5), Lal, Sea, null, null),
        });

        Assert.Equal("NEW", db.LatestFinishedTeamGame(Sea, new DateOnly(2025, 6, 1))!.GameId);
        Assert.Equal("OLD", db.LatestFinishedTeamGame(Sea, new DateOnly(2025, 1, 4))!.GameId);
        Assert.Null(db.LatestFinishedTeamGame(999, new DateOnly(2025, 6, 1)));
    }
}
