namespace Pivot.Core.Teams;

/// <summary>
/// A colour for each compared player: their team's for the season shown, and another when it would be mistaken for one
/// already taken.
/// </summary>
public static class CompareColors
{
    /// <summary>What a bar or line needs against the card behind it (WCAG for graphics).</summary>
    private const double MinContrast = 3;
    /// <summary>Two reds or two blues are closer than this; red and orange about as far.</summary>
    private const double MinDistance = 200;

    private static readonly Rgb DarkCard = Rgb.Parse("2B2B2B"), LightCard = Rgb.Parse("FBFBFB");
    private static readonly Rgb White = Rgb.Parse("FFFFFF"), Black = Rgb.Parse("000000");
    // For when both of a team's colours are taken.
    private static readonly Rgb[] Spare = new[] { "4CC2FF", "FF8C5A", "8BD46B", "D98BE8" }.Select(Rgb.Parse).ToArray();

    /// <param name="teams">Each player's team and the season it is shown for; team 0 when unknown.</param>
    public static IReadOnlyList<Rgb> For(IReadOnlyList<(int TeamId, string Season)> teams, bool dark)
    {
        var ground = dark ? DarkCard : LightCard;
        var taken = new List<Rgb>();
        foreach (var (team, season) in teams)
        {
            var (primary, secondary) = TeamColors.For(team, season);
            var own = team == 0 ? [] : TeamColors.Visible(team, season, ground) == primary ? new[] { primary, secondary } : [secondary, primary];
            var choices = own.Concat(Spare).Select(c => Readable(c, ground)).ToList();
            double Nearest(Rgb c) => taken.Count == 0 ? double.MaxValue : taken.Min(t => Distance(c, t));
            taken.Add(choices.Any(c => Nearest(c) >= MinDistance) ? choices.First(c => Nearest(c) >= MinDistance) : choices.MaxBy(Nearest));
        }
        return taken;
    }

    /// <summary>The colour, lightened on a dark card or darkened on a light one just until it shows.</summary>
    private static Rgb Readable(Rgb c, Rgb ground)
    {
        var towards = TeamColors.Contrast(ground, White) > TeamColors.Contrast(ground, Black) ? White : Black;
        var result = c;
        for (var t = 0.06; t < 1 && TeamColors.Contrast(result, ground) < MinContrast; t += 0.06)
        {
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * t);
            result = new Rgb(Mix(c.R, towards.R), Mix(c.G, towards.G), Mix(c.B, towards.B));
        }
        return result;
    }

    /// <summary>How different two colours look, weighing red, green and blue about as the eye does (0 to 765).</summary>
    internal static double Distance(Rgb a, Rgb b)
    {
        double red = (a.R + b.R) / 2.0, dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt((2 + red / 256) * dr * dr + 4 * dg * dg + (2 + (255 - red) / 256) * db * db);
    }
}
