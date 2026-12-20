using Pivot.Core.Data;

namespace Pivot.Core.Tests;

public class PlayerQueryTests
{
    private const int T1 = 1610612747, T2 = 1610612744, T3 = 1610612760;
    private const int Lebron = 2544, Harden = 201935, Traded = 900001, Other = 900002;

    private static PivotDb Seed()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertPlayers(new[]
        {
            new Player(Lebron, "LeBron James", 2003, 2025),
            new Player(Harden, "James Harden", 2009, 2025),
            new Player(Traded, "Tim Traded", 2015, 2025),
            new Player(Other, "Olive Other", 2020, 2025),
            new Player(900003, "Jamal Old", 1990, 2001),
            new Player(900004, "100%_Real", 2000, 2010),
            new Player(1629029, "Luka Dončić", 2018, 2025),
            new Player(203999, "Nikola Jokić", 2015, 2025),
        });
        db.UpsertGames(new[]
        {
            new Game("G1", "2024-25", "Regular Season", new DateOnly(2024, 10, 22), T1, T2, 110, 100),
            new Game("G2", "2024-25", "Regular Season", new DateOnly(2025, 1, 10), T2, T1, 105, 99),
            new Game("G3", "2024-25", "Regular Season", new DateOnly(2025, 2, 20), T3, T1, 90, 95),
            new Game("G4", "2025-26", "Playoffs", new DateOnly(2026, 4, 20), T1, T3, 101, 98),
        });
        // fga/fta/tov are distinct per team line so joins can be checked.
        db.UpsertTeamGameLines(new[]
        {
            Team("G1", T1, true, true, 80, 20, 10), Team("G1", T2, false, false, 70, 15, 11),
            Team("G2", T2, true, true, 82, 21, 12), Team("G2", T1, false, false, 85, 22, 13),
            Team("G3", T3, true, false, 75, 16, 14), Team("G3", T1, false, true, 88, 23, 9),
            Team("G4", T1, true, true, 90, 24, 8), Team("G4", T3, false, false, 77, 17, 15),
        });
        db.UpsertPlayerGameLines(new[]
        {
            Pl("G1", Lebron, T1, 30), Pl("G1", Harden, T1, 20), Pl("G1", Traded, T2, 25), Pl("G1", Other, T2, 10),
            Pl("G2", Lebron, T1, 32), Pl("G2", Harden, T1, 22), Pl("G2", Traded, T2, 26),
            Pl("G3", Lebron, T1, 33), Pl("G3", Traded, T3, 27),
            Pl("G4", Lebron, T1, 35), Pl("G4", Traded, T3, 28),
        });
        return db;
    }

    private static TeamGameLine Team(string g, int t, bool home, bool won, int fga, int fta, int tov) =>
        new(g, t, home, won, 100, 40, 10, 30, 20, 7, 5, tov, 18, 38, fga, 10, 25, 14, fta, 0);

    private static PlayerGameLine Pl(string g, int p, int t, double min) =>
        new(g, p, t, min, 20, 5, 1, 4, 5, 1, 1, 2, 2, 8, 16, 2, 6, 2, 3, 0);

    [Fact]
    public void Search_prefix_matches_first_then_recent()
    {
        using var db = Seed();
        var names = db.SearchPlayers("jam", 10).Select(p => p.Name).ToList();
        Assert.Equal(new[] { "James Harden", "Jamal Old", "LeBron James" }, names);
        Assert.Empty(db.SearchPlayers("   ", 10));
        Assert.Empty(db.SearchPlayers("", 10));
        Assert.Single(db.SearchPlayers("jam", 1));
    }

    [Fact]
    public void Search_treats_wildcards_literally()
    {
        using var db = Seed();
        Assert.Single(db.SearchPlayers("%", 10));
        Assert.Equal("100%_Real", Assert.Single(db.SearchPlayers("100%_", 10)).Name);
        Assert.Empty(db.SearchPlayers("j_m", 10));
    }

    [Fact]
    public void Search_ignores_accents_and_case_on_both_sides()
    {
        using var db = Seed();
        Assert.Equal("Luka Dončić", Assert.Single(db.SearchPlayers("doncic", 10)).Name);
        Assert.Equal("Nikola Jokić", Assert.Single(db.SearchPlayers("jokic", 10)).Name);
        Assert.Equal("Nikola Jokić", Assert.Single(db.SearchPlayers("JOKIĆ", 10)).Name);
        Assert.Equal("Luka Dončić", Assert.Single(db.SearchPlayers("Dončić", 10)).Name);
        Assert.Equal("Luka Dončić", Assert.Single(db.SearchPlayers("ČIĆ", 10)).Name);
    }

    [Fact]
    public void Accent_insensitive_search_keeps_prefix_first()
    {
        using var db = Seed();
        db.UpsertPlayers(new[] { new Player(900010, "Dejan Nikolić", 2000, 2026) });
        // "Nikolić" matches later in the name and played more recently, but the prefix match comes first.
        Assert.Equal(new[] { "Nikola Jokić", "Dejan Nikolić" }, db.SearchPlayers("nikol", 10).Select(p => p.Name));
    }

    [Fact]
    public void Get_player_returns_row_or_null()
    {
        using var db = Seed();
        Assert.Equal("LeBron James", db.GetPlayer(Lebron)!.Name);
        Assert.Null(db.GetPlayer(12345));
    }

    [Fact]
    public void Player_games_carry_opponent_home_and_result()
    {
        using var db = Seed();
        var rows = db.GetPlayerGames(Lebron);
        Assert.Equal(new[] { "G1", "G2", "G3", "G4" }, rows.Select(r => r.Line.GameId));
        var g2 = rows[1]; // T1 away at T2, lost
        Assert.False(g2.IsHome);
        Assert.False(g2.Won);
        Assert.Equal(T2, g2.OpponentTeamId);
        Assert.Equal(new DateOnly(2025, 1, 10), g2.Date);
        Assert.Equal("2024-25", g2.Season);
        var g1 = rows[0];
        Assert.True(g1.IsHome);
        Assert.True(g1.Won);
        Assert.Equal(T2, g1.OpponentTeamId);
        Assert.Equal("Playoffs", rows[3].SeasonType);
    }

    [Fact]
    public void Team_totals_and_minutes_sum_the_teams_lines()
    {
        using var db = Seed();
        var g1 = db.GetPlayerGames(Lebron)[0];
        Assert.Equal(80, g1.TeamFga);
        Assert.Equal(20, g1.TeamFta);
        Assert.Equal(10, g1.TeamTov);
        Assert.Equal(50.0, g1.TeamMin); // Lebron 30 + Harden 20
        var other = db.GetPlayerGames(Other).Single();
        Assert.Equal(35.0, other.TeamMin); // Traded 25 + Other 10
        Assert.Equal(70, other.TeamFga);
    }

    [Fact]
    public void Traded_player_has_both_teams_in_one_season()
    {
        using var db = Seed();
        var rows = db.GetPlayerGames(Traded);
        Assert.Equal(4, rows.Count);
        var s = rows.Where(r => r.Season == "2024-25").ToList();
        Assert.Equal(new[] { T2, T2, T3 }, s.Select(r => r.Line.TeamId));
        // Opponent and team totals follow each game's own team.
        Assert.Equal(T1, s[2].OpponentTeamId);
        Assert.Equal(75, s[2].TeamFga);
        Assert.Equal(27.0, s[2].TeamMin);
        Assert.Equal(T1, s[0].OpponentTeamId);
    }

    [Fact]
    public void Games_with_all_returns_only_shared_games()
    {
        using var db = Seed();
        var rows = db.GetGamesWithAll(new[] { Harden, Traded });
        Assert.Equal(new[] { "G1", "G1", "G2", "G2" }, rows.Select(r => r.Line.GameId));
        Assert.Equal(new[] { Harden, Traded, Harden, Traded }, rows.Select(r => r.Line.PlayerId));
        Assert.Equal(new[] { "G1" }, db.GetGamesWithAll(new[] { Harden, Traded, Other }).Select(r => r.Line.GameId).Distinct());
        Assert.Empty(db.GetGamesWithAll(new[] { Harden, Traded, Other, 123 }));
    }

    [Fact]
    public void Games_with_all_handles_empty_single_and_duplicate_ids()
    {
        using var db = Seed();
        Assert.Empty(db.GetGamesWithAll(Array.Empty<int>()));
        Assert.Equal(2, db.GetGamesWithAll(new[] { Harden }).Count);
        Assert.Equal(2, db.GetGamesWithAll(new[] { Harden, Harden }).Count);
    }

    [Fact]
    public void League_averages_true_shooting_by_season_and_type()
    {
        using var db = Seed();
        // A 2024-25 playoff game must not mix into the regular season; a season without attempts is left out.
        db.UpsertGames(new[]
        {
            new Game("G5", "2024-25", "Playoffs", new DateOnly(2025, 4, 25), T1, T2, 100, 100),
            new Game("G6", "2023-24", "Regular Season", new DateOnly(2024, 1, 5), T1, T2, 0, 0),
        });
        db.UpsertTeamGameLines(new[]
        {
            Team("G5", T1, true, true, 60, 10, 10), Team("G5", T2, false, false, 64, 30, 10),
            Team("G6", T1, true, true, 0, 0, 10), Team("G6", T2, false, false, 0, 0, 10),
        });

        var league = db.GetLeagueAverages();
        // Every team line has 100 points. 2024-25 regular season: G1–G3, fga 480, fta 117.
        Assert.Equal(600 / (2 * (480 + 0.44 * 117)), league.Ts("2024-25", "Regular Season")!.Value, 12);
        Assert.Equal(200 / (2 * (124 + 0.44 * 40)), league.Ts("2024-25", "Playoffs")!.Value, 12);
        Assert.Equal(200 / (2 * (167 + 0.44 * 41)), league.Ts("2025-26", "Playoffs")!.Value, 12);
        Assert.Null(league.Ts("2023-24", "Regular Season"));
        Assert.Equal(3, league.TsPct.Count);
    }
}
