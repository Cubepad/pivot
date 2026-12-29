using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Players;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Games;

/// <summary>One unbroken stretch on the court.</summary>
/// <param name="From">Seconds since the tip-off.</param>
/// <param name="Points">The player's own in that stretch.</param>
/// <param name="PlusMinus">What the player's team won it by.</param>
public sealed record Stint(int PlayerId, int TeamId, int From, int To, int Points, int PlusMinus);

/// <summary>A player's line of the rotation chart; without stints until NBA.com has answered.</summary>
public sealed record RotationRow(int PlayerId, string Name, string ShortName, IReadOnlyList<Stint> Stints)
{
    public int Seconds => Stints.Sum(s => s.To - s.From);
}

public static class Rotations
{
    /// <summary>NBA.com's answer: a table for each team, times in tenths of a second.</summary>
    public static IReadOnlyList<Stint> From(IEnumerable<StatsTable> tables)
    {
        var stints = new List<Stint>();
        foreach (var t in tables.Where(t => t.Name is "AwayTeam" or "HomeTeam"))
            foreach (var r in t.Rows)
            {
                int Seconds(string column) => (int)Math.Round((t.Get<double?>(r, column) ?? 0) / 10);
                var (from, to) = (Seconds("IN_TIME_REAL"), Seconds("OUT_TIME_REAL"));
                if (to > from) stints.Add(new Stint(t.Get<int?>(r, "PERSON_ID") ?? 0, t.Get<int?>(r, "TEAM_ID") ?? 0, from, to, t.Get<int?>(r, "PLAYER_PTS") ?? 0, (int)(t.Get<double?>(r, "PT_DIFF") ?? 0)));
            }
        return stints.Where(s => s.PlayerId != 0).OrderBy(s => s.TeamId).ThenBy(s => s.PlayerId).ThenBy(s => s.From).ToList();
    }

    /// <summary>The team's players in the order of its box score, starters first. Stretches with no break between them become one.</summary>
    public static IReadOnlyList<RotationRow> Rows(BoxTeam team, IReadOnlyList<Stint> stints)
    {
        var mine = stints.Where(s => s.TeamId == team.TeamId).ToLookup(s => s.PlayerId);
        var players = team.Starters.Concat(team.Bench).Where(p => p.Min.Length > 0 || mine.Contains(p.PlayerId)).ToList();
        var names = ShortNames.Of(players.Select(p => p.Name));
        return players.Select(p => new RotationRow(p.PlayerId, p.Name, names[p.Name], Join(mine[p.PlayerId]))).ToList();
    }

    private static IReadOnlyList<Stint> Join(IEnumerable<Stint> stints)
    {
        var joined = new List<Stint>();
        foreach (var s in stints.OrderBy(s => s.From))
        {
            if (joined.Count > 0 && joined[^1] is var last && s.From <= last.To)
                joined[^1] = last with { To = Math.Max(last.To, s.To), Points = last.Points + s.Points, PlusMinus = last.PlusMinus + s.PlusMinus };
            else joined.Add(s);
        }
        return joined;
    }

    /// <summary>"Q2 8:11"; the end of a period is that period's 0:00, not the next one's start.</summary>
    /// <param name="end">The time closes a stretch rather than opening one.</param>
    public static string At(int elapsed, bool end = false)
    {
        var (period, start) = (1, 0);
        while (elapsed > start + Clock.PeriodLength(period) || !end && elapsed == start + Clock.PeriodLength(period)) start += Clock.PeriodLength(period++);
        return $"{Clock.PeriodLabel(period)} {Clock.Format(start + Clock.PeriodLength(period) - elapsed)}";
    }

    /// <summary>How many periods the game had, from when the last player left the court.</summary>
    public static int Periods(IReadOnlyList<Stint> stints)
    {
        var (end, periods) = (stints.Select(s => s.To).DefaultIfEmpty(0).Max(), 4);
        for (var total = 4 * 720; total < end; total += 300) periods++;
        return periods;
    }
}

/// <summary>Stints as they are stored: compressed JSON, about 1 KB a game.</summary>
public static class RotationBlob
{
    public static byte[] Write(IReadOnlyList<Stint> stints)
    {
        using var bytes = new MemoryStream();
        using (var zip = new GZipStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
            JsonSerializer.Serialize(zip, stints.Select(s => new[] { s.PlayerId, s.TeamId, s.From, s.To, s.Points, s.PlusMinus }));
        return bytes.ToArray();
    }

    /// <summary>Null when it can't be read; the stints are then fetched again.</summary>
    public static IReadOnlyList<Stint>? Read(byte[] data)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<int[][]>(zip)?.Select(c => new Stint(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IndexOutOfRangeException) { return null; }
    }
}

/// <summary>Who was on the court when, from NBA.com: fetched the first time a finished game's page is open, then kept. Never throws.</summary>
public sealed class RotationService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<Stint>?>>> _inFlight = new();

    /// <summary>Empty when NBA.com has none for the game; null when it couldn't be asked.</summary>
    public Task<IReadOnlyList<Stint>?> GetAsync(string gameId)
    {
        Lazy<Task<IReadOnlyList<Stint>?>>? mine = null;
        mine = new(() => Task.Run(async () =>
        {
            try { return await RunAsync(gameId).ConfigureAwait(false); }
            catch (Exception) { return null; }
            finally { _inFlight.TryRemove(KeyValuePair.Create(gameId, mine!)); }
        }));
        return _inFlight.GetOrAdd(gameId, mine).Value;
    }

    private async Task<IReadOnlyList<Stint>?> RunAsync(string gameId)
    {
        using (var db = openDb())
        {
            if (db.GetRotation(gameId) is { } stored) return stored;
            if (db.GetGame(gameId) is not { HomePts: not null, AwayPts: not null } game || !Seasons.HasPlayByPlay(game.Season)) return [];
        }
        var query = new Dictionary<string, string> { ["GameID"] = gameId, ["LeagueID"] = "00" };
        var stints = Rotations.From(await client.GetAsync("gamerotation", query, CancellationToken.None, RequestOptions.OnDemand).ConfigureAwait(false));
        if (stints.Count > 0)
            try { using var db = openDb(); db.SaveRotation(gameId, stints, _time.GetUtcNow()); }
            catch (Exception) { /* couldn't keep it; what was fetched is still good */ }
        return stints;
    }
}
