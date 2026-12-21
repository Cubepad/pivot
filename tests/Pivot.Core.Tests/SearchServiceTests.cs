using Pivot.Core.Data;
using Pivot.Core.Search;

namespace Pivot.Core.Tests;

public class SearchServiceTests
{
    private const int Sea = 1610612760, Lal = 1610612747, Lac = 1610612746, Bos = 1610612738, Nyk = 1610612752,
        Njn = 1610612751, Atl = 1610612737, Cha = 1610612766, Nop = 1610612740, Dec = 990;

    private static readonly DateOnly Today = new(2026, 12, 20);

    private static PivotDb Seed()
    {
        var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        var teams = new List<TeamSeason>
        {
            new(Sea, "2007-08", "Seattle", "SuperSonics", "SEA"),
            new(Sea, "2008-09", "Oklahoma City", "Thunder", "OKC"),
            new(Sea, "2026-27", "Oklahoma City", "Thunder", "OKC"),
            new(Lal, "2026-27", "Los Angeles", "Lakers", "LAL"),
            new(Lac, "2026-27", "Los Angeles", "Clippers", "LAC"),
            new(Bos, "2026-27", "Boston", "Celtics", "BOS"),
            new(Atl, "2026-27", "Atlanta", "Hawks", "ATL"),
            new(Nyk, "2026-27", "New York", "Knicks", "NYK"),
            new(Njn, "2011-12", "New Jersey", "Nets", "NJN"),
            new(Njn, "2026-27", "Brooklyn", "Nets", "BKN"),
            new(Cha, "2026-27", "Charlotte", "Hornets", "CHA"),
            new(Nop, "2012-13", "New Orleans", "Hornets", "NOH"),
            new(Nop, "2026-27", "New Orleans", "Pelicans", "NOP"),
            new(Dec, "2026-27", "Dec", "19ers", "DNN"),
        };
        for (var i = 1; i <= 5; i++) teams.Add(new TeamSeason(2000 + i, "2026-27", "Zzville", "Zz" + i, "ZZ" + i));
        db.UpsertTeamSeasons(teams);

        var players = new List<Player> { new(1, "Dec 19 Fan", 2000, 2020), new(2, "Kevin Durant", 2007, 2025) };
        for (var i = 1; i <= 8; i++) players.Add(new Player(100 + i, "Zz Man " + i, 2000, 2000 + i));
        db.UpsertPlayers(players);

        var games = new List<Game>();
        // Eight Lakers (home) v Celtics meetings, one per day from 2026-11-01; plus one still to come.
        for (var i = 0; i < 8; i++)
            games.Add(new Game("LB" + i, "2026-27", "Regular Season", new DateOnly(2026, 11, 1).AddDays(i), Lal, Bos, 100 + i, 90));
        games.Add(new Game("LBfuture", "2026-27", "Regular Season", new DateOnly(2026, 12, 25), Bos, Lal, null, null));
        games.Add(new Game("LC", "2026-27", "Regular Season", new DateOnly(2026, 12, 1), Lac, Lal, 90, 91));
        games.Add(new Game("D19a", "2026-27", "Regular Season", new DateOnly(2026, 12, 19), Nyk, Bos, 99, 98));
        games.Add(new Game("D19b", "2026-27", "Regular Season", new DateOnly(2026, 12, 19), Cha, Nop, 99, 98));
        games.Add(new Game("D20", "2026-27", "Regular Season", new DateOnly(2026, 12, 20), Nyk, Nop, null, null));
        games.Add(new Game("D21", "2026-27", "Regular Season", new DateOnly(2026, 12, 21), Cha, Lal, null, null));
        games.Add(new Game("CB", "2026-27", "Regular Season", new DateOnly(2026, 12, 15), Lac, Bos, 101, 99));
        games.Add(new Game("AB1", "2026-27", "Regular Season", new DateOnly(2026, 12, 10), Atl, Bos, 101, 99));
        games.Add(new Game("AB2", "2026-27", "Regular Season", new DateOnly(2026, 12, 12), Bos, Atl, 90, 99));
        games.Add(new Game("LEAP", "2023-24", "Regular Season", new DateOnly(2024, 2, 29), Nyk, Bos, 90, 99));
        games.Add(new Game("J5", "2026-27", "Regular Season", new DateOnly(2026, 1, 5), Nyk, Cha, 80, 70));
        db.UpsertGames(games);
        return db;
    }

    private static IReadOnlyList<SearchResult> In(IReadOnlyList<SearchGroup> groups, string title) =>
        groups.FirstOrDefault(g => g.Title == title)?.Items ?? Array.Empty<SearchResult>();

    private static IReadOnlyList<TeamResult> Teams(PivotDb db, string text) =>
        In(SearchService.Search(db, text, Today), "Teams").Cast<TeamResult>().ToList();

