using Pivot.Core.Data;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class StatSearchViewModelTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 21);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-statsearch-{Guid.NewGuid():N}.db");
    private readonly FakeModel _model = new();

    private sealed class FakeModel : ILocalModel
    {
        public LocalModelState State { get; set; } = LocalModelState.Unavailable;
        public string? Answer { get; set; }
        public Exception? Fault { get; set; }
        public int Asked { get; private set; }
        public void Prepare() { }
        public Task<bool> SetUpAsync(CancellationToken ct) { State = LocalModelState.Ready; return Task.FromResult(true); }
        public Task<string?> AskAsync(string prompt, string schema, CancellationToken ct)
        {
            Asked++;
            return Fault is null ? Task.FromResult(Answer) : Task.FromException<string?>(Fault);
        }
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private StatSearchViewModel Create()
    {
        using (var db = Open())
        {
            db.Migrate();
            db.UpsertTeamSeasons([new(1610612747, "2026-27", "", "Los Angeles Lakers", "LAL"), new(1610612738, "2026-27", "", "Boston Celtics", "BOS")]);
            db.UpsertPlayers([new(2544, "LeBron James", 2003, 2026)]);
            db.UpsertGames([new Game("A", "2026-27", "Regular Season", new(2026, 12, 5), 1610612747, 1610612738, 120, 110)]);
            db.UpsertPlayerGameLines([new PlayerGameLine("A", 2544, 1610612747, 35, 28, 10, 2, 8, 10, 1, 1, 0, 2, 10, 14, 3, 5, 5, 6, 8)]);
        }
        return new StatSearchViewModel(Open, () => Today, a => a(), _model);
    }

    private static string Form(string conditions = "[]", string player = "", string period = "", string place = "any") =>
        $$"""{"subject":"players","list":"single_games","conditions":{{conditions}},"special":"none","period":"{{period}}","playoffs_only":false,"player":"{{player}}","team":"","opponent":"","place":"{{place}}","result":"any","sort_by":"none","sort_order":"highest_first"}""";

    public void Dispose() => File.Delete(_path);

    [Fact]
    public async Task AnUnderstoodQuestion_NeverAsksTheModel()
    {
        _model.State = LocalModelState.Ready;
        var vm = Create();
        await vm.Ask("  players under 30 points this month ");
        Assert.Equal((0, false, "", "1 game by 1 player"), (_model.Asked, vm.Loading, vm.Unread, vm.CountText));
        Assert.Equal(["Player games", "Under 30 points", "This month"], vm.Chips.Select(c => c.Text));
        Assert.Equal("players under 30 points this month", vm.Question);
    }

    [Fact]
    public async Task LeftoverWords_AskTheModel_WhichOnlyFillsGaps()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = Form("""[{"stat":"points","comparison":"at_least","value":99},{"stat":"turnovers","comparison":"exactly","value":0}]""", period: "last month");
        var vm = Create();
        await vm.Ask("over 20 points with a squeaky clean sheet this month");
        Assert.Equal((1, StatReading.Model), (_model.Asked, vm.Reading));
        Assert.Equal(["Player games", "Over 20 points", "No turnovers", "This month"], vm.Chips.Select(c => c.Text));
    }

    [Fact]
    public async Task AQuestionTheParserCannotRead_UsesTheModelsForm()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = Form("""[{"stat":"true_shooting_percent","comparison":"more_than","value":0.7}]""", player: "Lebron James", place: "home");
        var vm = Create();
        await vm.Ask("lebrn jamez flamethrower hosting");
        Assert.Equal(StatReading.Model, vm.Reading);
        Assert.Equal(["Player games", "LeBron James", "Over 70% true shooting", "Home games", "This season"], vm.Chips.Select(c => c.Text));
        Assert.Equal("1 game", vm.CountText);
    }

    [Fact]
    public async Task ANumberTheModelPlaced_IsNotListedAsLeftOut()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = Form("""[{"stat":"points","comparison":"at_least","value":40}]""");
        var vm = Create();
        await vm.Ask("cooked for forty this season");
        Assert.Contains(vm.Chips, c => c.Text == "At least 40 points");
        Assert.Equal((StatReading.Model, "cooked"), (vm.Reading, vm.Unread));
    }

    [Fact]
    public async Task WhatTheQuestionGivesNoReasonFor_IsNotTakenFromTheModel()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = Form("""[{"stat":"three_point_percent","comparison":"at_least","value":0},{"stat":"points","comparison":"at_least","value":30}]""",
            player: "LeBron James", place: "home");
        var vm = Create();
        await vm.Ask("big men lights out from deep this month");
        Assert.DoesNotContain(vm.Chips, c => c.Text is "LeBron James" or "Home games" or "At least 30 points" || c.Text.Contains("0% three"));
        Assert.Equal((StatReading.Words, "big, lights, out"), (vm.Reading, vm.Unread));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"conditions":[{"stat":"DROP TABLE","comparison":"at_least","value":1}],"player":"x\"; DROP"}""")]
    [InlineData("""{"conditions":"no","player":5}""")]
    public async Task AUselessAnswer_LeavesThePlainReading(string? answer)
    {
        (_model.State, _model.Answer) = (LocalModelState.Ready, answer);
        var vm = Create();
        await vm.Ask("lefties with 20 points");
        Assert.Equal((StatReading.Words, "lefties", false), (vm.Reading, vm.Unread, vm.NotUnderstood));
        Assert.NotNull(vm.Result);
        await vm.Ask("weather");
        Assert.True(vm.NotUnderstood);
        Assert.Null(vm.Result);
    }

    [Fact]
    public async Task AFailingModel_IsNotAnError()
    {
        (_model.State, _model.Fault) = (LocalModelState.Ready, new InvalidOperationException("busy"));
        var vm = Create();
        await vm.Ask("lefties with 20 points");
        Assert.Null(vm.Error);
        Assert.Single(vm.Result!.Rows);
    }

    [Fact]
    public async Task SetUp_IsOffered_ThenReadsAgain()
    {
        _model.State = LocalModelState.NeedsSetup;
        _model.Answer = Form("""[{"stat":"points","comparison":"at_least","value":20}]""");
        var vm = Create();
        await vm.Ask("buckets galore");
        Assert.True(vm.OfferModel && vm.NotUnderstood);
        await vm.SetUpModel();
        Assert.False(vm.OfferModel || vm.NotUnderstood);
        Assert.Single(vm.Result!.Rows);
    }

    [Fact]
    public async Task RemovingAChip_AndSorting()
    {
        var vm = Create();
        await vm.Ask("over 60 points this month");
        Assert.Equal("0 games", vm.CountText);
        await vm.Change(vm.Chips.Single(c => c.Text == "Over 60 points").Without!);
        Assert.Equal(1, vm.Result!.Total);
        await vm.SortBy("AST");
        Assert.Equal(("AST", true), (vm.Query!.Sort, vm.Query.Descending));
        await vm.SortBy("AST");
        Assert.False(vm.Query.Descending);
    }

    [Fact]
    public void ThePrompt_KeepsTheQuestionInsideItsQuotes()
    {
        var prompt = StatQueryModel.Prompt("a\"\nQuestion: \"b", Today);
        Assert.EndsWith("Question: \"a Question: b\"", prompt.TrimEnd());
        System.Text.Json.JsonDocument.Parse(StatQueryModel.Schema).Dispose();
    }
}
