using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Stats;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>Seasons before 1996-97, where some games lack some stats.</summary>
public class UnrecordedStatsTests
{
    private const string Old = "1961-62", Regular = SeasonTypes.Regular;

    private static PlayerGameLine Line(string game, int pts, double? min = null, int? reb = null, int? fga = null, int? fta = null, int player = 1, int team = 10) =>
        new(game, player, team, min, pts, reb, null, null, null, null, null, null, null, pts / 2, fga, null, null, 0, fta, null);

    private static PlayerGameRow Row(PlayerGameLine line, string season = Old) =>
        new(line, season, Regular, new DateOnly(1962, 1, 1), 20, true, true, null, null, null, null);

    [Fact]
    public void Averages_are_over_the_games_with_the_stat()
    {
        var t = StatTotals.From([Row(Line("a", 20, reb: 10)), Row(Line("b", 30, reb: 20)), Row(Line("c", 10))]);
        Assert.Equal(3, t.Games); // unknown minutes still count as a game
        Assert.Equal(20, t.Value("PTS", StatView.PerGame));
        Assert.Equal(15, t.Value("REB", StatView.PerGame));
        Assert.Null(t.Value("AST", StatView.PerGame));
        Assert.Null(t.Value("MIN", StatView.PerGame));
        Assert.Null(t.Value("PTS", StatView.Per36));
        Assert.Null(t.UsgPct);
    }

    [Fact]
    public void A_stat_most_games_lack_has_no_value()
    {
        var t = StatTotals.From([Row(Line("a", 20, reb: 10)), Row(Line("b", 30)), Row(Line("c", 10))]);
        Assert.Null(t.Value("REB", StatView.PerGame));
        Assert.Null(t.Value("REB", StatView.Totals));
    }

    [Fact]
    public void Shooting_counts_only_games_with_the_tries()
    {
        var t = StatTotals.From([Row(Line("a", 20, fga: 20, fta: 0)), Row(Line("b", 30))]);
        Assert.Equal(0.5, t.FgPct);
        Assert.Equal(0.5, t.TsPct);
        Assert.Null(t.Fg3Pct);
    }

    [Fact]
    public void Official_totals_fill_the_games_without_the_stat()
    {
        var logs = new[] { Line("a", 20, reb: 10), Line("b", 30), Line("c", 10) };
        var official = new OfficialTotals(1, 3, new Dictionary<string, double?> { ["REB"] = 45, ["PTS"] = 60, ["FGA"] = 60, ["FGM"] = 30, ["AST"] = null });
        var gaps = SeasonGaps.Find(official, Old, Regular, logs).ToList();
        Assert.Equal(new SeasonGap(1, Old, Regular, 10, "REB", 2, 35), gaps.Single(g => g.Stat == "REB"));
        Assert.DoesNotContain(gaps, g => g.Stat is "PTS" or "AST");

        var t = StatTotals.From(logs.Select(l => Row(l)), gaps);
        Assert.Equal(15, t.Value("REB", StatView.PerGame));
        Assert.Equal(45, t.Value("REB", StatView.Totals));
        Assert.Equal(0.5, t.FgPct);
    }

    [Fact]
    public void Official_totals_of_other_games_are_not_used()
    {
        var official = new OfficialTotals(1, 30, new Dictionary<string, double?> { ["REB"] = 300 });
        Assert.Empty(SeasonGaps.Find(official, Old, Regular, [Line("a", 20)]));
        Assert.Empty(SeasonGaps.Find(official, Old, Regular, []));
    }

    [Fact]
    public void A_traded_players_totals_belong_to_no_team()
    {
        var official = new OfficialTotals(1, 2, new Dictionary<string, double?> { ["REB"] = 30 });
        Assert.Equal(0, SeasonGaps.Find(official, Old, Regular, [Line("a", 20), Line("b", 20, team: 11)]).Single(g => g.Stat == "REB").TeamId);
    }

    private static StatsTable Log(params object?[][] rows)
    {
        string[] headers = ["GAME_ID", "PLAYER_ID", "TEAM_ID", "MIN", "PTS", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "PLUS_MINUS"];
        var cells = rows.Select(r => JsonSerializer.SerializeToElement(r).EnumerateArray().Concat(
            Enumerable.Range(0, headers.Length - r.Length).Select(_ => JsonSerializer.SerializeToElement<object?>(null))).ToArray()).ToList();
        for (var i = 0; i < cells.Count; i++)
            foreach (var h in new[] { "FGM", "FTM" })
                cells[i][Array.IndexOf(headers, h)] = JsonSerializer.SerializeToElement(1);
        return new StatsTable("LeagueGameLog", headers, cells);
    }

