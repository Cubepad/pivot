using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class TeamNamesTests
{
    [Theory]
    [InlineData("", "Seattle SuperSonics", "Seattle SuperSonics")]
    [InlineData("   ", " Seattle SuperSonics ", "Seattle SuperSonics")]
    [InlineData("Seattle", "Seattle SuperSonics", "Seattle SuperSonics")]
    [InlineData("Seattle", "SuperSonics", "Seattle SuperSonics")]
    [InlineData(" Oklahoma City ", "Thunder", "Oklahoma City Thunder")]
    [InlineData(null, "Lakers", "Lakers")]
    [InlineData("Los Angeles", null, "Los Angeles")]
    [InlineData(null, null, "")]
    [InlineData("", "", "")]
    public void Display_avoids_leading_space_and_doubled_city(string? city, string? name, string expected) =>
        Assert.Equal(expected, TeamNames.Display(city, name));

    [Fact]
    public void Merge_spans_joins_adjacent_spans_with_the_same_display_name()
    {
        var spans = new[]
        {
            new FranchiseSpan("", "Seattle SuperSonics", "SEA", "2003-04", "2005-06"),
            new FranchiseSpan("Seattle", "SuperSonics", "SEA", "2006-07", "2007-08"),
            new FranchiseSpan("", "Oklahoma City Thunder", "OKC", "2008-09", "2009-10"),
            new FranchiseSpan("", "Oklahoma City Thunder", "OKC", "2010-11", "2011-12"),
        };
        var merged = TeamNames.MergeSpans(spans);
        Assert.Equal(2, merged.Count);
        Assert.Equal(("Seattle SuperSonics", "2003-04", "2007-08"),
            (TeamNames.Display(merged[0].City, merged[0].Name), merged[0].FirstSeason, merged[0].LastSeason));
        Assert.Equal(("Oklahoma City Thunder", "2008-09", "2011-12"),
            (TeamNames.Display(merged[1].City, merged[1].Name), merged[1].FirstSeason, merged[1].LastSeason));
    }

    [Fact]
    public void Merge_spans_keeps_non_adjacent_repeats_and_handles_empty()
    {
        Assert.Empty(TeamNames.MergeSpans([]));
        var spans = new[]
        {
            new FranchiseSpan("", "Charlotte Hornets", "CHH", "1996-97", "2001-02"),
            new FranchiseSpan("", "Charlotte Bobcats", "CHA", "2004-05", "2013-14"),
            new FranchiseSpan("", "Charlotte Hornets", "CHA", "2014-15", "2015-16"),
        };
        Assert.Equal(3, TeamNames.MergeSpans(spans).Count);
    }
}
