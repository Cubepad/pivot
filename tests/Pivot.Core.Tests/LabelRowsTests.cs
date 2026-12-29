using Pivot.Core.Charts;

namespace Pivot.Core.Tests;

public class LabelRowsTests
{
    [Fact]
    public void Labels_with_room_share_the_row_nearest_the_chart() =>
        Assert.Equal([(80.0, 0), (180, 0)], LabelRows.Place([(100, 40, 8), (200, 40, 9)], 400, 4, 3));

    [Fact]
    public void Labels_that_would_touch_take_another_row_the_bigger_run_nearest()
    {
        var placed = LabelRows.Place([(100, 40, 8), (110, 40, 14), (120, 40, 9)], 400, 4, 3);
        Assert.Equal([2, 0, 1], placed.Select(p => p!.Value.Row));
    }

    [Fact]
    public void Labels_stay_within_the_chart() =>
        Assert.Equal([(0.0, 0), (360, 0)], LabelRows.Place([(5, 40, 8), (398, 40, 8)], 400, 4, 1));

    [Fact]
    public void Without_a_row_left_the_smallest_run_goes_without()
    {
        var placed = LabelRows.Place([(100, 40, 8), (100, 40, 14), (100, 40, 9)], 400, 4, 2);
        Assert.Null(placed[0]);
        Assert.Equal([0, 1], new[] { placed[1]!.Value.Row, placed[2]!.Value.Row });
    }

    [Fact]
    public void Nothing_ever_overlaps()
    {
        var random = new Random(7);
        for (var n = 0; n < 200; n++)
        {
            var labels = Enumerable.Range(0, 12).Select(_ => (random.NextDouble() * 330, 45 + random.NextDouble() * 15, random.Next(8, 20))).ToList();
            var shown = LabelRows.Place(labels, 330, 4, 3).Select((p, i) => (p, i)).Where(x => x.p is not null).Select(x => (x.p!.Value.X, x.p.Value.Row, labels[x.i].Item2)).ToList();
            foreach (var a in shown)
                Assert.DoesNotContain(shown, b => b != a && b.Row == a.Row && a.X < b.X + b.Item3 && b.X < a.X + a.Item3);
        }
    }
}
