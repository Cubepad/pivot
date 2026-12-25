using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.StatSearch;

namespace Pivot.Core.Quarters;

/// <summary>
/// The stats of single quarters and overtimes, from NBA.com. A season is ten requests, so only those a question is about are
/// fetched, one at a time and the newest question's first. They go on when the page that asked is left. Never throws.
/// </summary>
public sealed class QuarterStatsService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today, TimeProvider? time = null, TimeSpan? pause = null)
{
    /// <summary>The number the overtimes are stored under.</summary>
    public const int Overtime = 5;

    // A game's quarters can come a while after its box score, so the days before the last look are looked at again.
    private const int LateDays = 3;
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    private static readonly RequestOptions TwoTries = new(2); // somebody is waiting, so being offline shows soon
    private const int MaxFailures = 2;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _pause = pause ?? TimeSpan.FromMilliseconds(300); // leaves room for what someone is waiting for
    private readonly Lock _lock = new();
    private readonly List<string> _queue = [];
    private readonly Dictionary<string, TaskCompletionSource<bool>> _waiting = [];
    private bool _working;

    /// <summary>The seasons a question is about that can have quarters, newest first.</summary>
    public static IReadOnlyList<string> SeasonsOf(PivotDb db, StatQuery q)
    {
        var p = q.Period;
        var first = p.FirstSeason ?? (p.From is { } from ? Seasons.Current(from) : null);
        var last = p.LastSeason ?? (p.To is { } to ? Seasons.Current(to) : null);
        if (Seasons.First(q.Era) is { } era && string.CompareOrdinal(era, first) > 0) first = era;
        var only = p.Only?.Split(',');
        var careers = q.Teams ? [] : q.Players.Select(x => db.GetPlayer(x.Id)).OfType<Player>().ToList();
        return db.GetPlayedSeasons().Where(s => Seasons.HasPlayByPlay(s) && (first is null || string.CompareOrdinal(s, first) >= 0) && (last is null || string.CompareOrdinal(s, last) <= 0)
            && (only is null || only.Contains(s)) && (q.SeasonType != SeasonTypes.Cup || Seasons.StartYear(s) >= 2023)
            && (careers.Count == 0 || careers.Any(c => Seasons.StartYear(s) >= c.FromYear && Seasons.StartYear(s) <= c.ToYear))).ToList();
    }

    /// <summary>Those of the seasons that aren't stored yet, or have games that were played since.</summary>
    public IReadOnlyList<string> Lacking(PivotDb db, IEnumerable<string> seasons) => seasons.Where(s => From(db, s, out _)).ToList();

    /// <summary>Whether anything of the season is stored.</summary>
    public static bool IsStored(PivotDb db, string season) => db.GetSyncState(season, PivotDb.QuartersType)?.CompletedAt is not null;

    /// <summary>Fetches the seasons in this order, ahead of any others still waiting. Each task is true once its season is stored.</summary>
    public IReadOnlyList<Task<bool>> Fetch(IReadOnlyList<string> seasons)
    {
        lock (_lock)
        {
            var tasks = seasons.Select(s =>
            {
                if (!_waiting.TryGetValue(s, out var source)) _waiting[s] = source = new(TaskCreationOptions.RunContinuationsAsynchronously);
                else if (!_queue.Remove(s)) return (Season: "", source.Task); // being fetched right now
                return (Season: s, source.Task);
            }).ToList();
            _queue.InsertRange(0, tasks.Select(x => x.Season).Where(s => s.Length > 0));
            if (!_working && _queue.Count > 0)
            {
                _working = true;
                _ = Task.Run(WorkAsync);
            }
            return tasks.Select(x => x.Task).ToList();
        }
    }

    /// <summary>After a sync: the new games of this season, if anybody has searched its quarters.</summary>
    public async Task RefreshAsync()
    {
        try
        {
            var season = Seasons.Current(today());
            IReadOnlyList<string> due;
            using (var db = openDb()) due = IsStored(db, season) ? Lacking(db, [season]) : [];
            await Task.WhenAll(Fetch(due)).ConfigureAwait(false);
        }
        catch (Exception) { /* the next question asks again */ }
    }

