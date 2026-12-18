using Pivot.Core;

namespace Pivot.Core.Tests;

public class SeasonsTests
{
    [Theory]
    [InlineData(2026, 12, 17, "2026-27")]
    [InlineData(2026, 7, 1, "2025-26")]   // offseason belongs to the season just finished
    [InlineData(2026, 10, 1, "2026-27")]  // new season starts in October
    [InlineData(1999, 11, 1, "1999-00")]  // century rollover keeps two digits
    public void Current_season_from_date(int y, int m, int d, string expected) =>
        Assert.Equal(expected, Seasons.Current(new DateOnly(y, m, d)));

    [Fact]
    public void All_runs_newest_first_down_to_1996_97()
    {
        var all = Seasons.All(new DateOnly(2026, 12, 17));
        Assert.Equal("2026-27", all[0]);
        Assert.Equal("1996-97", all[^1]);
        Assert.Equal(31, all.Count);
    }

    [Theory]
    [InlineData("2025-26", 2026)]
    [InlineData("1999-00", 2000)]
    public void Final_after_is_july_1_utc_of_end_year(string season, int year) =>
        Assert.Equal(new DateTimeOffset(year, 7, 1, 0, 0, 0, TimeSpan.Zero), Seasons.FinalAfter(season));
}
