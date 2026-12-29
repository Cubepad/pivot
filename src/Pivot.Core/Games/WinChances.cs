using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Pivot.Core.Games;

/// <summary>The home team's chance of winning at a moment of the game.</summary>
/// <param name="Elapsed">Seconds since the tip-off.</param>
/// <param name="Home">0 to 1.</param>
public sealed record WinPoint(int Elapsed, double Home);

/// <summary>How each team's chance of winning went through a game, as ESPN worked it out after every play.</summary>
/// <param name="Points">In game order, one for each moment the chance changed.</param>
/// <param name="Swing">All the ups and downs added together: a chance that went from 50% to 70% and back adds 0.4.</param>
public sealed record WinChances(IReadOnlyList<WinPoint> Points, double Swing)
{
    /// <summary>Null without two chances to compare.</summary>
    /// <param name="all">After every play, in ESPN's order; those without a time are left out.</param>
    public static WinChances? Of(IReadOnlyList<(int? Elapsed, double Home)> all)
    {
        // ESPN adds a play it had missed at the end of its list, with the chance as it was at the time.
        var timed = all.Where(p => p.Elapsed is not null).Select(p => (At: p.Elapsed!.Value, p.Home)).OrderBy(p => p.At).ToList();
        var points = new List<WinPoint>();
        foreach (var (at, home) in timed)
        {
            var point = new WinPoint(at, Math.Round(Math.Clamp(home, 0, 1), 3));
            if (points.Count > 0 && points[^1].Elapsed == at) points[^1] = point; // several plays in one second: the last of them
            else if (points.Count == 0 || points[^1].Home != point.Home) points.Add(point);
        }
        return points.Count < 2 ? null : new WinChances(points, timed.Zip(timed.Skip(1), (a, b) => Math.Abs(b.Home - a.Home)).Sum());
    }

    /// <summary>The same game with the other team at home.</summary>
    public WinChances Swapped() => this with { Points = Points.Select(p => p with { Home = 1 - p.Home }).ToList() };

    /// <summary>When a team was furthest from winning, and its chance then.</summary>
    public WinPoint Lowest(bool home) => home ? Points.MinBy(p => p.Home)! : Points.MaxBy(p => p.Home)!;

    /// <summary>"62%"; never 0% or 100% while there is still some doubt.</summary>
    public static string Text(double chance) => chance switch
    {
        <= 0 => "0%",
        >= 1 => "100%",
        < 0.01 => "<1%",
        > 0.99 => ">99%",
        _ => Math.Round(chance * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%",
    };
}

/// <summary>
/// How exciting a game was, from 1 to 99: the share of games whose chance of winning swung less. The more often and the later a game
/// turned, the higher.
/// </summary>
public static class Excitement
{
    /// <summary>From here on a game stands out on its card.</summary>
    public const int High = 80;

    // The swing at every twentieth of 160 games picked at random from October 2017 to December 2026.
    private static readonly double[] Steps =
        [0.31, 1.42, 2.03, 2.8, 3.43, 4.02, 4.84, 5.65, 6.09, 6.77, 7.44, 7.71, 8.55, 9.05, 9.75, 10.54, 11.08, 11.55, 12.25, 13.22, 17.58];

    public static int Score(double swing)
    {
        if (swing <= Steps[0]) return 1;
        var i = Array.FindIndex(Steps, s => s >= swing);
        if (i < 0) return 99;
        var share = (i - 1 + (swing - Steps[i - 1]) / (Steps[i] - Steps[i - 1])) / (Steps.Length - 1);
        return Math.Clamp((int)Math.Round(share * 100), 1, 99);
    }

    /// <summary>What the number means, for a tooltip.</summary>
    public static string Meaning(int score) => $"Excitement {score}: the lead was in doubt more, and later, than in about {score}% of games";
}

/// <summary>Chances as they are stored: compressed JSON of seconds and thousandths, about 1.5 KB a game.</summary>
public static class WinChanceBlob
{
    public static byte[] Write(IReadOnlyList<WinPoint> points)
    {
        using var bytes = new MemoryStream();
        using (var zip = new GZipStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
            JsonSerializer.Serialize(zip, points.SelectMany(p => new[] { p.Elapsed, (int)Math.Round(p.Home * 1000) }));
        return bytes.ToArray();
    }

    /// <summary>Null when it can't be read; the chances are then fetched again.</summary>
    public static IReadOnlyList<WinPoint>? Read(byte[] data)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<int[]>(zip)?.Chunk(2).Select(p => new WinPoint(p[0], p[1] / 1000.0)).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IndexOutOfRangeException) { return null; }
    }
}
