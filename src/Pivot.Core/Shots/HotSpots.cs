namespace Pivot.Core.Shots;

/// <summary>A hexagon of the court with the shots from it. The centre is in tenths of a foot from the hoop.</summary>
/// <param name="Size">0 to 1: how big to draw it, by how many shots it holds.</param>
/// <param name="Level">-2 to 2: well below the league from there, below, about the same, above, well above.</param>
public sealed record HotSpot(double X, double Y, ShotZone Zone, ZoneCount Shots, double Size, int Level);

/// <summary>Groups shots into hexagons, and judges each against the league.</summary>
public static class HotSpots
{
    /// <summary>From the centre of a hexagon to a corner, in tenths of a foot.</summary>
    public const double Radius = 10;

    /// <summary>Beyond this there is only the odd heave, which isn't drawn.</summary>
    public const double Far = 320;

    // A hexagon holds a handful of shots, so its percentage is pulled towards the player's own for the whole zone, as if that many more had been taken.
    private const double Weight = 10;

    public static IReadOnlyList<HotSpot> From(IReadOnlyCollection<Shot> shots, IReadOnlyDictionary<ShotZone, ZoneCount> league)
    {
        var zones = shots.GroupBy(s => s.Zone).ToDictionary(g => g.Key, g => new ZoneCount(g.Count(s => s.Made), g.Count()));
        var cells = shots.Where(s => s.Y <= Far).GroupBy(s => (Cell: CellOf(s.X, s.Y), s.Zone)) // a hexagon over a line is split by it
            .GroupBy(g => g.Key.Cell).Select(c => (c.Key, Zone: c.MaxBy(g => g.Count())!.Key.Zone, Shots: c.SelectMany(g => g).ToList())).ToList();
        if (cells.Count == 0) return [];
        // The busiest few, nearly always at the rim, all draw at full size, so the others can be told apart.
        var full = Math.Max(1, cells.Select(c => c.Shots.Count).Order().ElementAt((int)(0.95 * (cells.Count - 1))));
        return cells.Select(c =>
        {
            var count = new ZoneCount(c.Shots.Count(s => s.Made), c.Shots.Count);
            var pct = (count.Made + Weight * zones[c.Zone].Pct!.Value) / (count.Tried + Weight);
            var (x, y) = Centre(c.Key.Q, c.Key.R);
            return new HotSpot(x, y, c.Zone, count, Math.Sqrt(Math.Min(1, (double)count.Tried / full)), Level(pct - league.GetValueOrDefault(c.Zone).Pct));
        }).ToList();
    }

    /// <summary>Within 2.5 points is about the same; 7.5 or more is well above or below.</summary>
    public static int Level(double? edge) => edge switch { null => 0, <= -0.075 => -2, <= -0.025 => -1, >= 0.075 => 2, >= 0.025 => 1, _ => 0 };

    // Hexagons with a corner at the top, in axial coordinates.
    private static (int Q, int R) CellOf(double x, double y)
    {
        var q = (Math.Sqrt(3) / 3 * x - y / 3) / Radius;
        var r = 2.0 / 3 * y / Radius;
        var s = -q - r;
        var (rq, rr, rs) = (Math.Round(q), Math.Round(r), Math.Round(s));
        var (dq, dr, ds) = (Math.Abs(rq - q), Math.Abs(rr - r), Math.Abs(rs - s));
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return ((int)rq, (int)rr);
    }

    private static (double X, double Y) Centre(int q, int r) => (Radius * Math.Sqrt(3) * (q + r / 2.0), Radius * 1.5 * r);
}
