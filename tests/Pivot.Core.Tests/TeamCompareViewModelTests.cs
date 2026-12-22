using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class TeamCompareViewModelTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private const string Reg = "Regular Season";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-tcvm-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public TeamCompareViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(Bos, "2024-25", "", "Boston Celtics", "BOS"),
            new TeamSeason(Lal, "2024-25", "", "Los Angeles Lakers", "LAL"),
        });
        db.UpsertGames(new[]
        {
            new Game("G1", "2024-25", Reg, new DateOnly(2025, 1, 5), Bos, Lal, 110, 100),
            new Game("G2", "2024-25", Reg, new DateOnly(2025, 1, 7), Lal, Bos, 105, 99),
            new Game("G3", "2024-25", Reg, new DateOnly(2025, 1, 9), Bos, Lal, 120, 100),
            new Game("G4", "2024-25", "Playoffs", new DateOnly(2025, 4, 20), Lal, Bos, null, null),
        });
        db.UpsertTeamGameLines(new[]
        {
            Line("G1", Bos, true, 110, 12), Line("G1", Lal, false, 100, 14),
            Line("G2", Lal, true, 105, 14), Line("G2", Bos, false, 99, 12),
            Line("G3", Bos, true, 120, 12), Line("G3", Lal, false, 100, 14),
        });
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PivotDb Open() => new(_cs);

    private static TeamGameLine Line(string g, int t, bool home, int pts, int tov) =>
        new(g, t, home, false, pts, 40, 10, 30, 20, 7, 5, tov, 18, 38, 80, 10, 25, 14, 20, 0);

    private async Task<TeamCompareViewModel> Loaded(TeamPair pair)
    {
        var vm = new TeamCompareViewModel(Open);
        vm.Load(pair);
        await vm.LastLoad!;
        return vm;
    }

    [Fact]
    public async Task Compare_marks_better_value_respecting_lower_is_better()
    {
        var vm = await Loaded(new TeamPair(Bos, Lal, "2024-25"));
        Assert.Equal("Boston Celtics", vm.TitleA);
        Assert.Equal("Los Angeles Lakers", vm.TitleB);
        Assert.False(vm.Loading);
        Assert.Equal(13, vm.Rows.Count);

        var pts = vm.Rows.Single(r => r.Label == "Points"); // BOS 109.7, LAL 101.7
        Assert.Equal(("109.7", "1st of 2", "101.7", "2nd of 2", -1), (pts.ValueA, pts.RankA, pts.ValueB, pts.RankB, pts.Better));
        var opp = vm.Rows.Single(r => r.Label == "Opp points"); // lower is better: BOS allows 101.7, LAL 109.7
        Assert.Equal(-1, opp.Better);
        Assert.Equal(new[] { "Scoring", "Rebounds and passing", "Shooting", "Ratings" }, vm.Rows.Select(r => r.Group).Distinct());
        var tov = vm.Rows.Single(r => r.Label == "Turnovers"); // BOS 12, LAL 14: lower is better
        Assert.Equal(("12.0", "14.0", -1), (tov.ValueA, tov.ValueB, tov.Better));
        var reb = vm.Rows.Single(r => r.Label == "Rebounds"); // equal
        Assert.Equal(0, reb.Better);
        var net = vm.Rows.Single(r => r.Label == "Net rating");
        Assert.StartsWith("+", net.ValueA);
        Assert.StartsWith("\u2212", net.ValueB);

        var swapped = await Loaded(new TeamPair(Lal, Bos, "2024-25"));
        Assert.Equal(1, swapped.Rows.Single(r => r.Label == "Points").Better);
        Assert.Equal(1, swapped.Rows.Single(r => r.Label == "Turnovers").Better);
        Assert.Equal(2, vm.Trend.Count);
        Assert.Equal((Bos, "BOS"), (vm.Trend[0].PlayerId, vm.Trend[0].Name));
        Assert.Equal(3, vm.Trend[0].Points.Count);
    }

    [Fact]
    public async Task Compare_lists_head_to_head_games_and_series_text()
    {
        var vm = await Loaded(new TeamPair(Bos, Lal, "2024-25"));
        Assert.Equal(new[] { "G1", "G2", "G3" }, vm.Games.Select(g => g.GameId)); // G4 has no score yet
        Assert.Equal(("BOS vs LAL", "110-100", "Regular Season"), (vm.Games[0].Matchup, vm.Games[0].Score, vm.Games[0].SeasonType));
        Assert.Equal(("BOS @ LAL", "99-105"), (vm.Games[1].Matchup, vm.Games[1].Score));
        Assert.Equal("Series 2-1 BOS", vm.HeadToHeadText);
        Assert.Equal((2, 1), vm.Series);
        Assert.Equal(("2-1", "1-2"), (vm.RecordA, vm.RecordB));
        Assert.Equal(new[] { Bos, Lal, Bos }, vm.Games.Select(g => g.WinnerId));

        var b = await Loaded(new TeamPair(Lal, Bos, "2024-25"));
        Assert.Equal("Series 2-1 BOS", b.HeadToHeadText);
    }

    [Fact]
    public async Task Series_tied_and_no_games_texts()
    {
        using (var db = Open())
            db.UpsertGames(new[] { new Game("G5", "2024-25", "Playoffs", new DateOnly(2025, 4, 22), Bos, Lal, 90, 100) });
        var tied = await Loaded(new TeamPair(Bos, Lal, "2024-25"));
        Assert.Equal("Series tied 2-2", tied.HeadToHeadText);

        var none = await Loaded(new TeamPair(Bos, Lal, "2019-20"));
        Assert.Equal("No games this season", none.HeadToHeadText);
        Assert.Empty(none.Games);
        Assert.Null(none.Series);
        Assert.Equal(("", ""), (none.RecordA, none.RecordB));
    }

    [Fact]
    public void Display_rounds_exactly_like_the_shown_text()
    {
        // Raw values differ but show the same text, so Better (which compares Display) is 0.
        Assert.Equal(TeamStatText.Display("pts", 101.62), TeamStatText.Display("pts", 101.64));
        Assert.Equal(101.6, TeamStatText.Display("pts", 101.64));
        Assert.Equal(TeamStatText.Display("fg_pct", 0.4751), TeamStatText.Display("fg_pct", 0.4754));
        Assert.Equal(47.5, TeamStatText.Display("fg_pct", 0.4754));
        Assert.Equal(-1.3, TeamStatText.Display("net", -1.26));
        Assert.Equal(4.2, TeamStatText.Display("net", 4.24));
    }

    [Fact]
    public async Task Better_is_zero_when_values_show_the_same()
    {
        using (var db = Open())
        {
            db.UpsertTeamSeasons(new[]
            {
                new TeamSeason(Bos, "2010-11", "", "Boston Celtics", "BOS"), new TeamSeason(Lal, "2010-11", "", "Los Angeles Lakers", "LAL"),
            });
            // Bos scores 100, 101, 104 (avg 101.67); Lal scores 101, 102, 102 (avg 101.67): both show 101.7.
            db.UpsertGames(new[]
            {
                new Game("S1", "2010-11", Reg, new DateOnly(2010, 11, 1), Bos, Lal, 100, 101),
                new Game("S2", "2010-11", Reg, new DateOnly(2010, 11, 3), Bos, Lal, 101, 102),
                new Game("S3", "2010-11", Reg, new DateOnly(2010, 11, 5), Bos, Lal, 104, 102),
            });
        }
        var vm = await Loaded(new TeamPair(Bos, Lal, "2010-11"));
        var pts = vm.Rows.Single(r => r.Label == "Points");
        Assert.Equal(("101.7", "101.7", 0), (pts.ValueA, pts.ValueB, pts.Better));
    }

    [Fact]
    public async Task Failing_load_clears_previous_content_and_new_load_clears_message()
    {
        var fail = false;
        var vm = new TeamCompareViewModel(() => fail ? throw new InvalidOperationException("boom") : Open());
        vm.Load(new TeamPair(Bos, Lal, "2024-25"));
        await vm.LastLoad!;
        Assert.NotEmpty(vm.Rows);
        fail = true;
        vm.Load(new TeamPair(Bos, Lal, "2024-25"));
        await vm.LastLoad!;
        Assert.Equal("Couldn't load this comparison", vm.Message);
        Assert.False(vm.Loading);
        Assert.Empty(vm.Rows);
        Assert.Empty(vm.Games);
        Assert.Equal("", vm.TitleA);
        fail = false;
        vm.Load(new TeamPair(Bos, Lal, "2024-25"));
        Assert.Null(vm.Message);
        await vm.LastLoad!;
        Assert.NotEmpty(vm.Rows);
    }
}
