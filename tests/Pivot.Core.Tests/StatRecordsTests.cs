using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class StatRecordsTests(StatSearchDb data) : IClassFixture<StatSearchDb>
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    public static TheoryData<RecordPick> Picks => [.. StatRecords.ThisSeason, .. StatRecords.AllTime];

    /// <summary>A record card and the list it opens must be the same search, so every question has to be fully understood.</summary>
    [Theory, MemberData(nameof(Picks))]
    public void EveryQuestion_IsUnderstood(RecordPick pick)
    {
        var p = StatQueryParser.Parse(data.Db, pick.Question, Today);
        Assert.True(p.Meaningful);
        Assert.Empty(p.Unread);
        Assert.Equal(StatRecords.AllTime.Contains(pick) ? StatPeriod.AllTime : StatPeriod.Season("2026-27", "This season"), p.Query.Period);
        Assert.Equal(pick.Group == StatRecords.OneSeason, p.Query.BySeason);
        if (pick.Group == StatRecords.Streaks) Assert.Equal(StatShow.Streaks, p.Query.Show);
        else if (pick.Group == StatRecords.SingleGame) Assert.Equal(StatShow.Games, p.Query.Show);
        else if (pick.Group is StatRecords.Totals or StatRecords.Careers) Assert.Contains(p.Query.Show, new[] { StatShow.Totals, StatShow.Counts });
        if (pick.Counts) Assert.NotEmpty(p.Query.Conditions);
    }

    [Fact]
    public void AHolder_IsTheListsFirstRow()
    {
        var pick = StatRecords.AllTime.First(p => p.Title == "Most points");
        var holder = StatRecords.Find(data.Db, pick, Today);
        Assert.Equal(("LeBron James", 40.0, "B"), (holder.Row!.Name, holder.Row.Values["PTS"]!.Value, holder.Row.GameId));
        var full = StatQueryRunner.Run(data.Db, holder.Query);
        Assert.Equal((full.Rows[0].Name, 1), (holder.Row.Name, holder.Total)); // the count of every game there is isn't worth the wait
    }

    [Fact]
    public async Task Load_FindsEveryHolder_AndRemembersThem()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pivot-records-{Guid.NewGuid():N}.db");
        var source = $"Data Source={path};Pooling=False";
        try
        {
            using (var db = new Data.PivotDb(source))
            {
                db.Migrate();
                db.UpsertPlayers([new(1, "One Player", 2026, 2026)]);
                db.UpsertGames([new("G", "2026-27", "Regular Season", new(2026, 12, 1), 10, 11, 100, 90)]);
                db.UpsertPlayerGameLines([new("G", 1, 10, 30, 51, 5, 0, 5, 4, 1, 0, 2, 2, 20, 30, 1, 2, 10, 10, 5)]);
            }
            var cache = new StatRecordsCache();
            var opened = 0;
            var vm = new RecordsViewModel(() => { Interlocked.Increment(ref opened); return new Data.PivotDb(source); }, () => Today, a => { lock (cache) a(); }, cache);
            var found = new List<RecordHolder>();
            vm.Found += found.Add;
            await vm.Load();
            Assert.Null(vm.Error);
            Assert.Equal(StatRecords.ThisSeason.Count, found.Count);
            Assert.Equal((1, 1), found.Where(h => h.Pick.Title == "50-point games").Select(h => (h.Total, h.Subjects)).Single());

            (opened, var first) = (0, found.ToList());
            found.Clear();
            await vm.Load();
            Assert.Equal(1, opened); // only to see whether the games changed
            Assert.Equal(first.OrderBy(h => h.Pick.Question), found.OrderBy(h => h.Pick.Question));
        }
        finally { File.Delete(path); }
    }
}
