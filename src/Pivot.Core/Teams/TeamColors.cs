using System.Globalization;

namespace Pivot.Core.Teams;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Parses "#RRGGBB" or "RRGGBB" (case-insensitive).</summary>
    public static Rgb Parse(string hex)
    {
        var s = hex.StartsWith('#') ? hex[1..] : hex;
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
            throw new FormatException($"Not a #RRGGBB colour: '{hex}'");
        return new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public static class TeamColors
{
    const double MinContrast = 1.5;
    const double MinDistance = 80;
    const int SeattleId = 1610612760;
    const int JazzId = 1610612762;

    static readonly Rgb UnknownPrimary = Rgb.Parse("#808080");
    static readonly Rgb UnknownSecondary = Rgb.Parse("#C0C0C0");

    static readonly Dictionary<int, (Rgb Primary, Rgb Secondary)> Palette = Build(
        (1610612737, "#E03A3E", "#C1D32F"), // ATL
        (1610612738, "#007A33", "#BA9653"), // BOS
        (1610612739, "#860038", "#FDBB30"), // CLE
        (1610612740, "#0C2340", "#85714D"), // NOP
        (1610612741, "#CE1141", "#000000"), // CHI
        (1610612742, "#00538C", "#B8C4CA"), // DAL
        (1610612743, "#0E2240", "#FEC524"), // DEN
        (1610612744, "#1D428A", "#FFC72C"), // GSW
        (1610612745, "#CE1141", "#C4CED4"), // HOU
        (1610612746, "#C8102E", "#1D428A"), // LAC
        (1610612747, "#552583", "#FDB927"), // LAL
        (1610612748, "#98002E", "#F9A01B"), // MIA
        (1610612749, "#00471B", "#EEE1C6"), // MIL
        (1610612750, "#0C2340", "#78BE20"), // MIN
        (1610612751, "#000000", "#FFFFFF"), // BKN
        (1610612752, "#006BB6", "#F58426"), // NYK
        (1610612753, "#0077C0", "#C4CED4"), // ORL
        (1610612754, "#002D62", "#FDBB30"), // IND
        (1610612755, "#006BB6", "#ED174C"), // PHI
        (1610612756, "#1D1160", "#E56020"), // PHX
        (1610612757, "#E03A3E", "#000000"), // POR
        (1610612758, "#5A2D81", "#63727A"), // SAC
        (1610612759, "#000000", "#C4CED4"), // SAS
        (1610612760, "#007AC1", "#EF3B24"), // OKC
        (1610612761, "#CE1141", "#000000"), // TOR
        (1610612762, "#5B2B82", "#6CAEDF"), // UTA (2025-26 on; earlier looks in Jazz)
        (1610612763, "#5D76A9", "#12173F"), // MEM
        (1610612764, "#002B5C", "#E31837"), // WAS
        (1610612765, "#C8102E", "#1D42BA"), // DET
        (1610612766, "#1D1160", "#00788C")); // CHA

    static readonly (Rgb Primary, Rgb Secondary) Seattle = (Rgb.Parse("#00653A"), Rgb.Parse("#FFC200"));

    /// <summary>The Jazz's earlier looks by the last season's start year: purple and teal, navy and gold, yellow and black.</summary>
    static readonly (int LastYear, Rgb Primary, Rgb Secondary)[] Jazz =
    [
        (2009, Rgb.Parse("#753BBD"), Rgb.Parse("#006272")),
        (2021, Rgb.Parse("#002B5C"), Rgb.Parse("#F9A01B")),
        (2024, Rgb.Parse("#FFF21F"), Rgb.Parse("#000000")),
    ];

    static Dictionary<int, (Rgb, Rgb)> Build(params (int Id, string P, string S)[] rows) =>
        rows.ToDictionary(r => r.Id, r => (Rgb.Parse(r.P), Rgb.Parse(r.S)));

    /// <summary>Primary and secondary for a franchise in a season such as "2007-08".</summary>
    public static (Rgb Primary, Rgb Secondary) For(int teamId, string season)
    {
        if (teamId == SeattleId && StartYear(season) is { } y && y <= 2007) return Seattle;
        if (teamId == JazzId && StartYear(season) is { } year)
            foreach (var era in Jazz)
                if (year <= era.LastYear) return (era.Primary, era.Secondary);
        return Palette.TryGetValue(teamId, out var c) ? c : (UnknownPrimary, UnknownSecondary);
    }

    static int? StartYear(string season) =>
        season.Length >= 4 && int.TryParse(season.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y)
            ? y : null;

    /// <summary>WCAG 2.x contrast ratio, 1..21.</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    static double Luminance(Rgb c) =>
        0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    static double Linear(byte v)
    {
        var s = v / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    static double Distance(Rgb a, Rgb b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    static readonly Rgb[] DarkNeutrals = [Rgb.Parse("#9E9E9E"), Rgb.Parse("#E0E0E0"), Rgb.Parse("#6A6A6A")];
    static readonly Rgb[] LightNeutrals = [Rgb.Parse("#707070"), Rgb.Parse("#A8A8A8"), Rgb.Parse("#3A3A3A")];

    /// <summary>The team's primary colour, or its secondary when the primary contrasts below 1.5:1 with the background.</summary>
    public static Rgb Visible(int teamId, string season, Rgb background)
    {
        var (primary, secondary) = For(teamId, season);
        return Visible(primary, background) ? primary : secondary;
    }

    static bool Visible(Rgb c, Rgb background) => Contrast(c, background) >= MinContrast;

    /// <summary>
    /// 1. Each team uses its primary unless contrast against the background is below 1.5:1 (then its secondary).
    /// 2. If the colours are closer than 80 RGB distance, away switches to its other colour (if visible).
    /// 3. Still too close: home tries its other colour (if visible and it separates the pair).
    /// 4. Still too close: away takes the first neutral for the background that is visible and far enough from home.
    /// </summary>
    public static (Rgb Home, Rgb Away) ForGame(int homeId, int awayId, string season, Rgb background)
    {
        var (hp, hs) = For(homeId, season);
        var (ap, as_) = For(awayId, season);

        var homeUsesPrimary = Visible(hp, background);
        var home = homeUsesPrimary ? hp : hs;
        var awayUsesPrimary = Visible(ap, background);
        var away = awayUsesPrimary ? ap : as_;

        if (Distance(home, away) < MinDistance)
        {
            var other = awayUsesPrimary ? as_ : ap;
            if (Visible(other, background)) away = other;
        }

        if (Distance(home, away) < MinDistance)
        {
            var otherHome = homeUsesPrimary ? hs : hp;
            if (Visible(otherHome, background) && Distance(otherHome, away) >= MinDistance) home = otherHome;
        }

        if (Distance(home, away) < MinDistance)
        {
            var neutrals = Luminance(background) < 0.5 ? DarkNeutrals : LightNeutrals;
            foreach (var n in neutrals)
                if (Visible(n, background) && Distance(home, n) >= MinDistance) { away = n; break; }
        }
        return (home, away);
    }
}
