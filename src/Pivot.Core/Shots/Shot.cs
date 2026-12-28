using System.IO.Compression;

namespace Pivot.Core.Shots;

/// <summary>NBA.com's zones, in the order they are listed.</summary>
public enum ShotZone { AtRim, Paint, MidRange, LeftCorner, RightCorner, AboveBreak, Backcourt }

/// <summary>One shot. <see cref="X"/> and <see cref="Y"/> are tenths of a foot from the hoop, y going up the court.</summary>
/// <param name="Clock">Seconds left in the period.</param>
/// <param name="Game">NBA.com's id of the game as a number; 0 for a live game's shots, and for those stored before the game was kept.</param>
public readonly record struct Shot(int PlayerId, int TeamId, short X, short Y, bool Made, bool Three, ShotZone Zone, byte Period, short Clock, int Game = 0)
{
    /// <summary>The id as it is written: "0022600431".</summary>
    public static string GameId(int game) => game.ToString("D10", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether it is the same shot, though only one of the two may say its game.</summary>
    public bool Is(Shot other) => this with { Game = other.Game } == other;
}

/// <summary>Makes and tries from a zone.</summary>
public readonly record struct ZoneCount(int Made, int Tried)
{
    public double? Pct => Tried == 0 ? null : (double)Made / Tried;

    /// <summary>"9/17 (52.9%)", or "0/0" without a try.</summary>
    public string Text => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Made}/{Tried}") +
        (Pct is { } pct ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" ({100 * pct:0.0}%)") : "");
}

/// <summary>A zone of a chart beside the league's.</summary>
public sealed record ZoneLine(ShotZone Zone, ZoneCount Shots, double Share, double? League)
{
    /// <summary>Points above or below the league, as a fraction; null when either is unknown.</summary>
    public double? Edge => Shots.Pct - League;
}

public static class ShotZones
{
    public static string Name(ShotZone zone) => zone switch
    {
        ShotZone.AtRim => "At the rim", ShotZone.Paint => "Paint, away from the rim", ShotZone.MidRange => "Mid-range", ShotZone.LeftCorner => "Left corner 3",
        ShotZone.RightCorner => "Right corner 3", ShotZone.AboveBreak => "Above the break 3", _ => "Backcourt",
    };

    /// <summary>The zone of a place on the court, for shots that come without one.</summary>
    public static ShotZone At(int x, int y, bool three)
    {
        if (y > 417) return ShotZone.Backcourt;
        if (three) return y > 87 ? ShotZone.AboveBreak : x < 0 ? ShotZone.LeftCorner : ShotZone.RightCorner;
        return x * x + y * y <= 40 * 40 ? ShotZone.AtRim : Math.Abs(x) <= 80 && y <= 137 ? ShotZone.Paint : ShotZone.MidRange;
    }

    /// <summary>NBA.com's name; null for one it has added since.</summary>
    public static ShotZone? Parse(string name) => name switch
    {
        "Restricted Area" => ShotZone.AtRim, "In The Paint (Non-RA)" => ShotZone.Paint, "Mid-Range" => ShotZone.MidRange, "Left Corner 3" => ShotZone.LeftCorner,
        "Right Corner 3" => ShotZone.RightCorner, "Above the Break 3" => ShotZone.AboveBreak, "Backcourt" => ShotZone.Backcourt, _ => null,
    };

    /// <summary>All field goals, and the threes among them.</summary>
    public static (ZoneCount FieldGoals, ZoneCount Threes) Totals(IReadOnlyCollection<Shot> shots) =>
        (new(shots.Count(s => s.Made), shots.Count), new(shots.Count(s => s is { Three: true, Made: true }), shots.Count(s => s.Three)));

    /// <summary>Every zone with a shot in it.</summary>
    public static IReadOnlyList<ZoneLine> Lines(IReadOnlyCollection<Shot> shots, IReadOnlyDictionary<ShotZone, ZoneCount> league) => shots.GroupBy(s => s.Zone).OrderBy(g => g.Key)
        .Select(g => new ZoneLine(g.Key, new ZoneCount(g.Count(s => s.Made), g.Count()), (double)g.Count() / shots.Count, league.GetValueOrDefault(g.Key).Pct)).ToList();
}

/// <summary>Shots as compressed bytes: a few KB for a season.</summary>
public static class ShotBlob
{
    private const byte Version = 2; // 1 had no games

    public static byte[] Write(IReadOnlyCollection<Shot> shots)
    {
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(new BrotliStream(bytes, CompressionLevel.Optimal, leaveOpen: true)))
        {
            w.Write(Version);
            w.Write(shots.Count);
            foreach (var s in shots)
            {
                w.Write(s.PlayerId); w.Write(s.TeamId); w.Write(s.X); w.Write(s.Y);
                w.Write((byte)((s.Made ? 1 : 0) | (s.Three ? 2 : 0)));
                w.Write((byte)s.Zone); w.Write(s.Period); w.Write(s.Clock); w.Write(s.Game);
            }
        }
        return bytes.ToArray();
    }

    /// <summary>Null for bytes this version can't read, which counts as not stored.</summary>
    public static IReadOnlyList<Shot>? Read(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new BrotliStream(new MemoryStream(data), CompressionMode.Decompress));
            var version = r.ReadByte();
            if (version is 0 or > Version) return null;
            var shots = new Shot[r.ReadInt32()];
            for (var i = 0; i < shots.Length; i++)
            {
                var (player, team, x, y, flags) = (r.ReadInt32(), r.ReadInt32(), r.ReadInt16(), r.ReadInt16(), r.ReadByte());
                shots[i] = new Shot(player, team, x, y, (flags & 1) != 0, (flags & 2) != 0, (ShotZone)r.ReadByte(), r.ReadByte(), r.ReadInt16(), version > 1 ? r.ReadInt32() : 0);
            }
            return shots;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OverflowException) { return null; }
    }
}
