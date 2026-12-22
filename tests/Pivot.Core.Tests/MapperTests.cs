using Pivot.Core.Nba;

namespace Pivot.Core.Tests;

public class MapperTests
{
    private static StatsTable Load(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
        return NbaStatsClient.Parse("test", "application/json", File.ReadAllText(path)).Single();
    }

    private static StatsTable Table(string[] headers, params object?[][] rows)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { resultSets = new[] { new { name = "T", headers, rowSet = rows } } });
        return NbaStatsClient.Parse("test", "application/json", json).Single();
    }

    [Fact]
    public void Team_log_makes_one_game_per_GAME_ID()
    {
        var (games, lines, teams) = Mappers.FromTeamGameLog(Load("leaguegamelog_team.json"), "2025-26", "Regular Season");

        Assert.Equal(2, games.Count);
        var g = games.Single(x => x.GameId == "0022500001");
        Assert.Equal(1610612760, g.HomeTeamId); // OKC
        Assert.Equal(1610612742, g.AwayTeamId); // DAL
        Assert.Equal(120, g.HomePts);
        Assert.Equal(108, g.AwayPts);
        Assert.Equal(new DateOnly(2025, 10, 21), g.Date);
        Assert.Equal("2025-26", g.Season);
        Assert.Equal("Regular Season", g.SeasonType);

        Assert.Equal(4, lines.Count);
        var okc = lines.Single(l => l.GameId == "0022500001" && l.TeamId == 1610612760);
        Assert.True(okc.IsHome);
        Assert.True(okc.Won);
        Assert.Equal(120, okc.Pts);
        Assert.Equal(12, okc.PlusMinus);
        var dal = lines.Single(l => l.GameId == "0022500001" && l.TeamId == 1610612742);
        Assert.False(dal.IsHome);
        Assert.False(dal.Won);
        Assert.Equal(-12, dal.PlusMinus);

        Assert.Equal(4, teams.Count);
        var t = teams.Single(x => x.TeamId == 1610612760);
        Assert.Equal(("2025-26", "", "Oklahoma City Thunder", "OKC"), (t.Season, t.City, t.Name, t.Abbreviation));
    }

    [Fact]
    public void Team_log_skips_games_with_only_one_row()
    {
        var headers = new[] { "TEAM_ID", "TEAM_ABBREVIATION", "TEAM_NAME", "GAME_ID", "GAME_DATE", "MATCHUP", "WL" };
        var t = Table(headers, new object?[] { 1, "AAA", "A", "0022500009", "2025-10-21T00:00:00", "AAA vs. BBB", "W" });
        var (games, lines, teams) = Mappers.FromTeamGameLog(t, "2025-26", "Regular Season");
        Assert.Empty(games);
        Assert.Empty(lines);
        Assert.Empty(teams);
    }

    [Theory]
    [InlineData(1, 1, 2, 120, 109)]
    [InlineData(2, 2, 1, 109, 120)]
    [InlineData(null, 2, 1, 109, 120)] // unknown: kept, second row at home
    public void Team_log_keeps_neutral_court_games_where_both_rows_are_away(int? known, int home, int away, int homePts, int awayPts)
    {
        var headers = new[] { "TEAM_ID", "TEAM_ABBREVIATION", "TEAM_NAME", "GAME_ID", "GAME_DATE", "MATCHUP", "WL", "PTS",
            "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "PLUS_MINUS" };
        object?[] stats = Enumerable.Repeat<object?>(1, 15).ToArray();
        var t = Table(headers,
            [1, "AAA", "A", "0062500001", "2025-12-16T00:00:00", "AAA @ BBB", "W", 120, .. stats],
            [2, "BBB", "B", "0062500001", "2025-12-16T00:00:00", "BBB @ AAA", "L", 109, .. stats]);
        Assert.Equal(["0062500001"], Mappers.NeutralGames(t));

        var homes = known is { } id ? new Dictionary<string, int> { ["0062500001"] = id } : null;
        var (games, lines, _) = Mappers.FromTeamGameLog(t, "2025-26", "NBA Cup", homes);

        var g = Assert.Single(games);
        Assert.Equal((home, away, homePts, awayPts), (g.HomeTeamId, g.AwayTeamId, g.HomePts, g.AwayPts));
        Assert.Equal(home, Assert.Single(lines, l => l.IsHome).TeamId);
    }

    [Fact]
    public void Logs_leave_out_games_still_being_played()
    {
        var headers = new[] { "TEAM_ID", "TEAM_ABBREVIATION", "TEAM_NAME", "GAME_ID", "GAME_DATE", "MATCHUP", "WL", "PTS" };
        var teams = Table(headers,
            [1, "AAA", "A", "0022600415", "2026-12-21T00:00:00", "AAA vs. BBB", null, 11],
            [2, "BBB", "B", "0022600415", "2026-12-21T00:00:00", "BBB @ AAA", null, 8]);
        var (games, lines, _) = Mappers.FromTeamGameLog(teams, "2026-27", "Regular Season");
        Assert.Empty(games);
        Assert.Empty(lines);

        var players = Table(["PLAYER_ID", "TEAM_ID", "GAME_ID", "WL"], new object?[] { 7, 1, "0022600415", null });
        Assert.Empty(Mappers.FromPlayerGameLog(players, "2025-26"));
    }

    [Fact]
    public void Player_log_maps_stats()
    {
        var lines = Mappers.FromPlayerGameLog(Load("leaguegamelog_player.json"), "2025-26");
        Assert.Equal(4, lines.Count);
        var l = lines[0];
        Assert.Equal("0022500001", l.GameId);
        Assert.Equal(1628983, l.PlayerId);
        Assert.Equal(1610612760, l.TeamId);
        Assert.Equal(34.0, l.Min);
        Assert.Equal(32, l.Pts);
        Assert.Equal(8, l.Reb);
        Assert.Equal(7, l.Ast);
        Assert.Equal(4, l.Fg3m);
        Assert.Equal(15, l.PlusMinus);
    }

    [Fact]
    public void Player_log_parses_minutes_in_every_shape()
    {
        var lines = Mappers.FromPlayerGameLog(Load("leaguegamelog_player.json"), "2025-26");
        Assert.Equal(34.0, lines[0].Min);
        Assert.Equal(31.0 + 24.0 / 60, lines[1].Min!.Value, 6); // "31:24"
        Assert.Equal(0.0, lines[2].Min);                  // null
        Assert.Equal(12.5, lines[3].Min);
    }

    [Fact]
    public void Common_all_players_maps_and_skips_players_without_years()
    {
        var players = Mappers.FromCommonAllPlayers(Load("commonallplayers.json"));
        Assert.Equal(3, players.Count);
        var p = players[0];
        Assert.Equal(2544, p.PlayerId);
        Assert.Equal("LeBron James", p.Name);
        Assert.Equal(2003, p.FromYear);
        Assert.Equal(2025, p.ToYear);
    }

    [Fact]
    public void Standings_maps_record_and_rank()
    {
        var rows = Mappers.FromStandings(Load("leaguestandingsv3.json"), "2025-26");
        Assert.Equal(4, rows.Count);
        var r = rows[0];
        Assert.Equal("2025-26", r.Season);
        Assert.Equal(1610612760, r.TeamId);
        Assert.Equal("West", r.Conference);
        Assert.Equal(1, r.ConfRank);
        Assert.Equal(64, r.Wins);
        Assert.Equal(18, r.Losses);
        Assert.Equal(0.78, r.WinPct);
        Assert.Equal(0.0, r.GamesBack); // null for the leader
        Assert.Equal("34-7", r.Home);
        Assert.Equal("30-11", r.Road);
        Assert.Equal("8-2", r.Last10);
        Assert.Equal("W 5", r.Streak);
        Assert.Equal(14.0, rows[1].GamesBack);
        Assert.Equal("L 2", rows[1].Streak); // trimmed
        Assert.Equal("", rows[3].Streak);    // null
    }

    [Fact]
    public void Empty_result_returns_empty_lists()
    {
        var t = Load("empty_resultset.json");
        var (games, lines, teams) = Mappers.FromTeamGameLog(t, "2025-26", "Playoffs");
        Assert.Empty(games);
        Assert.Empty(lines);
        Assert.Empty(teams);
        Assert.Empty(Mappers.FromPlayerGameLog(t, "2025-26"));
        Assert.Empty(Mappers.FromCommonAllPlayers(t));
        Assert.Empty(Mappers.FromStandings(t, "2025-26"));
    }

    private static readonly string[] BioHeaders = ["PERSON_ID", "BIRTHDATE", "SCHOOL", "COUNTRY", "HEIGHT", "WEIGHT", "POSITION", "DRAFT_YEAR", "DRAFT_ROUND", "DRAFT_NUMBER"];

    [Fact]
    public void Common_player_info_maps_the_fixture()
    {
        var at = new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
        var bio = Mappers.FromCommonPlayerInfo(Load("commonplayerinfo.json"), at)!;
        Assert.Equal(2544, bio.PlayerId);
        Assert.Equal(new DateOnly(1984, 12, 30), bio.BirthDate);
        Assert.Equal("Forward", bio.Position);
        Assert.Equal("6-9", bio.Height);
        Assert.Equal("250", bio.Weight);
        Assert.Equal("St. Vincent-St. Mary HS (OH)", bio.College);
        Assert.Equal("USA", bio.Country);
        Assert.Equal(2003, bio.DraftYear);
        Assert.Equal(1, bio.DraftRound);
        Assert.Equal(1, bio.DraftNumber);
        Assert.Equal(at, bio.FetchedAt);
    }

    [Fact]
    public void Bad_birthdate_becomes_null()
    {
        foreach (var bad in new object?[] { "not a date", "", null })
        {
            var t = Table(BioHeaders, [1, bad, "X", "USA", "6-0", "200", "Guard", "2010", "1", "5"]);
            var bio = Mappers.FromCommonPlayerInfo(t, DateTimeOffset.UnixEpoch)!;
            Assert.Null(bio.BirthDate);
            Assert.Equal("Guard", bio.Position);
        }
    }

    [Fact]
    public void Undrafted_is_null()
    {
        var t = Table(BioHeaders, [1, "1990-01-01T00:00:00", "", "USA", null, "", "Guard", "Undrafted", "Undrafted", "Undrafted"]);
        var bio = Mappers.FromCommonPlayerInfo(t, DateTimeOffset.UnixEpoch)!;
        Assert.Null(bio.DraftYear);
        Assert.Null(bio.DraftRound);
        Assert.Null(bio.DraftNumber);
        Assert.Equal("", bio.Height);
        Assert.Equal("", bio.Weight);
    }

    [Fact]
    public void Common_player_info_with_no_rows_is_null() =>
        Assert.Null(Mappers.FromCommonPlayerInfo(Load("empty_resultset.json"), DateTimeOffset.UnixEpoch));
}
