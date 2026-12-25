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
        /// <summary>Never answers; only cancelling ends it.</summary>
        public bool Hold { get; set; }
        public void Prepare() { }
        public Task<bool> SetUpAsync(CancellationToken ct) { State = LocalModelState.Ready; return Task.FromResult(true); }
        public Task<string?> AskAsync(string prompt, CancellationToken ct)
        {
            Asked++;
            if (Hold) return Task.Delay(Timeout.Infinite, ct).ContinueWith<string?>(_ => throw new OperationCanceledException(ct), CancellationToken.None);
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

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("players under 30 points this month", null, StatReading.Words, "Built-in reader", 0, 0)]
    [InlineData("flambeed for forty this season", "players with at least 40 points this season", StatReading.Model, "On-device AI helped: it read this as \u201cplayers with at least 40 points this season\u201d", 1, 1)]
    [InlineData("flummoxed with 20 points", "none", StatReading.Tried, "On-device AI tried, no change", 1, 0)]
    public async Task EverySearch_SaysWhoReadIt_AndCountsTheModel(string question, string? answer, StatReading reading, string text, int asked, int helped)
    {
        (_model.State, _model.Answer) = (LocalModelState.Ready, answer);
        Create();
        var settings = new AppSettings(Open);
        var vm = new StatSearchViewModel(Open, () => Today, a => a(), _model, settings);
        await vm.Ask(question);
        Assert.Equal((reading, text), (vm.Reading, vm.ReaderText));
        Assert.Equal((asked, helped), (settings.AiAsked, settings.AiHelped));
        var later = new AppSettings(Open);
        Assert.Equal((asked, helped), (later.AiAsked, later.AiHelped)); // kept
        later.Reset();
        Assert.Equal(asked, later.AiAsked);
        // A filter taken out, and the page coming back, are not read again.
        if (vm.Query is { } query) await vm.Change(query with { Conditions = [] });
        Assert.Equal((text, asked), (vm.ReaderText, settings.AiAsked));
        vm.Restore(question, StatReading.Tried, "");
        Assert.Equal("On-device AI tried, no change", vm.ReaderText);
    }

    [Fact]
    public async Task AFailingModelCountsAsTried_AndACancelledQuestionNotAtAll()
    {
        _model.State = LocalModelState.Ready;
        Create();
        var settings = new AppSettings(Open);
        var vm = new StatSearchViewModel(Open, () => Today, a => a(), _model, settings);
        _model.Fault = new InvalidOperationException("busy");
        await vm.Ask("flummoxed with 20 points");
        Assert.Equal((StatReading.Tried, 1, 0), (vm.Reading, settings.AiAsked, settings.AiHelped));
        _model.Hold = true;
        var asking = vm.Ask("flummoxed with 30 points");
        while (_model.Asked < 2) await Task.Delay(5);
        vm.Cancel();
        await asking;
        Assert.Equal((1, 0), (settings.AiAsked, settings.AiHelped));
    }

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
_model.Answer = "players with at least 99 points and zero turnovers last month";
        var vm = Create();
        await vm.Ask("over 20 points with a squeaky clean sheet this month");
        Assert.Equal((1, StatReading.Model), (_model.Asked, vm.Reading));
        Assert.Equal(["Player games", "Over 20 points", "No turnovers", "This month"], vm.Chips.Select(c => c.Text));
    }

    [Fact]
    public async Task AReadingThatFindsNothing_DoesNotReplaceResults()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = "players with over 20 points and zero steals this month"; // LeBron had one
        var vm = Create();
        await vm.Ask("over 20 points with a squeaky clean sheet this month");
        Assert.Equal((1, StatReading.Tried, "1 game by 1 player"), (_model.Asked, vm.Reading, vm.CountText));
        Assert.Equal(["Player games", "Over 20 points", "This month"], vm.Chips.Select(c => c.Text));
        Assert.NotEqual("", vm.Unread);
    }

    [Fact]
    public async Task AQuestionTheParserCannotRead_UsesTheModelsWording()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = "Question: lebrn jamez flamethrower hosting over 70\nReworded: LeBron James games over 70% true shooting at home";
        var vm = Create();
        await vm.Ask("lebrn jamez flamethrower hosting over 70");
        Assert.Equal(StatReading.Model, vm.Reading);
        Assert.Equal(["Player games", "LeBron James", "Over 70% true shooting", "Home games", "This season"], vm.Chips.Select(c => c.Text));
        Assert.Equal(("1 game", "LeBron James games over 70% true shooting at home"), (vm.CountText, vm.ReadAs));
    }

    [Fact]
    public async Task WhatTheModelRead_IsNotListedAsLeftOut()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = "players with at least 40 points this season";
        var vm = Create();
        await vm.Ask("flambeed for forty this season");
        Assert.Contains(vm.Chips, c => c.Text == "At least 40 points");
        Assert.Equal((StatReading.Model, ""), (vm.Reading, vm.Unread));
    }

    [Fact]
    public async Task WhatTheQuestionGivesNoReasonFor_IsNotTakenFromTheModel()
    {
        _model.State = LocalModelState.Ready;
        _model.Answer = "LeBron James with at least 30 points and no turnovers at home";
        var vm = Create();
        await vm.Ask("big fellas lights out from deep this month");
        Assert.DoesNotContain(vm.Chips, c => c.Text is "LeBron James" or "Home games" or "At least 30 points" or "No turnovers");
        Assert.Equal((StatReading.Tried, "big, fellas, lights, out"), (vm.Reading, vm.Unread));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("none")]
    [InlineData("None.")]
    [InlineData("Question: flummoxed with 20 points")]
    [InlineData("I'm sorry, I can't help with that")]
    [InlineData("'; DROP TABLE games; --")]
    public async Task AUselessAnswer_LeavesThePlainReading(string? answer)
    {
        (_model.State, _model.Answer) = (LocalModelState.Ready, answer);
        var vm = Create();
        await vm.Ask("flummoxed with 20 points");
        Assert.Equal((StatReading.Tried, "flummoxed", false), (vm.Reading, vm.Unread, vm.NotUnderstood));
        Assert.NotNull(vm.Result);
        await vm.Ask("weather");
        Assert.True(vm.NotUnderstood);
        Assert.Null(vm.Result);
    }

    [Fact]
    public async Task WhatPivotHasNoDataFor_IsExplained_WithoutAskingTheModel()
    {
        _model.State = LocalModelState.Ready;
        var vm = Create();
        await vm.Ask("starters over 20 points in the clutch");
        Assert.Equal((0, "starters, clutch"), (_model.Asked, vm.Unread));
        Assert.Contains("who started", vm.Missing);
        Assert.Contains("last minutes", vm.Missing);
        Assert.Single(vm.Result!.Rows);
    }

    [Theory]
    [InlineData("lebron dazzling everyone", "lebron games with the most assists", "AST")] // only who was read: how to list is the model's to say
    [InlineData("lebron most points dazzling everyone", "lebron games with the most assists", "PTS")] // the order was read
    [InlineData("lebron dazzling with 7", "lebron games with at least 7 assists", "AST")]
    public async Task TheModelOrdersTheList_OnlyWhenTheQuestionDoesNot(string question, string answer, string sort)
    {
        (_model.State, _model.Answer) = (LocalModelState.Ready, answer);
        var vm = Create();
        await vm.Ask(question);
        Assert.Equal(sort, vm.Query!.Sort);
        Assert.Equal("LeBron James", Assert.Single(vm.Query.Players).Name);
    }

    [Fact]
    public async Task AnAnswerAboutAnotherStat_IsNotUsedOrShown()
    {
        (_model.State, _model.Answer) = (LocalModelState.Ready, "players with the most free throws made at home");
        var vm = Create();
        await vm.Ask("most turnovers flummoxed at home");
        Assert.Equal((1, "TOV", "", "flummoxed"), (_model.Asked, vm.Query!.Sort, vm.ReadAs, vm.Unread));
        Assert.Equal(StatReading.Tried, vm.Reading);
    }

    [Theory]
    [InlineData("players with", false)]
    [InlineData("players with 5 assists\n", true)]
    [InlineData("Question: x\n", false)]
    [InlineData("Question: x\nReworded: players with 5 assists\n", true)]
    public void TheModelIsStopped_AfterItsOneLine(string text, bool done) => Assert.Equal(done, StatQueryModel.IsDone(text));

    [Fact]
    public async Task AFailingModel_IsNotAnError()
    {
        (_model.State, _model.Fault) = (LocalModelState.Ready, new InvalidOperationException("busy"));
        var vm = Create();
        await vm.Ask("flummoxed with 20 points");
        Assert.Null(vm.Error);
        Assert.Single(vm.Result!.Rows);
    }

    [Fact]
    public async Task SetUp_IsOffered_ThenReadsAgain()
    {
        _model.State = LocalModelState.NeedsSetup;
        _model.Answer = "players with the most points";
        var vm = Create();
        await vm.Ask("flummoxed galore");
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
    public void ThePrompt_KeepsTheQuestionOnItsLine()
    {
        var prompt = StatQueryModel.Prompt("a\"\nQuestion: \"b");
        Assert.EndsWith("Question: a Question: b\nReworded:", prompt.Replace("\r", "").TrimEnd());
    }
}