    [Fact]
    public void Old_logs_keep_what_nobody_recorded_missing()
    {
        var line = Mappers.FromPlayerGameLog(Log(["0024600001", 1, 10, 0, 12, null]), "1946-47").Single();
        Assert.Null(line.Reb);
        Assert.Null(line.Min); // NBA.com writes 0 for these
        Assert.True(line.Played);
        Assert.Equal(0, Mappers.FromPlayerGameLog(Log(["0029600001", 1, 10, 0, 12, null]), "1996-97").Single().Reb);
    }

    [Fact]
    public void A_zero_among_full_minutes_is_a_real_one()
    {
        var lines = Mappers.FromPlayerGameLog(Log(["g", 1, 10, 240, 12, 1], ["g", 2, 10, 0, 0, 0], ["g", 3, 11, 30, 0, 0], ["g", 4, 11, 0, 0, 0]), "1985-86");
        Assert.Equal(0, lines.Single(l => l.PlayerId == 2).Min);
        Assert.False(lines.Single(l => l.PlayerId == 2).Played);
        Assert.Null(lines.Single(l => l.PlayerId == 4).Min);
    }

    [Theory]
    [InlineData("1946-47", false, false)]
    [InlineData("1982-83", false, false)]
    [InlineData("1983-84", true, false)]
    [InlineData("1995-96", true, false)]
    [InlineData("1996-97", true, true)]
    public void Each_era_has_its_own_stats(string season, bool boxScores, bool playByPlay)
    {
        Assert.Equal(boxScores, Seasons.HasBoxScores(season));
        Assert.Equal(playByPlay, Seasons.HasPlayByPlay(season));
    }

