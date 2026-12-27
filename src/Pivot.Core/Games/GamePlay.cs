using System.IO.Compression;
using System.Text.Json;

namespace Pivot.Core.Games;

/// <summary>One line of a game's play-by-play.</summary>
/// <param name="Remaining">Seconds left in the period.</param>
/// <param name="TeamId">0 when it is no team's, like the start of a quarter.</param>
/// <param name="Scored">A basket or free throw that went in.</param>
/// <param name="Home">The home team's points after the play.</param>
/// <param name="Players">Everyone who had a part in it: the scorer and who assisted, both players of a substitution.</param>
public sealed record GamePlay(int Period, int Remaining, int TeamId, string Text, bool Scored, int Home, int Away, IReadOnlyList<int> Players)
{
    /// <summary>"Q4 0:31".</summary>
    public string When => $"{Clock.PeriodLabel(Period)} {Clock.Format(Remaining)}";

    public bool Equals(GamePlay? other) => other is not null && Period == other.Period && Remaining == other.Remaining && TeamId == other.TeamId
        && Text == other.Text && Scored == other.Scored && Home == other.Home && Away == other.Away && Players.SequenceEqual(other.Players);

    public override int GetHashCode() => HashCode.Combine(Period, Remaining, TeamId, Text, Home, Away);
}

/// <summary>Which plays the list shows. Zero means all of them.</summary>
public sealed record PlayFilter(bool ScoringOnly = false, int PlayerId = 0, int Period = 0)
{
    public IReadOnlyList<GamePlay> Apply(IEnumerable<GamePlay> plays) => plays.Where(p =>
        (!ScoringOnly || p.Scored) && (PlayerId == 0 || p.Players.Contains(PlayerId)) && (Period == 0 || p.Period == Period)).ToList();
}

/// <summary>Plays as they are stored: compressed JSON, about 7 KB a game.</summary>
public static class PlaysBlob
{
    public static byte[] Write(IReadOnlyList<GamePlay> plays)
    {
        using var bytes = new MemoryStream();
        using (var zip = new GZipStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
        using (var json = new Utf8JsonWriter(zip))
        {
            json.WriteStartArray();
            foreach (var p in plays)
            {
                json.WriteStartArray();
                json.WriteNumberValue(p.Period);
                json.WriteNumberValue(p.Remaining);
                json.WriteNumberValue(p.TeamId);
                json.WriteNumberValue(p.Scored ? 1 : 0);
                json.WriteNumberValue(p.Home);
                json.WriteNumberValue(p.Away);
                json.WriteStringValue(p.Text);
                foreach (var player in p.Players) json.WriteNumberValue(player);
                json.WriteEndArray();
            }
            json.WriteEndArray();
        }
        return bytes.ToArray();
    }

    /// <summary>Null when it can't be read; the plays are then fetched again.</summary>
    public static IReadOnlyList<GamePlay>? Read(byte[] data)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var doc = JsonDocument.Parse(zip);
            return doc.RootElement.EnumerateArray().Select(row =>
            {
                var c = row.EnumerateArray().ToArray();
                return new GamePlay(c[0].GetInt32(), c[1].GetInt32(), c[2].GetInt32(), c[6].GetString()!, c[3].GetInt32() == 1, c[4].GetInt32(), c[5].GetInt32(),
                    c.Skip(7).Select(p => p.GetInt32()).ToArray());
            }).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}
