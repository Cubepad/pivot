using System.Text.Json;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Players;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.Stats;
using Pivot.Core.StatSearch;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>NBA.com's season figures: ratings, clutch stats, lineups and on/off, from the request to the pages.</summary>
public sealed class SeasonFeedTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private const string Now = "2026-27", Reg = "Regular Season";
    private static readonly DateOnly Today = new(2026, 12, 21);

    private sealed class MovingTime : TimeProvider
    {
        public DateTimeOffset At { get; set; } = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => At;
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-feeds-{Guid.NewGuid():N}.db");
    private readonly MovingTime _clock = new();
    private readonly FakeStatsClient _client = new() { TablesWhen = Answer };

    public SeasonFeedTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(Bos, Now, "Boston", "Celtics", "BOS"), new TeamSeason(Lal, Now, "Los Angeles", "Lakers", "LAL"), new TeamSeason(Bos, "1990-91", "Boston", "Celtics", "BOS")]);
        db.UpsertPlayers([new Player(1, "Jaylen Brown", 2016, 2026), new Player(2, "Luka Dončić", 2018, 2026), new Player(3, "Jaren Jackson Jr.", 2018, 2026)]);
        for (var i = 0; i < 4; i++) AddGame(db, i);
    }

    private static void AddGame(PivotDb db, int i)
    {
        var id = $"G{i}";
        db.UpsertGames([new Game(id, Now, Reg, new DateOnly(2026, 12, 1).AddDays(i), Bos, Lal, 110, 100)]);
        PlayerGameLine Line(int player, int team, int pts) => new(id, player, team, 32, pts, 5, 1, 4, 4, 1, 1, 1, 1, pts / 2, pts, 0, 1, 0, 0, 5);
        db.UpsertPlayerGameLines([Line(1, Bos, 30), Line(3, Bos, 10), Line(2, Lal, 35)]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _file, _file + "-wal", _file + "-shm" }) File.Delete(f);
    }

    private PivotDb Open() => new($"Data Source={_file};Pooling=False");
    private SeasonFeedService Service() => new(_client, Open, _clock);

    private static StatsTable Table(string name, string columns, string rows) => new(name, columns.Split(' '),
        JsonDocument.Parse(rows).RootElement.EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.Clone()).ToArray()).ToList());

    private static IReadOnlyList<StatsTable>? Answer(FakeStatsClient.Call c) => c.Endpoint switch
    {
        "leaguedashplayerstats" => [Table("LeagueDashPlayerStats", "PLAYER_ID TEAM_ID GP MIN USG_PCT OFF_RATING DEF_RATING",
            $"[[1,{Bos},4,34.0,0.28,118.0,108.0],[2,{Lal},4,36.0,0.35,115.0,113.0],[3,{Bos},4,20.0,0.15,110.0,101.0],[9,{Bos},4,0,0.1,null,null]]")],
        "leaguedashplayerclutch" => [Table("LeagueDashPlayerClutch", "PLAYER_ID TEAM_ID GP W MIN PTS REB AST STL BLK TOV FGM FGA FG3M FG3A FTM FTA PLUS_MINUS",
            $"[[1,{Bos},2,2,8.0,20,2,1,0,0,1,7,12,2,4,4,4,9],[2,{Lal},3,1,13.0,24,4,6,1,0,2,8,20,2,9,6,8,-7],[3,{Bos},1,1,0,0,0,0,0,0,0,0,0,0,0,0,0,0]]")],
        "leaguedashlineups" => [Table("Lineups", "GROUP_ID TEAM_ID GP MIN OFF_RATING DEF_RATING",
            $"""[["-1-3-4-5-6-",{Bos},4,60.0,115.0,105.0],["-1-3-4-5-7-",{Bos},3,20.0,125.0,100.0],["-1-3-4-7-8-",{Bos},2,12.0,90.0,120.0],["-1-3-4-6-8-",{Bos},1,2.0,200.0,50.0],["-1-3-",{Bos},1,2.0,1.0,1.0]]""")],
        "teamplayeronoffsummary" =>
        [
            Table("PlayersOnCourtTeamPlayerOnOffSummary", "TEAM_ID VS_PLAYER_ID MIN OFF_RATING DEF_RATING", $"[[{Bos},1,140.0,116.0,106.0],[{Bos},3,80.0,118.0,103.0],[{Bos},4,5.0,118.0,50.0],[{Bos},5,192.0,1.0,1.0]]"),
            Table("PlayersOffCourtTeamPlayerOnOffSummary", "TEAM_ID VS_PLAYER_ID MIN OFF_RATING DEF_RATING", $"[[{Bos},1,52.0,108.0,112.0],[{Bos},3,112.0,112.0,110.0],[{Bos},4,187.0,113.0,108.0]]"),
        ],
        _ => null,
    };

    [Fact]
    public async Task A_feed_is_fetched_once_until_there_are_new_results()
    {
        var service = Service();
        Assert.True(await service.EnsureAsync(SeasonFeed.Ratings, Now, Reg));
        Assert.True(await service.EnsureAsync(SeasonFeed.Ratings, Now, Reg));
        Assert.Single(_client.Calls);
        Assert.Equal((Now, "Advanced", "0"), (_client.Calls[0].Season, _client.Calls[0].Parameters["MeasureType"], _client.Calls[0].Parameters["TeamID"]));
        using (var db = Open())
        {
            var brown = db.GetRatings(Now, Reg)[1];
            Assert.Equal(new PlayerRatings(1, Bos, 4, 34, 28, 118, 108), brown with { Usage = Math.Round(brown.Usage, 6) });
            Assert.Equal(3, db.GetRatings(Now, Reg).Count);
            AddGame(db, 4);
        }
        await service.EnsureAsync(SeasonFeed.Ratings, Now, Reg);
        Assert.Single(_client.Calls); // it is only minutes old
        _clock.At += TimeSpan.FromMinutes(31);
        await service.EnsureAsync(SeasonFeed.Ratings, Now, Reg);
        Assert.Equal(2, _client.Calls.Count);
    }

    [Fact]
    public async Task Offline_what_is_stored_still_counts()
    {
        var service = Service();
        _client.AlwaysThrow = new HttpRequestException("offline");
        Assert.False(await service.EnsureAsync(SeasonFeed.Clutch, Now, Reg));
        _client.AlwaysThrow = null;
        Assert.True(await service.EnsureAsync(SeasonFeed.Clutch, Now, Reg));
        using (var db = Open()) AddGame(db, 4);
        _clock.At += TimeSpan.FromHours(1);
        _client.AlwaysThrow = new HttpRequestException("offline");
        Assert.True(await service.EnsureAsync(SeasonFeed.Clutch, Now, Reg));
    }

    [Fact]
    public async Task What_NBA_com_does_not_have_is_not_asked_for()
    {
        var service = Service();
        Assert.False(await service.EnsureAsync(SeasonFeed.Ratings, "1990-91", Reg));
        Assert.False(await service.EnsureAsync(SeasonFeed.Lineups, "2005-06", Reg, Bos));
        Assert.False(await service.EnsureAsync(SeasonFeed.Lineups, Now, Reg)); // a team's feed without a team
        Assert.False(await service.EnsureAsync(SeasonFeed.Ratings, "2025-26", Reg)); // no such games here
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task A_teams_lineups_come_in_three_orders()
    {
        var service = Service();
        await service.EnsureAsync(SeasonFeed.Lineups, Now, Reg, Bos);
        await service.EnsureAsync(SeasonFeed.OnOff, Now, Reg, Bos);
        using var db = Open();
        var t = TeamLineups.Read(db, Bos, Now, Reg);
        Assert.Equal([60.0, 20, 12, 2], t.In(LineupOrder.MostUsed).Select(l => l.Line.Minutes));
        Assert.Equal(10, t.Least);
        Assert.Equal([20.0, 60, 12], t.In(LineupOrder.Best).Select(l => l.Line.Minutes)); // two minutes say nothing
        Assert.Equal([12.0, 60, 20], t.In(LineupOrder.Worst).Select(l => l.Line.Minutes));
        Assert.StartsWith("Brown · Jackson Jr. · player", t.Lineups[0].Names); // by minutes; Pivot doesn't know the rest
        // On/off: with 14 points of swing first; nobody with a few minutes, or without time on the bench.
        Assert.Equal([1, 3], t.OnOff.Select(o => o.Player.PlayerId));
        Assert.Equal((14.0, 13.0), (t.OnOff[0].Line.Swing, t.OnOff[1].Line.Swing));
    }

    [Theory]
    [InlineData(5.24, "+5.2")]
    [InlineData(-3.06, "−3.1")]
    [InlineData(0.04, "0.0")]
    public void Net_ratings_carry_their_sign(double value, string text) => Assert.Equal(text, TeamLineups.Signed(value));

    [Fact]
    public async Task A_player_has_figures_with_places()
    {
        await Service().EnsureAsync(SeasonFeed.Ratings, Now, Reg);
        await Service().EnsureAsync(SeasonFeed.Clutch, Now, Reg);
        using var db = Open();
        var brown = SeasonFigures.Read(db, 1, Now);
        Assert.Equal((2, 1, 2, 1), (brown.Places[StatNames.Usage].Rank, brown.Places[StatNames.OffRating].Rank, brown.Places[StatNames.DefRating].Rank, brown.Places["PTS"].Rank)); // 10 clutch points a game to 8
        Assert.Equal(20, brown.Clutch!.Pts);
        Assert.False(SeasonFigures.Read(db, 1, "2025-26").Stored);
        Assert.Null(SeasonFigures.Read(db, 3, Now).Clutch); // no clutch minutes
    }

    // ---- The stats search ----

    private StatParse Parse(string text)
    {
        using var db = Open();
        return StatQueryParser.Parse(db, text, Today);
    }

    [Theory]
    [InlineData("most points in the clutch", true, "PTS", StatShow.Totals)]
    [InlineData("most clutch points this season", true, "PTS", StatShow.Totals)]
    [InlineData("best 3 point percentage in the clutch", true, "3P%", StatShow.Averages)]
    [InlineData("points per game in the last 5 minutes of close games", true, "PTS", StatShow.Averages)]
    [InlineData("highest usage", false, "USG%", StatShow.Averages)]
    [InlineData("best net rating", false, "NET_RTG", StatShow.Averages)]
    public void Clutch_and_ratings_are_understood(string text, bool clutch, string sort, StatShow show)
    {
        var p = Parse(text);
        Assert.Empty(p.Unread);
        Assert.Equal((clutch, sort, show), (p.Query.Clutch, p.Query.Sort, p.Query.Show));
        Assert.NotNull(StatFeeds.Of(p.Query));
    }

    [Fact]
    public void The_best_defensive_rating_is_the_lowest() => Assert.False(Parse("best defensive rating").Query.Descending);

    [Fact]
    public void A_question_about_some_games_says_the_figures_cover_seasons()
    {
        var p = Parse("most clutch points at home");
        Assert.Null(p.Query.Home);
        Assert.Contains("at home", p.Unread);
        Assert.Contains(StatFeeds.WholeSeasons, p.Missing);
    }

    [Fact]
    public async Task Answers_come_from_the_stored_figures()
    {
        await Service().EnsureAsync(SeasonFeed.Ratings, Now, Reg);
        await Service().EnsureAsync(SeasonFeed.Clutch, Now, Reg);
        using var db = Open();
        StatResult Run(string text) => StatQueryRunner.Run(db, StatQueryParser.Parse(db, text, Today).Query);
        Assert.Equal([(2, 24.0), (1, 20.0)], Run("most points in the clutch").Rows.Select(r => (r.PlayerId, r.Values["PTS"]!.Value)));
        Assert.Equal([(1, 10.0), (2, 8.0)], Run("most points per game in the clutch").Rows.Select(r => (r.PlayerId, r.Values["PTS"]!.Value)));
        Assert.Equal([1, 2], Run("best net rating").Rows.Where(r => r.PlayerId != 3).Select(r => r.PlayerId));
        Assert.Equal([3, 1, 2], Run("best defensive rating").Rows.Select(r => r.PlayerId));
        Assert.Equal(2, Assert.Single(Run("players with over 30% usage").Rows).PlayerId);
    }

    // ---- The Players page ----

    private PlayersViewModel Players() => new(Open, () => Today, a => a(), new AppSettings(Open), Service());

    [Fact]
    public async Task The_players_page_ranks_by_ratings_and_in_the_clutch()
    {
        var vm = Players();
        await vm.RankBy(StatNames.DefRating);
        Assert.Null(vm.Error);
        Assert.Equal([3, 1, 2], vm.Result!.Rows.Select(r => r.PlayerId));
        vm.Clutch = true; // there are no clutch ratings, so it is points
        await vm.Load();
        Assert.Equal("PTS", vm.Shown.Stat);
        Assert.Equal([1, 2], vm.Result!.Rows.Select(r => r.PlayerId));
        Assert.Contains("clutch games", vm.Note);
    }

    [Fact]
    public async Task The_players_page_says_when_NBA_com_does_not_answer()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        var vm = Players();
        await vm.RankBy(StatNames.Usage);
        Assert.StartsWith("NBA.com didn't answer", vm.Error);
    }

    [Fact]
    public async Task A_stat_card_opens_its_ranking_with_the_player_marked()
    {
        var vm = Players();
        vm.Totals = true;
        vm.Open(RankingLink.To("STL", Now, 3, 34)!);
        await vm.Load();
        Assert.Equal(("STL", Now, 3, 50, false), (vm.Shown.Stat, vm.Season, vm.Marked, vm.Count, vm.Totals));
        Assert.False(vm.RegularsOnly); // the places on the card count everyone
        vm.Reset();
        Assert.Equal(0, vm.Marked);
        vm.Open(RankingLink.To("PTS", Now, 1, 2, clutch: true)!);
        Assert.True(vm.InClutch);
        Assert.Null(RankingLink.To("NO_SUCH_STAT", Now, 1));
    }

    // ---- Compare ----

    [Fact]
    public void Compare_shows_ratings_when_there_are_any()
    {
        static ComparedPlayer P(int id) => new(id, $"P{id}", 2016,
            [new PlayerGameRow(new PlayerGameLine("g", id, 1, 30, 20, 5, 1, 4, 4, 1, 1, 1, 1, 8, 16, 1, 3, 3, 4, 5), Now, Reg, new DateOnly(2026, 12, 1), 99, true, true, 80, 20, 12, 240)], null);
        SeasonResult Compare(params PlayerRatings?[] ratings) => Comparisons.ThisSeason([P(1), P(2)], [Now, Now], StatView.PerGame, "PTS", LeagueAverages.Empty, ratings);
        var both = Compare(new PlayerRatings(1, Bos, 4, 34, 28, 118, 108), new PlayerRatings(2, Lal, 4, 36, 35, 115, 113)).Rows;
        Assert.Equal([108.0, 113.0], both.Single(r => r.Key == "DEF_RTG").Values);
        Assert.Equal([0], both.Single(r => r.Key == "DEF_RTG").LeaderIndexes); // lower is better
        Assert.Equal([28.0, 35.0], both.Single(r => r.Key == "USG%").Values);
        var one = Compare(new PlayerRatings(1, Bos, 4, 34, 28, 118, 108), null).Rows;
        Assert.Equal([10.0, null], one.Single(r => r.Key == "NET_RTG").Values);
        Assert.NotEqual(28.0, one.Single(r => r.Key == "USG%").Values[0]); // the estimate for both, so they compare
        Assert.DoesNotContain(Compare(null, null).Rows, r => r.Key == "OFF_RTG");
    }
}