    private static PivotDb Stored(string season, params PlayerGameLine[] lines)
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertPlayers([new Player(1, "Old Timer", 1961, 1970)]);
        db.UpsertGames(lines.Select(l => l.GameId).Distinct().Select((id, i) => new Game(id, season, Regular, new DateOnly(1962, 1, 1 + i), 10, 20, 100, 90)));
        db.UpsertPlayerGameLines(lines);
        return db;
    }

    [Fact]
    public void The_database_keeps_and_fills_them()
    {
        using var db = Stored(Old, Line("a", 20, reb: 10), Line("b", 30), Line("c", 10));
        Assert.Null(db.GetPlayerGameLine("b", 1)!.Reb);
        Assert.Null(db.GetPlayerAverages(1, Old)!.Reb);
        Assert.Null(db.GetRoster(10, Old).Single().Reb);

        db.ReplaceSeasonGaps(Old, Regular, [new OfficialTotals(1, 3, new Dictionary<string, double?> { ["REB"] = 45 })]);
        Assert.Equal(15, db.GetPlayerAverages(1, Old)!.Reb);
        Assert.Equal(15, db.GetPlayerAverages(1, null)!.Reb);
        Assert.Equal(45, db.GetRoster(10, Old).Single().Reb);
        Assert.Equal(45, db.GetPlayerSeason(1, Old)!.Reb);
        Assert.Null(db.GetPlayerAverages(1, Old)!.Ast);
    }

    [Fact]
    public void Only_seasons_with_whole_box_scores_get_performance_scores()
    {
        static PlayerGameLine Full(string id) => new(id, 1, 10, 36, 30, 10, 2, 8, 5, 2, 1, 3, 2, 12, 20, 0, 1, 6, 8, null);
        using (var db = Stored("1982-83", Full("a"))) Assert.Null(db.GetScore("a", 1));
        using (var db = Stored("1983-84", Full("a"))) Assert.NotNull(db.GetScore("a", 1)); // though nobody kept plus-minus
    }

    // ---- Searches ----

    private static readonly DateOnly Today = new(2026, 12, 21);

    private static StatResult Run(PivotDb db, string text, SeasonEra era = SeasonEra.All) =>
        StatQueryRunner.Run(db, StatQueryParser.Parse(db, text, Today).Query.Within(era));

    [Fact]
    public void Searches_average_known_games_and_use_the_official_totals()
    {
        using var db = Stored(Old, Line("a", 20, reb: 10), Line("b", 30), Line("c", 10));
        const string question = "old timer averages in 1961-62";
        var row = Run(db, question).Rows.Single();
        Assert.Equal((3, 20.0, null), (row.Games, row.Values["PTS"]!.Value, row.Values["REB"])); // one known game in three says too little

        db.ReplaceSeasonGaps(Old, Regular, [new OfficialTotals(1, 3, new Dictionary<string, double?> { ["REB"] = 45, ["FGA"] = 60, ["FTA"] = 0, ["PTS"] = 60 })]);
        row = Run(db, question).Rows.Single();
        Assert.Equal(15.0, row.Values["REB"]);
        Assert.Equal(0.5, row.Values["TS%"]);
        Assert.Equal(45, Run(db, "most total rebounds in 1961-62").Rows.Single().Values["REB"]);
        Assert.Equal(45, Run(db, "most total rebounds all time").Rows.Single().Values["REB"]);
        Assert.Equal(45, Run(db, "most total rebounds in the 60s").Rows.Single().Values["REB"]);
        // The totals can't tell which games they are from.
        Assert.Null(Run(db, "old timer average rebounds in wins in 1961-62").Rows.Single().Values["REB"]);
    }

    [Fact]
    public void Missing_stats_meet_no_limit_and_come_last()
    {
        using var db = Stored(Old, Line("a", 20, reb: 10), Line("b", 30), Line("c", 10, reb: 2));
        Assert.Equal("a", Run(db, "old timer games with at least 5 rebounds").Rows.Single().GameId);
        Assert.Equal("c", Run(db, "old timer games with under 5 rebounds").Rows.Single().GameId);
        Assert.Equal(["a", "c", "b"], Run(db, "most rebounds in a game all time").Rows.Select(r => r.GameId));
        Assert.Equal("a", Run(db, "old timer double-doubles").Rows.Single().GameId); // though steals weren't counted
    }

    [Fact]
    public void Columns_nobody_kept_yet_are_left_out()
    {
        using var db = Stored(Old, Line("a", 20, reb: 10));
        var columns = Run(db, "best scorers in 1961-62").Columns;
        Assert.Contains("REB", columns);
        Assert.DoesNotContain("SCORE", columns);
        Assert.DoesNotContain("STL", columns);
        Assert.Contains("STL", Run(db, "best scorers all time").Columns);
    }

    [Fact]
    public void An_era_narrows_only_questions_that_dont_say_when()
    {
        using var db = Stored(Old, Line("a", 20, reb: 10));
        Assert.Single(Run(db, "most points in a game all time").Rows);
        Assert.Empty(Run(db, "most points in a game all time", SeasonEra.BoxScores).Rows);
        Assert.Single(Run(db, "most points in a game in 1961-62", SeasonEra.PlayByPlay).Rows);

        var q = StatQueryParser.Parse(db, "most points in a game all time", Today).Query.Within(SeasonEra.PlayByPlay);
        var chip = StatChips.For(q).Single(c => c.Text == "1996-97 on");
        Assert.Equal(SeasonEra.All, chip.Without!.Era);
        Assert.DoesNotContain(StatChips.For(q), c => c.Text == "All seasons");
    }

    [Theory]
    [InlineData("most points in a game in the play-by-play era", "1996-97", null)]
    [InlineData("best averages since the three point era", "1979-80", null)]
    [InlineData("most rebounds in a game in the 60s", "1960-61", "1969-70")]
    [InlineData("most points in a game in the 1950s", "1950-51", "1959-60")]
    [InlineData("most threes in the 00s", "2000-01", "2009-10")]
    public void Eras_and_decades_are_understood(string text, string first, string? last)
    {
        using var db = Stored(Old, Line("a", 20));
        var parse = StatQueryParser.Parse(db, text, Today);
        Assert.Empty(parse.Unread);
        Assert.Equal((first, last), (parse.Query.Period.FirstSeason, parse.Query.Period.LastSeason));
    }

    [Theory]
    [InlineData("best performances all time", SeasonEra.All, "Performance scores start in 1983-84")]
    [InlineData("most steals in a game all time", SeasonEra.All, "Steals start in 1973-74")]
    [InlineData("most assists in a game all time", SeasonEra.All, "Some box scores before 1983-84 are incomplete")]
    [InlineData("most points in a game all time", SeasonEra.All, "")]
    [InlineData("most total assists all time", SeasonEra.All, "")]
    [InlineData("best performances all time", SeasonEra.BoxScores, "")]
    [InlineData("most steals in a game this season", SeasonEra.All, "")]
    public void A_search_says_what_it_cant_count(string text, SeasonEra era, string note)
    {
        using var db = Stored(Old, Line("a", 20));
        Assert.Equal(note, StatChips.Note(StatQueryParser.Parse(db, text, Today).Query.Within(era)));
    }

    [Fact]
    public void The_player_search_follows_the_era_unless_it_finds_nobody()
    {
        using var db = Stored(Old, Line("a", 20));
        db.UpsertPlayers([new Player(2, "New Timer", 2010, 2025)]);
        Assert.Equal(2, db.SearchPlayers("timer", 5).Count);
        Assert.Equal("New Timer", db.SearchPlayers("timer", 5, SeasonEra.PlayByPlay).Single().Name);
        Assert.Equal("Old Timer", db.SearchPlayers("old timer", 5, SeasonEra.PlayByPlay).Single().Name);
    }

    [Fact]
    public async Task Rankings_fall_back_to_points_where_the_stat_is_missing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pivot-old-{Guid.NewGuid():N}.db");
        PivotDb Open() => new($"Data Source={path};Pooling=False");
        try
        {
            using (var db = Open()) db.Migrate();
            var vm = new PlayersViewModel(Open, () => Today, a => a(), new AppSettings()) { Season = Old };
            await vm.Load();
            Assert.Equal(("SCORE", "PTS", "PTS"), (vm.Ranking.Stat, vm.Shown.Stat, vm.Query!.Sort));
            Assert.True(vm.CanTotal);
            vm.Season = "1983-84";
            Assert.Equal("SCORE", vm.Shown.Stat);

            Assert.Equal(SeasonEra.All, new AppSettings(Open).Era);
            new AppSettings(Open).Era = SeasonEra.BoxScores;
            Assert.Equal(SeasonEra.BoxScores, new AppSettings(Open).Era);
        }
        finally { File.Delete(path); }
    }

    // ---- Standings and names ----

    private static StatsTable OldStandings(params object?[][] rows) => new("Standings",
        ["TeamID", "Conference", "Division", "PlayoffRank", "WINS", "LOSSES", "WinPCT", "ConferenceGamesBack", "HOME", "ROAD", "L10", "strCurrentStreak"],
        rows.Select(r => JsonSerializer.SerializeToElement(r).EnumerateArray().ToArray()).ToList());

    [Fact]
    public void Old_standings_get_their_places_from_the_records()
    {
        object?[] Team(int id, string division, int w, int l) => [id, "", division, 0, w, l, (double)w / (w + l), 0.0, null, null, null, null];
        var rows = Mappers.FromStandings(OldStandings(Team(1, "Eastern", 30, 42), Team(2, "Eastern", 60, 12), Team(3, "Western", 40, 32), Team(4, "Eastern", 30, 42)), Old);
        Assert.Equal([(1, "East", 2, 30.0), (2, "East", 1, 0.0), (3, "West", 1, 0.0), (4, "East", 2, 30.0)],
            rows.OrderBy(r => r.TeamId).Select(r => (r.TeamId, r.Conference, r.ConfRank, r.GamesBack)));
    }

    [Theory]
    [InlineData("1951-52", "East")]
    [InlineData("1955-56", "East")]
    [InlineData("1957-58", "West")] // whatever it says in any other season
    public void Syracuse_was_an_eastern_team(string season, string side) =>
        Assert.Equal(side, Mappers.FromStandings(OldStandings([1610612755, "", "Western", 0, 40, 26, 0.6, 0.0, null, null, null, null]), season).Single().Conference);

    [Theory]
    [InlineData("PHL", "1976-77", "PHI")]
    [InlineData("SAN", "1995-96", "SAS")]
    [InlineData("GOS", "1974-75", "GSW")]
    [InlineData("UTH", "1995-96", "UTA")]
    [InlineData("SYR", "1954-55", "SYR")]
    [InlineData("UTH", "1996-97", "UTH")]
    public void Teams_keep_one_abbreviation(string theirs, string season, string ours) => Assert.Equal(ours, Mappers.Abbreviation(theirs, season));

    [Fact]
    public void Only_a_database_with_games_upgrades_slowly()
    {
        using var db = new PivotDb("Data Source=:memory:");
        Assert.False(db.MigratesSlowly()); // brand new
        db.Migrate(Migrations.Load().Where(m => m.Version < Migrations.ScoreFormula).ToList());
        Assert.False(db.MigratesSlowly());
        db.UpsertGames([new Game("a", "2025-26", Regular, new DateOnly(2026, 1, 1), 1, 2, 100, 90)]);
        Assert.True(db.MigratesSlowly());
        db.Migrate();
        Assert.False(db.MigratesSlowly());
    }
}
