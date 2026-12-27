using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Nba;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>The play-by-play list: NBA.com's and ESPN's wording, the filters, and what is stored. The wordings are real ones.</summary>
public sealed class PlaysTests : IDisposable
{
    private const int Bos = 1610612738, Okc = 1610612760;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-plays-{Guid.NewGuid():N}.db");
    private readonly FakeStatsClient _client = new();

    public PlaysTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(Bos, "2025-26", "Boston", "Celtics", "BOS"), new TeamSeason(Okc, "2025-26", "Oklahoma City", "Thunder", "OKC")]);
        db.UpsertGames([new Game("G1", "2025-26", "Regular Season", new DateOnly(2026, 1, 5), Bos, Okc, 100, 98)]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private static object Act(string clock, int team, int person, string name, string type, string sub, string text, string home = "", string away = "", int period = 1) => new
    {
        clock, period, teamId = team, personId = person, playerName = name, actionType = type, subType = sub, description = text, scoreHome = home, scoreAway = away,
    };

    private static string Json(params object[] actions) => JsonSerializer.Serialize(new { game = new { actions } });

    private static IReadOnlyList<GamePlay> Plays(params object[] actions) => PlayParsing.FromV3(JsonDocument.Parse(Json(actions)).RootElement)!;

    [Theory]
    [InlineData("Made Shot", "Driving Layup Shot", "Tatum 4' Driving Layup (7 PTS)", "Tatum makes 4' driving layup")]
    [InlineData("Made Shot", "Cutting Layup Shot", "Tatum  Cutting Layup Shot (7 PTS)", "Tatum makes cutting layup")]
    [InlineData("Missed Shot", "Jump Shot", "MISS Tatum 25' 3PT Jump Shot", "Tatum misses 25' 3PT jump shot")]
    [InlineData("Free Throw", "Free Throw 1 of 2", "Tatum Free Throw 1 of 2 (3 PTS)", "Tatum makes free throw 1 of 2")]
    [InlineData("Free Throw", "Free Throw Technical", "MISS Tatum Free Throw Technical", "Tatum misses free throw technical")]
    [InlineData("Foul", "Shooting", "Tatum S.FOUL (P1.T1) (E.Malloy)", "Tatum shooting foul")]
    [InlineData("Turnover", "Out of Bounds - Bad Pass Turnover", "Tatum Out of Bounds - Bad Pass Turnover Turnover (P2.T7)", "Tatum turnover: out of bounds, bad pass")]
    [InlineData("", "", "Tatum STEAL (1 STL)", "Tatum steal")]
    [InlineData("", "", "Tatum BLOCK (1 BLK)", "Tatum block")]
    [InlineData("Violation", "Kicked Ball", "Tatum Violation:Kicked Ball (N.Green)", "Tatum violation: kicked ball")]
    [InlineData("Ejection", "Second Technical", "Tatum Ejection:Second Technical", "Tatum ejected")]
    [InlineData("Something new", "", "Tatum does a thing (1 NEW)", "Tatum does a thing")]
    public void A_players_play_reads_as_plain_words(string type, string sub, string text, string words)
    {
        var play = Assert.Single(Plays(Act("PT07M42.50S", Bos, 5, "Tatum", type, sub, text)));
        Assert.Equal(words, play.Text);
        Assert.Equal([5], play.Players);
        Assert.Equal("Q1 7:42", play.When);
        Assert.Equal(type == "Made Shot" || words.Contains("makes free"), play.Scored);
    }

    [Theory]
    [InlineData("Timeout", "Regular", "TRAIL BLAZERS Timeout: Regular (Full 1 Short 0)", "Trail Blazers timeout")]
    [InlineData("Timeout", "Coach Challenge", "Hawks Timeout: Coach Challenge (Reg.1 Short 0)", "Hawks coach's challenge")]
    [InlineData("Rebound", "Unknown", "HEAT Rebound", "Heat rebound")]
    [InlineData("Turnover", "Shot Clock Turnover", "76ERS Turnover: Shot Clock (T4)", "76ers turnover: shot clock")]
    [InlineData("Heave", "Team Field Goal Attempt", "LAKERS Heave", "Lakers miss a heave")]
    public void A_teams_play_has_the_team_and_no_player(string type, string sub, string text, string words)
    {
        var play = Assert.Single(Plays(Act("PT01M00.00S", 0, Bos, "", type, sub, text))); // the team's id comes as the person's
        Assert.Equal((words, Bos), (play.Text, play.TeamId));
        Assert.Empty(play.Players);
    }

    [Fact]
    public void Everyone_who_took_part_is_found_by_how_the_text_writes_them()
    {
        var plays = Plays(
            Act("PT11M00.00S", Okc, 1, "Williams", "Rebound", "Unknown", "Jal. Williams REBOUND (Off:0 Def:1)"),
            Act("PT10M50.00S", Okc, 2, "Williams", "Rebound", "Unknown", "Jay. Williams REBOUND (Off:1 Def:0)"),
            Act("PT10M40.00S", Okc, 3, "Topić", "Made Shot", "Jump Shot", "Topic 26' 3PT Jump Shot (3 PTS) (Jay. Williams 1 AST)", "0", "3"),
            Act("PT10M30.00S", Okc, 1, "Williams", "Made Shot", "Jump Shot", "Jal. Williams 10' Jump Shot (2 PTS) (Topic 1 AST)", "0", "5"),
            Act("PT10M20.00S", Bos, 5, "Tatum", "Made Shot", "Dunk Shot", "Tatum 1' Dunk (2 PTS) (Topic 9 AST)", "2", "5"), // no Topic in this team
            Act("PT10M00.00S", Okc, 1, "Williams", "Substitution", "", "SUB: Topic FOR Jal. Williams"),
            Act("PT09M00.00S", Bos, 5, "Tatum", "Jump Ball", "", "Jump Ball Tatum vs. Topic: Tip to Jay. Williams"),
            Act("PT08M00.00S", Bos, 6, "Yang", "Rebound", "Unknown", "Hansen REBOUND (Off:0 Def:1)"),
            Act("PT07M00.00S", Bos, 5, "Tatum", "Made Shot", "Dunk Shot", "Tatum 1' Dunk (4 PTS) (Hansen 1 AST)", "4", "5"));
        Assert.Equal(["Jal. Williams defensive rebound", "Jay. Williams offensive rebound", "Topić makes 26' 3PT jump shot (Jay. Williams assist)",
            "Jal. Williams makes 10' jump shot (Topić assist)", "Tatum makes 1' dunk (Topic assist)", "Topić in for Jal. Williams",
            "Jump ball: Tatum vs. Topić, tip to Jay. Williams", "Hansen defensive rebound", "Tatum makes 1' dunk (Hansen assist)"], plays.Select(p => p.Text));
        Assert.Equal([[1], [2], [3, 2], [1, 3], [5], [1, 3], [5, 3, 2], [6], [5, 6]], plays.Select(p => p.Players));
        Assert.Equal([(0, 0), (0, 0), (0, 3), (0, 5), (2, 5), (2, 5)], plays.Take(6).Select(p => (p.Home, p.Away))); // carried on between baskets
    }

    [Fact]
    public void Plays_are_in_game_order_and_empty_ones_are_left_out()
    {
        var plays = Plays(
            Act("PT12M00.00S", 0, 0, "", "period", "start", "Start of 2nd Period (3:38 PM EST)", period: 2),
            Act("PT00M00.00S", 0, 0, "", "period", "end", "End of 1st Period (3:34 PM EST)"),
            Act("PT12M00.00S", 0, 0, "", "period", "start", "Start of 1st Period (3:08 PM EST)"),
            Act("PT05M00.00S", 0, 0, "", "Instant Replay", "Support Ruling", "Instant Replay1st Period (3:34 PM EST)"),
            Act("PT04M00.00S", Bos, 5, "Tatum", "Jump Ball", "", " "),
            Act("soon", Bos, 5, "Tatum", "", "", "Tatum STEAL (1 STL)"),
            Act("PT05M00.00S", 0, 0, "", "period", "start", "Start of 1st OT (5:40 PM EST)", period: 5));
        Assert.Equal(["Start of Q1", "End of Q1", "Start of Q2", "Start of OT1"], plays.Select(p => p.Text));
        Assert.Null(PlayParsing.FromV3(JsonDocument.Parse("""{"resource":"playbyplay"}""").RootElement));
    }

    [Fact]
    public void Filters_go_together_and_a_players_plays_include_assists()
    {
        GamePlay[] plays =
        [
            new(1, 600, Bos, "a", true, 2, 0, [1, 2]), new(1, 500, Bos, "b", false, 2, 0, [2]), new(4, 30, Okc, "c", true, 2, 3, [3]), new(4, 20, Bos, "d", true, 4, 3, [2]),
        ];
        string Texts(PlayFilter f) => string.Concat(f.Apply(plays).Select(p => p.Text));
        Assert.Equal("abcd", Texts(new()));
        Assert.Equal("acd", Texts(new(ScoringOnly: true)));
        Assert.Equal("abd", Texts(new(PlayerId: 2)));
        Assert.Equal("ad", Texts(new(ScoringOnly: true, PlayerId: 2)));
        Assert.Equal("d", Texts(new(true, 2, 4)));
        Assert.Equal("", Texts(new(PlayerId: 3, Period: 1)));
    }

    private static readonly string Fetched = Json(
        Act("PT11M00.00S", Bos, 5, "Tatum", "Made Shot", "Dunk Shot", "Tatum 1' Dunk (2 PTS)", "2", "0"),
        Act("PT10M00.00S", Okc, 3, "Topić", "Missed Shot", "Jump Shot", "MISS Topic 10' Jump Shot"));

    private GameDetailsService Service() => new(_client, Open);

    [Fact]
    public async Task Plays_come_with_the_flow_in_one_request_and_are_kept()
    {
        _client.MapJsonText("playbyplayv3", Fetched);
        await Service().GetAsync("G1", CancellationToken.None);
        var plays = (await Service().GetPlaysAsync("G1")).Plays!;
        Assert.Equal(["Tatum makes 1' dunk", "Topić misses 10' jump shot"], plays.Select(p => p.Text));
        Assert.Equal([5], plays[0].Players);
        Assert.Equal(1, _client.JsonCallCount("playbyplayv3"));
    }

    [Fact]
    public async Task A_flow_stored_before_plays_were_kept_asks_once_more()
    {
        using (var db = Open())
            db.SaveFlowJson("G1", GameFlowJson.Serialize(new GameFlow([new(1, 0, "12:00", 0, 0), new(1, 60, "11:00", 2, 0)], 4)), DateTimeOffset.UtcNow);
        _client.ThrowWhen = _ => new NbaApiException("no route", null, new HttpRequestException("no route"));
        var vm = new GameViewModel(Open, Service());
        vm.Load("G1");
        Assert.True(vm.PlaysLoading);
        await vm.LastLoad!;
        Assert.False(vm.PlaysLoading);
        Assert.Equal(GameViewModel.PlaysOffline, vm.PlaysMessage);
        Assert.NotNull(vm.Flow);

        _client.ThrowWhen = null;
        _client.MapJsonText("playbyplayv3", Fetched);
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Equal(2, vm.Plays.Count);
        Assert.Null(vm.PlaysMessage);
        var calls = _client.JsonCallCount("playbyplayv3");
        vm.Load("G1");
        await vm.LastLoad!;
        Assert.Equal(2, vm.Plays.Count);
        Assert.Equal(calls, _client.JsonCallCount("playbyplayv3"));
    }

    [Fact]
    public void Stored_plays_that_cant_be_read_count_as_none()
    {
        Assert.Null(PlaysBlob.Read([1, 2, 3]));
        GamePlay[] plays = [new(5, 12, Okc, "Topić makes “it”", true, 101, 99, [3, 1])];
        Assert.Equal(plays, PlaysBlob.Read(PlaysBlob.Write(plays))!);
    }

    [Fact]
    public void Espns_plays_keep_their_words_and_their_players()
    {
        using var doc = JsonDocument.Parse("""
            {"header":{"id":"77","competitions":[{"status":{"displayClock":"4:21","period":1,"type":{"name":"STATUS_IN_PROGRESS","state":"in","completed":false}},
              "competitors":[{"id":"2","homeAway":"home","score":"3"},{"id":"13","homeAway":"away","score":"0"}]}]},
             "plays":[
              {"text":"Julian Champagnie makes 25-foot\n three point jumper (Stephon Castle assists)","scoringPlay":true,"period":{"number":1},"clock":{"displayValue":"11:40"},"homeScore":3,"awayScore":0,
               "team":{"id":"2"},"participants":[{"athlete":{"id":"900"}},{"athlete":{"id":"901"}}]},
              {"text":"End of the 1st Quarter","scoringPlay":false,"period":{"number":1},"clock":{"displayValue":"0.0"},"homeScore":3,"awayScore":0},
              {"text":"Wizards Full timeout","scoringPlay":false,"period":{"number":1},"clock":{"displayValue":"0.0"},"homeScore":3,"awayScore":0},
              {"scoringPlay":false,"period":{"number":1},"clock":{"displayValue":"0.0"},"homeScore":3,"awayScore":0}]}
            """);
        var plays = EspnSummary.Parse(doc.RootElement)!.Plays;
        Assert.Equal(3, plays.Count);
        Assert.Equal(["900", "901"], plays[0].PlayerIds);
        Assert.Equal(new GamePlay(1, 700, Bos, "Julian Champagnie makes 25-foot three point jumper (Stephon Castle assists)", true, 3, 0, []), plays[0].Play);
        Assert.Equal((0, false), (plays[1].Play.TeamId, plays[1].Play.Scored));
        Assert.Equal("Wizards timeout", plays[2].Play.Text);
    }

    [Fact]
    public void Old_games_with_nil_nil_beside_every_other_play_keep_their_score()
    {
        var plays = Plays(
            Act("PT11M00.00S", Bos, 5, "Tatum", "Made Shot", "Layup", "Tatum 4' Layup (2 PTS)", "2", "0"),
            Act("PT10M40.00S", Bos, 5, "Tatum", "Missed Shot", "Layup", "MISS Tatum 4' Layup", "0", "0"),
            Act("PT10M30.00S", Bos, 5, "Tatum", "", "", "Tatum STEAL (1 STL)", "0", "0"));
        Assert.Equal(3, plays.Count);
        Assert.All(plays, p => Assert.Equal((2, 0), (p.Home, p.Away)));
    }
}
