using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Tests;

public class ScheduleTests
{
    private const string Season = "2026-27";

    private static JsonElement Fixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "scheduleleaguev2.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>A one-day schedule with the given game objects (JSON text).</summary>
    private static JsonElement Day(params string[] games) => Json(
        "{\"leagueSchedule\":{\"seasonYear\":\"2026-27\",\"gameDates\":[{\"gameDate\":\"12/20/2026 00:00:00\",\"games\":[" +
        string.Join(",", games) + "]}]}}");

    private static string G(string id, int status = 1, string date = "2026-12-20T00:00:00Z", string? utc = "\"2026-12-21T00:30:00Z\"",
        int home = 1610612751, int away = 1610612764, string statusText = "7:30 pm ET") =>
        $"{{\"gameId\":\"{id}\",\"gameStatus\":{status},\"gameStatusText\":\"{statusText}\",\"gameDateEst\":\"{date}\"," +
        $"\"gameDateTimeUTC\":{utc ?? "null"},\"homeTeam\":{{\"teamId\":{home},\"score\":0}},\"awayTeam\":{{\"teamId\":{away},\"score\":0}}}}";

    // ---- Mapper ----

    [Fact]
    public void Maps_real_schedule_keeping_regular_season_and_cup_final()
    {
        var games = Mappers.FromSchedule(Fixture(), Season);

        var cup = Assert.Single(games, g => g.GameId.StartsWith("006"));
        Assert.Equal((SeasonTypes.Cup, "Emirates NBA Cup", "Championship"), (cup.SeasonType, cup.Label, cup.SubLabel));
        Assert.Equal(new DateOnly(2026, 12, 11), cup.Date);
        games = games.Where(g => g != cup).ToList();

        // 4 games on 19 Dec + 10 on 20 Dec; the preseason (001) games are skipped.
        Assert.Equal(14, games.Count);
        Assert.All(games, g => Assert.StartsWith("002", g.GameId));
        Assert.All(games, g => Assert.Equal((Season, "Regular Season"), (g.Season, g.SeasonType)));
        Assert.Equal(4, games.Count(g => g.Date == new DateOnly(2026, 12, 19)));
        Assert.Equal(10, games.Count(g => g.Date == new DateOnly(2026, 12, 20)));

        var live = games.Single(g => g.GameId == "0022600400");
        Assert.Equal(2, live.Status);
        Assert.Equal((1610612751, 1610612764), (live.HomeTeamId, live.AwayTeamId)); // BKN v WAS
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 20, 0, 0, TimeSpan.Zero), live.StartUtc);

        // ATL v OKC tips off 7 pm Eastern on the 20th, which is already the 21st in UTC: the date stays the 20th.
        var late = games.Single(g => g.GameId == "0022600405");
        Assert.Equal(new DateOnly(2026, 12, 20), late.Date);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), late.StartUtc);
        Assert.Equal(1, late.Status);

        Assert.Equal(3, games.Single(g => g.GameId == "0022600396").Status);
    }

    [Fact]
    public void Playoff_games_map_to_playoffs()
    {
        var g = Assert.Single(Mappers.FromSchedule(Day(G("0042600101")), Season));
        Assert.Equal("Playoffs", g.SeasonType);
    }

    [Fact]
    public void Bad_entries_are_skipped_without_throwing()
    {
        var games = Mappers.FromSchedule(Day(
            G("0022600001"),
            G("0022600002", date: "not a date"),
            G("0022600003", home: 0),
            G("0022600004", away: 0),
            "{\"gameId\":\"0022600005\",\"gameStatus\":1}",
            "{\"gameStatus\":1,\"gameDateEst\":\"2026-12-20T00:00:00Z\"}",
            "{\"gameId\":12345}",
            "\"junk\"",
            G("0022600006", utc: "\"garbage\""),
            G("0022600007", utc: null),
            G("0032600001"),
            G("0052600001"),
            G("002", date: "2026-12-20T00:00:00Z")), Season);

        Assert.Equal(new[] { "0022600001", "0022600006", "0022600007" }, games.Select(g => g.GameId));
        Assert.Null(games[1].StartUtc);
        Assert.Null(games[2].StartUtc);
    }

    [Fact]
    public void Tbd_tip_off_has_no_start_time()
    {
        var g = Assert.Single(Mappers.FromSchedule(Day(G("0022600001", statusText: "TBD", utc: "\"2026-12-20T05:00:00Z\"")), Season));
        Assert.Null(g.StartUtc);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"leagueSchedule\":null}")]
    [InlineData("{\"leagueSchedule\":{\"gameDates\":{}}}")]
    [InlineData("{\"leagueSchedule\":{\"gameDates\":[{\"games\":null},5]}}")]
    [InlineData("[]")]
    public void Missing_or_odd_shapes_give_no_games(string json) =>
        Assert.Empty(Mappers.FromSchedule(Json(json), Season));

    [Fact]
    public void Blank_labels_map_to_null()
    {
        var g = Assert.Single(Mappers.FromSchedule(Day(G("0022600001").Replace("\"gameStatus\"", "\"gameLabel\":\"\",\"gameSubLabel\":\" \",\"gameStatus\"")), Season));
        Assert.Equal((null, null), (g.Label, g.SubLabel));
    }

    [Fact]
    public void Schedule_stores_and_updates_labels()
    {
        using var db = Db();
        db.UpsertSchedule([Sched("G1", Dec20) with { Label = "Emirates NBA Cup", SubLabel = "East Group A" }]);
        Assert.Equal(("Emirates NBA Cup", "East Group A"), (db.GetGame("G1")!.Label, db.GetGame("G1")!.SubLabel));
        db.UpsertSchedule([Sched("G1", Dec20)]);
        Assert.Null(db.GetGame("G1")!.Label);
    }

    [Fact]
    public void Arenas_are_read_stored_and_worded()
    {
        const string status = "\"gameStatus\"";
        ScheduledGame Read(string id, string arena, string city) => Assert.Single(Mappers.FromSchedule(
            Day(G(id).Replace(status, $"\"arenaName\":\"{arena}\",\"arenaCity\":\"{city}\",{status}")), Season));
        var berlin = Read("0022600001", "Uber Arena", "Berlin");
        Assert.Equal(("Uber Arena", "Berlin"), (berlin.Arena, berlin.ArenaCity));
        var unknown = Read("0022600002", "tbd", "");
        Assert.Equal((null, null), (unknown.Arena, unknown.ArenaCity));

        using var db = Db();
        db.UpsertSchedule([berlin]);
        var g = db.GetGame("0022600001")!;
        Assert.Equal("Uber Arena, Berlin", Pivot.Core.Games.ArenaText.For(g.Arena, g.ArenaCity));
        Assert.Equal("Mexico City Arena", Pivot.Core.Games.ArenaText.For("Mexico City Arena", "Mexico City"));
        Assert.Equal("", Pivot.Core.Games.ArenaText.For(null, "Boston"));
    }

    [Fact]
    public void SetScheduleDetails_labels_stored_games_and_never_adds_any()
    {
        using var db = Db();
        db.UpsertGames([new Game("G1", Season, "Regular Season", Dec20, 1, 2, 100, 90)]);
        db.SetScheduleDetails([Sched("G1", Dec20) with { Label = "Emirates NBA Cup", SubLabel = "West Semifinal", Arena = "TD Garden", ArenaCity = "Boston" }, Sched("G2", Dec20) with { Label = "X" }]);
        var g = db.GetGame("G1")!;
        Assert.Equal(("Emirates NBA Cup", "West Semifinal", 100), (g.Label, g.SubLabel, g.HomePts));
        Assert.Equal(("TD Garden", "Boston"), (g.Arena, g.ArenaCity));
        Assert.Null(db.GetGame("G2"));
    }

    [Fact]
    public void Unknown_status_is_kept_as_scheduled()
    {
        var g = Assert.Single(Mappers.FromSchedule(Day(G("0022600001", status: 9)), Season));
        Assert.Equal(1, g.Status);
    }

    // ---- Upsert ----

    private static PivotDb Db()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        return db;
    }

    private static ScheduledGame Sched(string id, DateOnly date, int status = 1, DateTimeOffset? start = null,
        int home = 1, int away = 2, string type = "Regular Season") =>
        new(id, Season, type, date, home, away, start, status);

    private static readonly DateOnly Dec20 = new(2026, 12, 20);
    private static readonly DateTimeOffset Tip = new(2026, 12, 21, 0, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Schedule_inserts_unplayed_games_with_time_and_status()
    {
        using var db = Db();
        db.UpsertSchedule(new[] { Sched("S1", Dec20, 1, Tip) });

        var g = db.GetGame("S1")!;
        Assert.Equal((Season, "Regular Season", Dec20, 1, 2), (g.Season, g.SeasonType, g.Date, g.HomeTeamId, g.AwayTeamId));
        Assert.Null(g.HomePts);
        Assert.Null(g.AwayPts);
        Assert.Equal(Tip, g.StartUtc);
        Assert.Equal(1, g.Status);
        Assert.Equal(new[] { "S1" }, db.GetGamesOn(Dec20).Select(x => x.GameId));
    }

    [Fact]
    public void Schedule_updates_time_status_and_date_of_an_unplayed_game()
    {
        using var db = Db();
        db.UpsertSchedule(new[] { Sched("S1", Dec20, 1, Tip) });
        var moved = new DateOnly(2027, 1, 5);
        db.UpsertSchedule(new[] { Sched("S1", moved, 2, Tip.AddHours(1), home: 9, away: 8, type: "Playoffs") });

        var g = db.GetGame("S1")!;
        Assert.Equal(moved, g.Date); // postponed games move
        Assert.Equal(2, g.Status);
        Assert.Equal(Tip.AddHours(1), g.StartUtc);
        Assert.Equal((1, 2, "Regular Season"), (g.HomeTeamId, g.AwayTeamId, g.SeasonType)); // never overwritten
    }

    [Fact]
    public void Schedule_never_touches_a_played_games_score_date_type_or_teams()
    {
        using var db = Db();
        db.UpsertGames(new[] { new Game("P1", Season, "Regular Season", Dec20, 1, 2, 110, 100) });
        db.UpsertSchedule(new[] { Sched("P1", new DateOnly(2026, 12, 25), 2, Tip, home: 9, away: 8, type: "Playoffs") });

        var g = db.GetGame("P1")!;
        Assert.Equal((110, 100), (g.HomePts, g.AwayPts));
        Assert.Equal(Dec20, g.Date);
        Assert.Equal((1, 2, "Regular Season"), (g.HomeTeamId, g.AwayTeamId, g.SeasonType));
        Assert.Equal(2, g.Status);
        Assert.Equal(Tip, g.StartUtc);
    }

    [Fact]
    public void Game_log_fills_scores_and_keeps_schedule_columns()
    {
        using var db = Db();
        db.UpsertSchedule(new[] { Sched("S1", Dec20, 3, Tip) });
        db.UpsertGames(new[] { new Game("S1", Season, "Regular Season", Dec20, 1, 2, 120, 118) });

        var g = db.GetGame("S1")!;
        Assert.Equal((120, 118), (g.HomePts, g.AwayPts));
        Assert.Equal(Tip, g.StartUtc);
        Assert.Equal(3, g.Status);
    }

    [Fact]
    public void Schedule_null_start_time_is_stored_as_null()
    {
        using var db = Db();
        db.UpsertSchedule(new[] { Sched("S1", Dec20, 1, null) });
        Assert.Null(db.GetGame("S1")!.StartUtc);
    }

    [Fact]
    public void Postponed_games_map_to_the_postponed_status()
    {
        var games = Mappers.FromSchedule(Day(
            G("0022600001").Replace("\"gameStatus\":1,", "\"gameStatus\":1,\"postponedStatus\":\"Y\","),
            G("0022600002").Replace("\"gameStatus\":1,", "\"gameStatus\":1,\"postponedStatus\":\"N\",")), Season);
        Assert.Equal(new[] { GameStatus.Postponed, GameStatus.Scheduled }, games.Select(g => g.Status));
        Assert.NotNull(games[0].StartUtc);
    }

    // ---- Upcoming games, stale rows and team names ----

    [Fact]
    public void Upcoming_team_games_are_unplayed_oldest_first()
    {
        using var db = Db();
        db.UpsertTeamSeasons(new[] { new TeamSeason(2, Season, "", "Two Team", "TWO"), new TeamSeason(1, Season, "", "One Team", "ONE") });
        db.UpsertGames(new[] { new Game("P1", Season, "Regular Season", new DateOnly(2026, 12, 1), 1, 2, 100, 90) });
        db.UpsertSchedule(new[]
        {
            Sched("U3", new DateOnly(2026, 12, 28), 1, Tip),
            Sched("U1", Dec20, 2, Tip),
            Sched("U2", Dec20, 1, Tip.AddHours(2), home: 2, away: 1),
            Sched("OTHER", Dec20, 1, Tip, home: 5, away: 6),
            Sched("OLD", Dec20, 1, Tip) with { Season = "2025-26" },
            Sched("P1", new DateOnly(2026, 12, 1), 3, Tip),
        });

        var upcoming = db.GetUpcomingTeamGames(1, Season);

        Assert.Equal(new[] { "U1", "U2", "U3" }, upcoming.Select(g => g.GameId));
        Assert.All(upcoming, g => Assert.Null(g.HomePts));
        Assert.Equal("TWO", upcoming[1].HomeAbbr);
        Assert.Equal(2, upcoming[0].Status);
        Assert.Equal(Tip.AddHours(2), upcoming[1].StartUtc);
        Assert.Empty(db.GetUpcomingTeamGames(1, "1999-00"));
    }

    [Fact]
    public void Stale_unscored_schedule_rows_are_removed_on_refetch()
    {
        using var db = Db();
        db.UpsertGames(new[] { new Game("PLAYED", Season, "Regular Season", Dec20, 1, 2, 100, 90) });
        db.UpsertSchedule(new[] { Sched("KEEP", Dec20), Sched("STALE", Dec20), Sched("PLAYED", Dec20, 3) });
        db.UpsertGames(new[] { new Game("LOGONLY", Season, "Regular Season", Dec20, 1, 2, null, null) }); // no status: not from the schedule
        db.UpsertSchedule(new[] { Sched("OTHERSEASON", Dec20) with { Season = "2025-26" } });
        db.SaveFlowJson("STALE", "{}", Tip);
        db.MarkFlowUnavailable("KEEP", Tip);
        db.SaveStarters("STALE", [], Tip);

        var removed = db.DeleteStaleSchedule(Season, new[] { "KEEP" });

        Assert.Equal(1, removed);
        Assert.Null(db.GetGame("STALE"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM pbp_cache WHERE game_id = 'STALE'"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM game_details WHERE game_id = 'STALE'"));
        Assert.NotNull(db.GetGame("KEEP"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM game_details WHERE game_id = 'KEEP'"));
        Assert.NotNull(db.GetGame("PLAYED")); // scored
        Assert.NotNull(db.GetGame("LOGONLY")); // no schedule status
        Assert.NotNull(db.GetGame("OTHERSEASON")); // another season
    }

    [Fact]
    public void Scheduled_team_names_come_from_the_schedule_games()
    {
        string Side(string name, int id, string city, string tri) =>
            $"{{\"teamId\":{id},\"teamName\":\"{name}\",\"teamCity\":\"{city}\",\"teamTricode\":\"{tri}\"}}";
        var games = Day(
            "{\"gameId\":\"0022600001\",\"gameStatus\":1,\"gameDateEst\":\"2026-12-20T00:00:00Z\",\"homeTeam\":" +
                Side("Heat", 1610612748, "Miami", "MIA") + ",\"awayTeam\":" + Side("Clippers", 1610612746, "LA", "LAC") + "}",
            "{\"gameId\":\"0022600002\",\"gameStatus\":1,\"gameDateEst\":\"2026-12-21T00:00:00Z\",\"homeTeam\":" +
                Side("Heat", 1610612748, "Miami", "MIA") + ",\"awayTeam\":{\"teamId\":7}}",
            "{\"gameId\":\"0012600003\",\"gameStatus\":1,\"gameDateEst\":\"2026-12-21T00:00:00Z\",\"homeTeam\":" +
                Side("Hawks", 1610612737, "Atlanta", "ATL") + ",\"awayTeam\":" + Side("Heat", 1610612748, "Miami", "MIA") + "}");

        var teams = Mappers.ScheduleTeams(games, Season);

        Assert.Equal(new[]
        {
            new TeamSeason(1610612748, Season, "", "Miami Heat", "MIA"),
            new TeamSeason(1610612746, Season, "", "LA Clippers", "LAC"),
        }, teams);
    }

    [Fact]
    public void Scheduled_team_names_fill_only_missing_rows()
    {
        using var db = Db();
        db.UpsertTeamSeasons(new[] { new TeamSeason(1, Season, "", "Log Name", "LOG") });

        db.InsertMissingTeamSeasons(new[]
        {
            new TeamSeason(1, Season, "", "Schedule Name", "SCH"),
            new TeamSeason(2, Season, "", "Two Team", "TWO"),
            new TeamSeason(1, "2025-26", "", "Older", "OLD"),
        });

        Assert.Equal("Log Name", db.GetTeamSeason(1, Season)!.Name);
        Assert.Equal("LOG", db.GetTeamSeason(1, Season)!.Abbreviation);
        Assert.Equal("TWO", db.GetTeamSeason(2, Season)!.Abbreviation);
        Assert.Equal("OLD", db.GetTeamSeason(1, "2025-26")!.Abbreviation);
    }
}