    private async Task WorkAsync()
    {
        var failures = 0;
        while (true)
        {
            string season;
            lock (_lock)
            {
                if (_queue.Count == 0)
                {
                    _working = false;
                    return;
                }
                season = _queue[0];
                _queue.RemoveAt(0);
            }
            var stored = false;
            try { stored = await FetchAsync(season).ConfigureAwait(false); }
            catch (Exception) { /* offline, or an answer that makes no sense */ }
            lock (_lock)
            {
                Finish(season, stored);
                failures = stored ? 0 : failures + 1;
                if (failures < MaxFailures) continue;
                // The others would fail as well, each after its own wait.
                foreach (var other in _queue) Finish(other, false);
                _queue.Clear();
            }
        }
    }

    private void Finish(string season, bool stored)
    {
        if (_waiting.Remove(season, out var source)) source.SetResult(stored);
    }

    /// <summary>Whether something is to be fetched, and from which day: null for the whole season.</summary>
    private bool From(PivotDb db, string season, out DateOnly? from)
    {
        from = null;
        if (db.GetSyncState(season, PivotDb.QuartersType)?.CompletedAt is not { } at) return true;
        if (_time.GetUtcNow() - at < Fresh) return false;
        from = db.FirstGameWithoutQuarters(season, DateOnly.FromDateTime(at.UtcDateTime).AddDays(-LateDays));
        return from is not null;
    }

    private async Task<bool> FetchAsync(string season)
    {
        using var db = openDb();
        if (!From(db, season, out var from)) return true;
        var at = _time.GetUtcNow();
        var players = new List<IReadOnlyList<PlayerGameLine>>();
        var teams = new List<IReadOnlyList<TeamGameLine>>();
        for (var period = 1; period <= Overtime; period++)
        {
            var parameters = Parameters(season, period, from);
            var byPlayer = await client.GetAsync("playergamelogs", parameters, CancellationToken.None, TwoTries).ConfigureAwait(false);
            await Task.Delay(_pause).ConfigureAwait(false);
            var byTeam = await client.GetAsync("teamgamelogs", parameters, CancellationToken.None, TwoTries).ConfigureAwait(false);
            await Task.Delay(_pause).ConfigureAwait(false);
            if (byPlayer.Count == 0 || byTeam.Count == 0) return false;
            players.Add(Mappers.FromPlayerGameLogs(byPlayer[0], season));
            teams.Add(Mappers.FromTeamGameLogs(byTeam[0]));
            // Every game has a first quarter. A season without any is an answer gone wrong; a day's games may just not be out yet.
            if (period == 1 && from is null && (players[0].Count == 0 || teams[0].Count == 0)) return false;
        }
        // The answers have preseason and All-Star games too.
        var games = db.GetFinishedGames(season);
        db.InTransaction(d =>
        {
            d.SaveQuarters(players.Select(p => p.Where(l => games.Contains(l.GameId)).ToList()).ToList(), teams.Select(p => p.Where(l => games.Contains(l.GameId)).ToList()).ToList());
            d.SetSyncState(new SeasonSyncState(season, PivotDb.QuartersType, at, null));
            return 0;
        });
        return true;
    }

    /// <summary>Without a season type the answer has every kind of game.</summary>
    private static Dictionary<string, string> Parameters(string season, int period, DateOnly? from) => new()
    {
        ["DateFrom"] = from?.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture) ?? "", ["DateTo"] = "", ["GameSegment"] = period == Overtime ? "Overtime" : "",
        ["LastNGames"] = "0", ["LeagueID"] = "00", ["Location"] = "", ["MeasureType"] = "Base", ["Month"] = "0", ["OpponentTeamID"] = "0", ["Outcome"] = "", ["PORound"] = "0",
        ["PaceAdjust"] = "N", ["PerMode"] = "Totals", ["Period"] = period == Overtime ? "0" : period.ToString(CultureInfo.InvariantCulture), ["PlusMinus"] = "N", ["Rank"] = "N",
        ["Season"] = season, ["SeasonSegment"] = "", ["SeasonType"] = "", ["ShotClockRange"] = "", ["VsConference"] = "", ["VsDivision"] = "",
    };
}