    [Theory]
    [InlineData("LAL", Lal)]
    [InlineData("lal", Lal)]
    [InlineData("celtics", Bos)]
    [InlineData("Bos", Bos)]
    [InlineData("boston cel", Bos)]
    [InlineData("Los Angeles Lakers", Lal)]
    [InlineData("OKC", Sea)]
    [InlineData("thun", Sea)]
    [InlineData("NY", Nyk)]
    [InlineData("knicks", Nyk)]
    public void Abbreviation_and_nickname_find_the_team(string text, int teamId)
    {
        using var db = Seed();
        Assert.Equal(teamId, Teams(db, text).First().TeamId);
    }

    [Fact]
    public void Current_names_carry_their_own_season_and_abbreviation()
    {
        using var db = Seed();
        var lakers = Teams(db, "lakers").Single();
        Assert.Equal(new TeamResult(Lal, "2026-27", "Los Angeles Lakers", "LAL"), lakers);
    }

    [Fact]
    public void LA_returns_both_Los_Angeles_teams()
    {
        using var db = Seed();
        Assert.Equal(new[] { Lac, Lal }, Teams(db, "LA").Select(t => t.TeamId).OrderBy(i => i));
        Assert.Equal(new[] { Lac, Lal }, Teams(db, "la").Select(t => t.TeamId).OrderBy(i => i));
        Assert.Equal(new[] { Lac, Lal }, Teams(db, "Los Angeles").Select(t => t.TeamId).OrderBy(i => i));
    }

    [Fact]
    public void Historical_name_returns_its_last_season()
    {
        using var db = Seed();
        var sonics = Teams(db, "SuperSonics").Single();
        Assert.Equal(new TeamResult(Sea, "2007-08", "Seattle SuperSonics", "SEA"), sonics);
        Assert.Equal("2007-08", Teams(db, "Seattle").Single().Season);
        var nets = Teams(db, "New Jersey Nets").Single();
        Assert.Equal((Njn, "2011-12", "New Jersey Nets", "NJN"), (nets.TeamId, nets.Season, nets.Name, nets.Abbreviation));
        // The current name wins for the shared nickname.
        Assert.Equal(("2026-27", "Brooklyn Nets"), (Teams(db, "Nets").Single().Season, Teams(db, "Nets").Single().Name));
    }

    [Fact]
    public void Hornets_returns_the_current_team_first_and_the_historical_one_after()
    {
        using var db = Seed();
        var hornets = Teams(db, "Hornets");
        Assert.Equal(new[] { Cha, Nop }, hornets.Select(t => t.TeamId));
        Assert.Equal("2012-13", hornets[1].Season);
        Assert.Equal("New Orleans Hornets", hornets[1].Name);
    }

    [Theory]
    [InlineData("lakers celtics")]
    [InlineData("LAL @ BOS")]
    [InlineData("celtics vs lakers")]
    [InlineData("celtics v lakers")]
    [InlineData("bos at lal")]
    [InlineData("bos-lal")]
    [InlineData("los angeles lakers boston celtics")]
    public void Two_teams_return_their_latest_meetings(string text)
    {
        using var db = Seed();
        var games = In(SearchService.Search(db, text, Today), "Games").Cast<GameResult>().ToList();
        Assert.Equal(5, games.Count);
        Assert.Equal(new[] { "LB7", "LB6", "LB5", "LB4", "LB3" }, games.Select(g => g.GameId)); // newest first, none still to come
        Assert.All(games, g => Assert.Equal("Final", g.Status));
        Assert.Equal(("BOS", 90, "LAL", 107), (games[0].AwayAbbr, games[0].AwayPts, games[0].HomeAbbr, games[0].HomePts));
    }

    [Theory]
    [InlineData("los angeles lakers")]
    [InlineData("new york knicks")]
    [InlineData("new orleans pelicans")]
    public void A_full_team_name_is_not_two_teams(string text)
    {
        using var db = Seed();
        Assert.Empty(In(SearchService.Search(db, text, Today), "Games"));
    }

    [Fact]
    public void A_full_name_then_a_team_is_still_two_teams()
    {
        using var db = Seed();
        var games = In(SearchService.Search(db, "new york knicks boston", Today), "Games").Cast<GameResult>().ToList();
        Assert.Equal(new[] { "D19a", "LEAP" }, games.Select(g => g.GameId));
    }

    [Fact]
    public void An_ambiguous_side_lists_the_meetings_of_each_pairing()
    {
        using var db = Seed();
        var games = In(SearchService.Search(db, "LA bos", Today), "Games").Cast<GameResult>().ToList();
        Assert.Equal(new[] { "CB", "LB7", "LB6", "LB5", "LB4" }, games.Select(g => g.GameId)); // Clippers and Lakers v Celtics
    }

    [Theory]
    [InlineData("hawks at celtics")]
    [InlineData("atlanta hawks at boston celtics")]
    [InlineData("atlanta hawks celtics")]
    [InlineData("ATL @ BOS")]
    public void At_separates_teams_but_does_not_split_Atlanta(string text)
    {
        using var db = Seed();
        var games = In(SearchService.Search(db, text, Today), "Games").Cast<GameResult>().ToList();
        Assert.Equal(new[] { "AB2", "AB1" }, games.Select(g => g.GameId));
    }

