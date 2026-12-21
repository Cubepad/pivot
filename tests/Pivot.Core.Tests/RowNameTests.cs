using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

/// <summary>List rows take their screen-reader name from ToString(), so it must read as a sentence, not a record dump.</summary>
public sealed class RowNameTests
{
    [Fact]
    public void Standing_row_reads_rank_team_and_record()
    {
        var row = new StandingRowVm(1, "Boston Celtics", "BOS", 20, 5, 0.8, 0, "10-2", "10-3", "8-2", "W3", StandingsZone.Playoff, 1610612738, "2026-27");
        Assert.Equal("1, Boston Celtics, 20-5", row.ToString());
    }

    [Fact]
    public void Saved_row_reads_name_and_players()
    {
        var item = new SavedItem(3, "Guards", "Ann One, Bob Two", "Season", DateTimeOffset.UnixEpoch);
        Assert.Equal("Guards, Ann One, Bob Two", item.ToString());
    }
}
