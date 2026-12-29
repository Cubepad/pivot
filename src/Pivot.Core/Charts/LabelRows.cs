namespace Pivot.Core.Charts;

/// <summary>Puts labels over the things they name, in as many rows as it takes for none to touch another.</summary>
public static class LabelRows
{
    /// <param name="labels">Where each label's middle would like to be, its width, and how much it matters.</param>
    /// <param name="width">The labels stay between 0 and this.</param>
    /// <returns>Each label's left edge and its row, 0 for the one nearest the chart; null for one that fits in no row. Those that matter most go first.</returns>
    public static IReadOnlyList<(double X, int Row)?> Place(IReadOnlyList<(double Centre, double Width, int Weight)> labels, double width, double gap, int rows)
    {
        var placed = new (double X, int Row)?[labels.Count];
        foreach (var i in Enumerable.Range(0, labels.Count).OrderByDescending(i => labels[i].Weight).ThenBy(i => labels[i].Centre))
        {
            var (centre, own, _) = labels[i];
            if (own > width) continue;
            var x = Math.Clamp(centre - own / 2, 0, width - own);
            for (var row = 0; row < rows && placed[i] is null; row++)
                if (!Enumerable.Range(0, labels.Count).Any(j => placed[j] is { } p && p.Row == row && x < p.X + labels[j].Width + gap && p.X < x + own + gap))
                    placed[i] = (x, row);
        }
        return placed;
    }
}