    [Fact]
    public void Leap_day_in_a_non_leap_year_finds_the_latest_leap_year()
    {
        using var db = Seed();
        var day = Assert.IsType<DayResult>(In(SearchService.Search(db, "2/29", Today), "Games").Single());
        Assert.Equal(new DateOnly(2024, 2, 29), day.Date);
        Assert.Empty(In(SearchService.Search(db, "2/29/2026", Today), "Games"));
    }

    [Fact]
    public void Two_teams_with_one_meeting_return_it()
    {
        using var db = Seed();
        var games = In(SearchService.Search(db, "lac lal", Today), "Games").Cast<GameResult>().ToList();
        Assert.Equal("LC", Assert.Single(games).GameId);
    }

    [Theory]
    [InlineData("dec 19", "2026-12-19", 2)]
    [InlineData("Dec 19", "2026-12-19", 2)]
    [InlineData("19 dec", "2026-12-19", 2)]
    [InlineData("december 19", "2026-12-19", 2)]
    [InlineData("12/19", "2026-12-19", 2)]
    [InlineData("12/19/2026", "2026-12-19", 2)]
    [InlineData("2026-12-19", "2026-12-19", 2)]
    [InlineData("today", "2026-12-20", 1)]
    [InlineData("yesterday", "2026-12-19", 2)]
    [InlineData("tomorrow", "2026-12-21", 1)]
    [InlineData("jan 5", "2026-01-05", 1)]  // 2027-01-05 is more than 7 days ahead
    public void Dates_return_the_day_when_it_has_games(string text, string date, int count)
    {
        using var db = Seed();
        var day = Assert.IsType<DayResult>(In(SearchService.Search(db, text, Today), "Games").First());
        Assert.Equal(DateOnly.Parse(date), day.Date);
        Assert.Equal(count, day.GameCount);
    }

    [Fact]
    public void A_date_within_a_week_ahead_means_this_year()
    {
        using var db = Seed();
        var day = Assert.IsType<DayResult>(In(SearchService.Search(db, "dec 25", Today), "Games").Single());
        Assert.Equal(new DateOnly(2026, 12, 25), day.Date);
    }

    [Theory]
    [InlineData("dec 3")]
    [InlineData("2026-12-30")]
    [InlineData("2/30")]
    [InlineData("13/45")]
    [InlineData("0/0")]
    [InlineData("2026-02-30")]
    [InlineData("dec 99")]
    public void Date_without_games_returns_nothing_for_games(string text)
    {
        using var db = Seed();
        Assert.Empty(In(SearchService.Search(db, text, Today), "Games"));
    }

    [Theory]
    [InlineData("l")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" z ")]
    [InlineData(null)]
    public void One_character_returns_nothing(string? text)
    {
        using var db = Seed();
        Assert.Empty(SearchService.Search(db, text!, Today));
    }

    [Fact]
    public void Nothing_found_returns_no_groups()
    {
        using var db = Seed();
        Assert.Empty(SearchService.Search(db, "qqqqq", Today));
    }

    [Fact]
    public void Groups_are_capped_and_ordered()
    {
        using var db = Seed();
        var all = SearchService.Search(db, "dec 19", Today);
        Assert.Equal(new[] { "Teams", "Games", "Players" }, all.Select(g => g.Title));
        Assert.IsType<TeamResult>(In(all, "Teams").Single());
        Assert.IsType<PlayerResult>(In(all, "Players").Single());

        var zz = SearchService.Search(db, "zz", Today);
        Assert.Equal(3, In(zz, "Teams").Count);
        Assert.Equal(6, In(zz, "Players").Count);
        Assert.Equal(new[] { "Teams", "Players" }, zz.Select(g => g.Title));

        Assert.Equal(5, In(SearchService.Search(db, "lakers celtics", Today), "Games").Count);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("__")]
    [InlineData("'; DROP TABLE games; --")]
    [InlineData("\\")]
    [InlineData("((")]
    [InlineData("@")]
    [InlineData(" - @ - ")]
    [InlineData("vs vs")]
    [InlineData("é ñ ü")]
    [InlineData("99/99/99999")]
    [InlineData("1/1/0")]
    [InlineData("0000-00-00")]
    [InlineData("!!!")]
    [InlineData("١/١")]
    [InlineData("１/１")]
    [InlineData("dec １９")]
    [InlineData("１９ dec")]
    [InlineData("2026-１２-19")]
    public void Hostile_input_never_throws(string text)
    {
        using var db = Seed();
        var ex = Record.Exception(() => SearchService.Search(db, text, Today));
        Assert.Null(ex);
    }

    [Fact]
    public void Very_long_input_never_throws()
    {
        using var db = Seed();
        Assert.Null(Record.Exception(() => SearchService.Search(db, new string('a', 50_000), Today)));
        Assert.Null(Record.Exception(() => SearchService.Search(db, string.Join(" ", Enumerable.Repeat("lakers", 5_000)), Today)));
    }

    [Fact]
    public void Wildcards_match_nothing()
    {
        using var db = Seed();
        Assert.Empty(SearchService.Search(db, "%%", Today));
        Assert.Empty(SearchService.Search(db, "__", Today));
    }
}
