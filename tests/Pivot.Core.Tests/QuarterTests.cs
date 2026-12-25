using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Quarters;
using Pivot.Core.StatSearch;
using Pivot.Core.Tests.Fakes;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>Quarters and halves in search: the wording, the numbers, and fetching them.</summary>
public sealed class QuarterTests : IDisposable
{
    private const int Lal = 1610612747, Bos = 1610612738, LeBron = 2544, Steph = 201939;
    private static readonly DateOnly Today = new(2026, 12, 21);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-quarters-{Guid.NewGuid():N}.db");
    private readonly FakeStatsClient _client = new();
    private readonly Clock _clock = new();

    public QuarterTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons(new[] { "1995-96", "2025-26", "2026-27" }.SelectMany(s => new TeamSeason[] { new(Lal, s, "", "Los Angeles Lakers", "LAL"), new(Bos, s, "", "Boston Celtics", "BOS") }).ToList());
        db.UpsertPlayers([new(LeBron, "LeBron James", 2003, 2026), new(Steph, "Stephen Curry", 2009, 2026), new(9, "Michael Jordan", 1984, 2002)]);
        db.UpsertGames([
            new("A", "2026-27", "Regular Season", new(2026, 12, 5), Lal, Bos, 120, 110), new("B", "2026-27", "Regular Season", new(2026, 12, 10), Bos, Lal, 101, 99),
            new("C", "2025-26", "Playoffs", new(2026, 5, 1), Lal, Bos, 100, 80), new("O", "1995-96", "Regular Season", new(1996, 1, 5), Lal, Bos, 100, 80),
        ]);
    }

    public void Dispose() => File.Delete(_path);

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private QuarterStatsService Service() => new(_client, Open, () => Today, _clock, TimeSpan.Zero);

    private static PlayerGameLine Line(string game, int player, int team, int pts, int reb = 0, double min = 6, int plus = 0) =>
        new(game, player, team, min, pts, reb, 0, reb, 1, 0, 0, 0, 0, pts / 2, pts, 0, 0, pts % 2, pts % 2, plus);

    private static TeamGameLine Team(string game, int team, int pts, int allowed) => new(game, team, false, true, pts, 10, 2, 8, 5, 1, 1, 3, 4, 10, 20, 2, 5, 3, 4, pts - allowed);

    /// <summary>LeBron has 10, 2, 5 and 13 points in the quarters of A, and Steph 4, 12, 0 and 9 with 6 in overtime.</summary>
    private void Store()
    {
        using var db = Open();
        int[] lebron = [10, 2, 5, 13], steph = [4, 12, 0, 9, 6], home = [30, 30, 30, 30], away = [20, 30, 35, 25];
        var all = new List<IReadOnlyList<PlayerGameLine>>();
        var teams = new List<IReadOnlyList<TeamGameLine>>();
        for (var q = 1; q <= 5; q++)
        {
            var players = new List<PlayerGameLine> { Line("A", Steph, Bos, steph[q - 1], reb: q) };
            if (q < 5) players.AddRange([Line("A", LeBron, Lal, lebron[q - 1], reb: 3), Line("B", LeBron, Lal, 2 * q), Line("C", LeBron, Lal, 20 + q)]);
            all.Add(players);
            teams.Add(q == 5 ? [] : [Team("A", Lal, home[q - 1], away[q - 1]), Team("A", Bos, away[q - 1], home[q - 1])]);
        }
        db.SaveQuarters(all, teams);
    }

    private (StatParse Read, StatResult Result) Ask(string text)
    {
        using var db = Open();
        var read = StatQueryParser.Parse(db, text, Today);
        return (read, StatQueryRunner.Run(db, read.Query));
    }

    // ---- Wording ----

    [Theory]
    [InlineData("most points in a 4th quarter", StatPart.FourthQuarter, StatShow.Games, "")]
    [InlineData("most points in a quarter", StatPart.AnyQuarter, StatShow.Games, "")]
    [InlineData("most points in a qarter", StatPart.AnyQuarter, StatShow.Games, "")]
    [InlineData("most points in a half of all time", StatPart.AnyHalf, StatShow.Games, "")]
    [InlineData("most points in the fourth quarter this season", StatPart.FourthQuarter, StatShow.Totals, "")]
    [InlineData("20 point quarters", StatPart.AnyQuarter, StatShow.Games, "At least 20 points")]
    [InlineData("30+ points in the first half", StatPart.FirstHalf, StatShow.Games, "At least 30 points")]
    [InlineData("30 point halves", StatPart.AnyHalf, StatShow.Games, "At least 30 points")]
    [InlineData("players averaging 8 points in the 4th quarter", StatPart.FourthQuarter, StatShow.Averages, "At least 8 points")]
    [InlineData("most 20 point 3rd quarters since 2020", StatPart.ThirdQuarter, StatShow.Counts, "At least 20 points")]
    [InlineData("lebron q4 points per game", StatPart.FourthQuarter, StatShow.Averages, "")]
    [InlineData("most threes in overtime", StatPart.Overtime, StatShow.Totals, "")]
    [InlineData("10 points in ot", StatPart.Overtime, StatShow.Games, "At least 10 points")]
    [InlineData("best second half performances", StatPart.SecondHalf, StatShow.Games, "")]
    [InlineData("points in the 4th quarter of his last 10 games lebron", StatPart.FourthQuarter, StatShow.Games, "")]
    [InlineData("teams that scored 45 points in a quarter", StatPart.AnyQuarter, StatShow.Games, "At least 45 points")]
    public void APartOfTheGame_IsRead(string text, StatPart part, StatShow show, string limits)
    {
        var read = Ask(text).Read;
        Assert.Empty(read.Unread);
        Assert.Equal((part, show, limits), (read.Query.Part, read.Query.Show, string.Join(" & ", read.Query.Conditions.Select(StatNames.Describe))));
        Assert.NotEqual(StatNames.Score, read.Query.Sort);
    }

    [Theory]
    [InlineData("most points in the quarterfinals")]
    [InlineData("most points in the first round")]
    [InlineData("most points in the second half of the season")]
    [InlineData("most points in an overtime game")]
    [InlineData("most points in the first half of 2015")]
    public void OtherQuartersAndHalves_AreNotPartsOfAGame(string text) => Assert.Null(Ask(text).Read.Query.Part);

    [Fact]
    public void HalfASeason_IsNotUnderstood_AndSaysWhatIs()
    {
        var read = Ask("most points in the second half of the season").Read;
        Assert.Equal(["second", "half"], read.Unread);
        Assert.Contains("half of a game", Assert.Single(read.Missing));
    }

    [Fact]
    public void FortyInAQuarter_IsATeamsScore_AndThirtyAPlayers()
    {
        Assert.True(Ask("40 points in a quarter").Read.Query.Teams);
        Assert.False(Ask("30 points in a quarter").Read.Query.Teams);
        Assert.False(Ask("50 points in a half").Read.Query.Teams);
    }

    [Fact]
    public void Chips_NameThePart_AndTakeItOut()
    {
        var q = Ask("most 20 point quarters").Read.Query;
        var chips = StatChips.For(q, 3);
        Assert.Equal("Most matching quarters", chips[0].Text);
        Assert.Contains(chips, c => c.Text == "At least 3 quarters");
        Assert.Null(chips.Single(c => c.Text == "Single quarters").Without!.Part);
        Assert.Contains(StatChips.For(Ask("lebron 4th quarter").Read.Query), c => c.Text == "4th quarter");
        Assert.Equal("Quarters and halves start in 1996-97", StatChips.Note(Ask("most points in a quarter of all time").Read.Query));
        Assert.Equal("", StatChips.Note(Ask("most points in a quarter").Read.Query));
    }

    // ---- Numbers ----

    private static string Rows(StatResult r, string stat = "PTS") => string.Join(", ", r.Rows.Select(x => $"{x.Name.Split(' ')[^1]} {x.Values[stat]:0.##}{(x.Part.Length > 0 ? " " + x.Part : "")}"));

    [Fact]
    public void OneQuarter()
    {
        Store();
        Assert.Equal("James 13, Curry 9, James 8", Rows(Ask("most points in a 4th quarter").Result));
        Assert.Equal("James 21, Curry 9", Rows(Ask("most points in the 4th quarter").Result));
        Assert.Equal("James 10.5", Rows(Ask("lebron 4th quarter averages this season").Result));
        Assert.Equal("Curry 6", Rows(Ask("5 points in overtime").Result));
        var top = Ask("most points in a 4th quarter").Result;
        Assert.DoesNotContain(StatNames.Score, top.Columns);
        Assert.Equal((6.0, 120, 110), (top.Rows[0].Values["MIN"]!.Value, top.Rows[0].TeamPts, top.Rows[0].OpponentPts));
    }

    [Fact]
    public void EveryQuarter_CountsByItself()
    {
        Store();
        var r = Ask("over 9 points in a quarter").Result;
        Assert.Equal("James 13 4th quarter, Curry 12 2nd quarter, James 10 1st quarter", Rows(r));
        Assert.Equal("3 quarters by 2 players", StatChips.Count(Ask("over 9 points in a quarter").Read.Query, r));
        Assert.Equal("James 2, Curry 1", Rows(Ask("most 10 point quarters").Result, StatNames.Games));
        // Overtime isn't a quarter, and the last game's four are all there.
        Assert.Equal(4, Ask("lebron points in a quarter in his last 1 games").Result.Total);
    }

    [Fact]
    public void Halves_AddTheirQuarters_WithoutOvertime()
    {
        Store();
        Assert.Equal("James 18, James 14, Curry 9", Rows(Ask("most points in a 2nd half").Result));
        Assert.Equal("James 18 2nd half, Curry 16 1st half", Rows(Ask("over 15 points in a half").Result));
        var half = Ask("most points in a 2nd half").Result.Rows[0];
        Assert.Equal((12.0, 6.0), (half.Values["MIN"]!.Value, half.Values["REB"]!.Value));
        Assert.Equal("James 47", Rows(Ask("lebron points in a 2nd half in the 2026 playoffs").Result));
    }

    [Fact]
    public void Teams_AndWhatTheyAllowed()
    {
        Store();
        var r = Ask("teams with the most points in a quarter").Result;
        Assert.Equal(("Boston Celtics", 35.0, "3rd quarter"), (r.Rows[0].Name, r.Rows[0].Values["PTS"]!.Value, r.Rows[0].Part));
        Assert.Equal(30.0, r.Rows[0].Values[StatNames.OppPts]);
        Assert.Equal("Lakers 60", Rows(Ask("teams with over 55 points in the first half").Result));
    }

    // ---- Fetching ----

    private static StatsTable Table(params (string Game, int Id, int Points)[] rows) => new("Logs",
        ["GAME_ID", "PLAYER_ID", "TEAM_ID", "WL", "MIN", "PTS", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "PLUS_MINUS"],
        rows.Select(r => JsonSerializer.Deserialize<JsonElement[]>($"[\"{r.Game}\",{r.Id},{(r.Id >= Bos ? r.Id : Lal)},\"W\",8.5,{r.Points},1,0,1,0,0,0,0.0,0,1,2,0,0,0,0,3.0]"
            .Replace("0.0,0,1,2", r.Id >= Bos ? "0.0,0,1,2" : "0,0,1,2").Replace("3.0]", r.Id >= Bos ? "3.0]" : "3]"))!).ToList());

    private void Answer(string season, params string[] games) => _client.TablesWhen = c => c.Season != season && season != "*" ? [Table()]
        : c.Endpoint == "playergamelogs" ? [Table(games.Select(g => (g, LeBron, 7)).ToArray())] : [Table(games.Select(g => (g, Lal, 31)).ToArray())];

    [Fact]
    public async Task ASeason_IsTenRequests_AndOnlyItsOwnFinishedGames()
    {
        Answer("2026-27", "A", "B", "PRE");
        var service = Service();
        using var db = Open();
        Assert.Equal(["2026-27"], service.Lacking(db, ["2026-27"]));
        Assert.True(await service.Fetch(["2026-27"])[0]);
        Assert.Equal(10, _client.Calls.Count);
        Assert.Equal(["1", "2", "3", "4", "0"], _client.Calls.Where(c => c.Endpoint == "teamgamelogs").Select(c => c.Parameters["Period"]));
        Assert.Equal("Overtime", _client.Calls[^1].Parameters["GameSegment"]);
        Assert.Equal(["A", "B"], db.Query("SELECT DISTINCT game_id FROM player_quarters ORDER BY 1", [], r => r.GetString(0)));
        Assert.Equal((510L, 3L), db.Query("SELECT p.sec1, t.plus_minus1 FROM player_quarters p JOIN team_quarters t USING (game_id) LIMIT 1", [], r => (r.GetInt64(0), r.GetInt64(1)))[0]);
        Assert.Empty(service.Lacking(db, ["2026-27"]));
    }

    [Fact]
    public async Task NewGames_AreAddedFromTheirDayOn()
    {
        Answer("2026-27", "A", "B");
        var service = Service();
        await service.RefreshAsync();
        Assert.Empty(_client.Calls); // nobody has searched quarters yet
        await service.Fetch(["2026-27"])[0];
        using var db = Open();
        db.UpsertGames([new("N", "2026-27", "Regular Season", new(2026, 12, 20), Lal, Bos, 90, 80)]);
        _client.Calls.Clear();
        await service.RefreshAsync();
        Assert.Empty(_client.Calls); // just looked
        _clock.Now = _clock.Now.AddHours(1);
        Answer("2026-27", "N");
        await service.RefreshAsync();
        Assert.Equal((10, "12/20/2026"), (_client.Calls.Count, _client.Calls[0].Parameters["DateFrom"]));
        Assert.Equal(3, db.Query("SELECT DISTINCT game_id FROM team_quarters", [], r => r.GetString(0)).Count);
        _clock.Now = _clock.Now.AddHours(1);
        Assert.Empty(service.Lacking(db, ["2026-27"]));
    }

    [Fact]
    public async Task ALineWithoutAPlayer_IsLeftOut()
    {
        Answer("*", "A");
        var answer = _client.TablesWhen!;
        _client.TablesWhen = c => c.Endpoint != "playergamelogs" ? answer(c)
            : [Table(("A", LeBron, 7), ("B", 0, 0)) is var t ? new StatsTable("Logs", t.Headers, t.Rows.Select((r, i) => i == 0 ? r : [r[0], default, .. r[2..]]).ToList()) : t];
        Assert.True(await Service().Fetch(["2026-27"])[0]);
        using var db = Open();
        Assert.Single(db.Query("SELECT 1 FROM player_quarters", [], r => r.GetInt32(0)));
    }

    [Fact]
    public async Task OneBadSeason_DoesNotEndTheRest()
    {
        Answer("*", "A", "C");
        _client.ThrowForSeason["2026-27"] = new NbaApiException("odd");
        Assert.Equal("False True", string.Join(" ", await Task.WhenAll(Service().Fetch(["2026-27", "2025-26"]))));
    }

    [Fact]
    public async Task AFailure_StoresNothing_AndTwoEndTheRest()
    {
        Answer("*", "A", "C");
        _client.ThrowWhen = c => c.Endpoint == "teamgamelogs" && c.Parameters["Period"] == "3" ? new HttpRequestException("offline") : null;
        var service = Service();
        Assert.Equal("False False", string.Join(" ", await Task.WhenAll(service.Fetch(["2026-27", "2025-26"]))));
        using var db = Open();
        Assert.Equal(2, service.Lacking(db, ["2026-27", "2025-26"]).Count);
        Assert.Empty(db.Query("SELECT 1 FROM player_quarters", [], r => r.GetInt32(0)));
        _client.ThrowWhen = null;
        Assert.Equal("True True", string.Join(" ", await Task.WhenAll(service.Fetch(["2026-27", "2025-26"])))); // and asking again works
    }

    [Fact]
    public async Task AnEmptySeason_IsNotTakenForAnAnswer()
    {
        _client.TablesWhen = _ => [Table()];
        Assert.False(await Service().Fetch(["2026-27"])[0]);
    }

    [Theory]
    [InlineData("most points in a quarter", "2026-27")]
    [InlineData("most points in a quarter of all time", "2026-27 2025-26")]
    [InlineData("most points in a quarter last season", "2025-26")]
    [InlineData("michael jordan quarters", "")] // his seasons here are too old or not stored
    [InlineData("lebron points in a quarter in may 2026", "2025-26")]
    public void OnlyTheSeasonsAsked_AreNeeded(string text, string seasons)
    {
        using var db = Open();
        Assert.Equal(seasons, string.Join(' ', QuarterStatsService.SeasonsOf(db, StatQueryParser.Parse(db, text, Today).Query)));
    }

    [Fact]
    public async Task TheSearchPage_FillsIn_SeasonBySeason()
    {
        Answer("*", "A", "B", "C");
        var notes = new List<string>();
        var vm = new StatSearchViewModel(Open, () => Today, a => a(), new NoModel(), quarters: Service());
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.QuartersNote)) notes.Add(vm.QuartersNote); };
        await vm.Ask("most points in a quarter of all time");
        Assert.Contains("Getting quarters from NBA.com: 0 of 2 seasons so far, the newest first.", notes);
        Assert.Contains("Getting quarters from NBA.com: 1 of 2 seasons so far, the newest first.", notes);
        Assert.Equal((12, "", false), (vm.Result!.Total, vm.QuartersNote, vm.Loading));
        _client.Calls.Clear();
        await vm.Ask("most points in a 4th quarter");
        Assert.Equal((2, 0), (vm.Result!.Total, _client.Calls.Count));
    }

    [Fact]
    public async Task Offline_TheSearchPageSaysSo()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        var vm = new StatSearchViewModel(Open, () => Today, a => a(), new NoModel(), quarters: Service());
        await vm.Ask("most points in a quarter of all time");
        Assert.Equal("Couldn't get the quarters of 2 seasons from NBA.com. Search again to retry.", vm.QuartersNote);
        Assert.Null(vm.Error);
        await vm.Ask("most points in a game");
        Assert.Equal("", vm.QuartersNote);
    }

    private sealed class NoModel : ILocalModel
    {
        public LocalModelState State => LocalModelState.Unavailable;
        public Task<bool> SetUpAsync(CancellationToken ct) => Task.FromResult(false);
        public void Prepare() { }
        public Task<string?> AskAsync(string prompt, CancellationToken ct) => Task.FromResult<string?>(null);
    }
}
