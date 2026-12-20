using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Nba;

namespace Pivot.Core.Tests;

public class GameFlowParsingTests
{
    private const int Lal = 1610612747, Bos = 1610612738;

    private static string Text(string fixture) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));

    private static JsonElement Json(string fixture) => JsonDocument.Parse(Text(fixture)).RootElement.Clone();

    private static StatsTable Table(string fixture, string name) =>
        NbaStatsClient.Parse("test", "application/json", Text(fixture)).Single(t => t.Name == name);

    private static StatsTable PbpV2(params object?[][] rows)
    {
        var headers = new[] { "EVENTNUM", "PERIOD", "PCTIMESTRING", "SCORE" };
        var json = JsonSerializer.Serialize(new { resultSets = new[] { new { name = "PlayByPlay", headers, rowSet = rows } } });
        return NbaStatsClient.Parse("test", "application/json", json).Single();
    }

    private static readonly (int P, int E, string C, int H, int A)[] Expected =
    {
        (1, 0, "12:00", 0, 0), (1, 60, "11:00", 2, 0), (1, 100, "10:20", 2, 3),
        (2, 978, "7:42", 4, 3), (2, 1140, "5:00", 4, 5),
        (3, 1610, "9:10", 7, 5),
        (4, 2760, "2:00", 9, 8), (4, 2875, "0:05", 9, 9),
        (5, 2930, "4:10", 9, 11), (5, 3120, "1:00", 12, 11),
    };

    private static void AssertExpected(GameFlow flow) =>
        Assert.Equal(Expected, flow.Points.Select(p => (p.Period, p.Elapsed, p.Clock, p.Home, p.Away)));

    [Fact]
    public void V3_carries_score_forward_over_blank_actions()
    {
        var flow = GameFlowParsing.FromV3(Json("playbyplayv3.json"));

        Assert.NotNull(flow);
        // Blank actions (jump ball, misses, period starts/ends) must not reset the score to 0-0,
        // and the out-of-order actions and the clockless action must not disturb the result.
        AssertExpected(flow);
        Assert.Equal(5, flow.Periods);
    }

    [Fact]
    public void V2_score_is_visitor_first()
    {
        var single = GameFlowParsing.FromV2(PbpV2(new object?[] { 1, 1, "7:42", "98 - 102" }));
        Assert.NotNull(single);
        var p = single.Points.Last();
        Assert.Equal(102, p.Home);
        Assert.Equal(98, p.Away);

        var flow = GameFlowParsing.FromV2(Table("playbyplayv2.json", "PlayByPlay"));
        Assert.NotNull(flow);
        AssertExpected(flow); // same game as the v3 fixture
        Assert.Equal(5, flow.Periods);
    }

    [Fact]
    public void Overtime_uses_300_seconds_and_labels_ot()
    {
        Assert.Equal(720, Clock.PeriodLength(4));
        Assert.Equal(300, Clock.PeriodLength(5));
        Assert.Equal(300, Clock.PeriodLength(7));
        Assert.Equal(2880, Clock.Elapsed(5, 300));
        Assert.Equal(3180, Clock.Elapsed(5, 0));
        Assert.Equal(3180, Clock.Elapsed(6, 300));
        Assert.Equal(new[] { "Q1", "Q4", "OT1", "OT2" },
            new[] { Clock.PeriodLabel(1), Clock.PeriodLabel(4), Clock.PeriodLabel(5), Clock.PeriodLabel(6) });

        var flow = GameFlowParsing.FromV3(Json("playbyplayv3.json"))!;
        Assert.Equal(2930, flow.Points.First(p => p.Period == 5).Elapsed); // 4:10 left in OT1
    }

    [Fact]
    public void Only_score_changes_become_points_and_first_is_zero_zero()
    {
        var flow = GameFlowParsing.FromV3(Json("playbyplayv3.json"))!;

        var first = flow.Points[0];
        Assert.Equal((1, 0, "12:00", 0, 0), (first.Period, first.Elapsed, first.Clock, first.Home, first.Away));
        // Many more actions in the fixture, but only 9 score changes + the opening point.
        Assert.Equal(10, flow.Points.Count);
        for (var i = 1; i < flow.Points.Count; i++)
            Assert.NotEqual((flow.Points[i - 1].Home, flow.Points[i - 1].Away), (flow.Points[i].Home, flow.Points[i].Away));
        var last = flow.Points[^1];
        Assert.Equal((12, 11), (last.Home, last.Away));
    }

    [Fact]
    public void Later_lower_score_is_recorded()
    {
        var flow = GameFlowParsing.FromV2(PbpV2(
            new object?[] { 1, 1, "10:00", "0 - 2" },
            new object?[] { 2, 1, "9:00", "0 - 1" },
            new object?[] { 3, 1, "8:00", "3 - 2" }))!;

        Assert.Equal(new[] { (0, 0), (2, 0), (1, 0), (2, 3) }, flow.Points.Select(p => (p.Home, p.Away)));
    }

    [Fact]
    public void Empty_actions_give_null()
    {
        Assert.Null(GameFlowParsing.FromV3(JsonDocument.Parse("""{"game":{"gameId":"1","actions":[]}}""").RootElement));
        Assert.Null(GameFlowParsing.FromV3(JsonDocument.Parse("{}").RootElement));
        Assert.Null(GameFlowParsing.FromV3(JsonDocument.Parse("""{"game":{"actions":[{"actionNumber":1,"period":1}]}}""").RootElement));
        Assert.Null(GameFlowParsing.FromV2(PbpV2()));
        Assert.Null(GameFlowParsing.FromV2(PbpV2(new object?[] { 1, 1, "10:00", null }, new object?[] { 2, 1, "9:00", null })));
    }

    [Fact]
    public void Starters_from_v3_and_v2()
    {
        var v3 = GameFlowParsing.StartersFromV3(Json("boxscoretraditionalv3.json"));

        Assert.Equal(14, v3.Count);
        Assert.Equal(new StarterInfo(2544, Lal, true, "F"), v3.Single(s => s.PlayerId == 2544));
        Assert.Equal(new StarterInfo(1630560, Lal, false, ""), v3.Single(s => s.PlayerId == 1630560));
        Assert.Equal(new StarterInfo(1627759, Bos, true, "G"), v3.Single(s => s.PlayerId == 1627759));
        Assert.Equal(5, v3.Count(s => s.Starter && s.TeamId == Lal));
        Assert.Equal(5, v3.Count(s => s.Starter && s.TeamId == Bos));

        var v2 = GameFlowParsing.StartersFromV2(Table("boxscoretraditionalv2.json", "PlayerStats"));

        Assert.Equal(9, v2.Count);
        Assert.Equal(new StarterInfo(1629029, Lal, true, "C"), v2.Single(s => s.PlayerId == 1629029));
        Assert.Equal(new StarterInfo(1630560, Lal, false, ""), v2.Single(s => s.PlayerId == 1630560));
        Assert.Equal(new StarterInfo(1631111, Lal, false, ""), v2.Single(s => s.PlayerId == 1631111)); // null position
        Assert.Equal(new StarterInfo(201950, Bos, true, "G"), v2.Single(s => s.PlayerId == 201950));
    }

    [Fact]
    public void Starters_from_odd_input_are_empty()
    {
        Assert.Empty(GameFlowParsing.StartersFromV3(JsonDocument.Parse("{}").RootElement));
    }

    [Fact]
    public void Flow_json_round_trips()
    {
        var flow = GameFlowParsing.FromV3(Json("playbyplayv3.json"))!;

        var text = GameFlowJson.Serialize(flow);
        Assert.StartsWith("""{"periods":5,"points":[[1,0,"12:00",0,0],""", text);

        var back = GameFlowJson.Deserialize(text);
        Assert.NotNull(back);
        Assert.Equal(flow.Periods, back.Periods);
        Assert.Equal(flow.Points, back.Points);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"periods":"x","points":[]}""")]
    [InlineData("""{"periods":4,"points":[[1,2,3]]}""")]
    [InlineData("""{"periods":4,"points":[["a",0,"12:00",0,0]]}""")]
    [InlineData("""{"periods":4,"points":[]}""")]
    [InlineData("""{"periods":0,"points":[[1,0,"12:00",0,0]]}""")]
    public void Malformed_flow_json_gives_null(string text) => Assert.Null(GameFlowJson.Deserialize(text));
}
