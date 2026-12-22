using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Live;

/// <summary>
/// The scores of the games being played now. The window calls <see cref="TickAsync"/> every <see cref="Interval"/> while it
/// is on screen; a tick asks NBA.com only when a stored game has tipped off and has no result yet, and one request covers
/// the whole day. Failures back off. When a game ends, the normal sync is asked for its result, again at growing gaps until
/// it is stored. Nothing here is written to the database.
/// </summary>
public sealed class LiveScores
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(20);       // showing the window again ticks at once
    private static readonly TimeSpan LongestGame = TimeSpan.FromHours(6);     // after this a game without a result isn't live
    private static readonly TimeSpan FirstBackoff = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RefusedBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);    // a frozen score is worse than none
    private static readonly TimeSpan FirstSyncGap = TimeSpan.FromMinutes(2);  // the game logs follow the scoreboard by a little
    private static readonly TimeSpan LongestSyncGap = TimeSpan.FromMinutes(30);

    private readonly INbaStatsClient _client;
    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly Func<Task> _syncResults;
    private readonly TimeProvider _time;
    private readonly HashSet<string> _ended = [];
    private int _busy;
    private DateTimeOffset _notBefore, _lastAnswer, _lastSync, _nextSync;
    private TimeSpan _backoff, _syncGap = FirstSyncGap;

    /// <summary>By game id. Replaced, never changed; empty when nothing is on.</summary>
    public IReadOnlyDictionary<string, LiveGame> Games { get; private set; } = new Dictionary<string, LiveGame>();

    /// <summary>Raised through the dispatcher after <see cref="Games"/> changed.</summary>
    public event EventHandler? Changed;

    /// <param name="dispatch">Runs an action on the UI thread; in place by default.</param>
    /// <param name="syncResults">Starts the normal sync, on the UI thread. It may do nothing (one already runs): it is asked again.</param>
    public LiveScores(INbaStatsClient client, Func<PivotDb> openDb, Func<Task> syncResults,
        Action<Action>? dispatch = null, TimeProvider? time = null)
    {
        _client = client;
        _openDb = openDb;
        _syncResults = syncResults;
        _dispatch = dispatch ?? (a => a());
        _time = time ?? TimeProvider.System;
    }

    /// <summary>One look at the scoreboard, if one is due. Never throws; does nothing while the last one still runs.</summary>
    public async Task TickAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try { await Task.Run(() => LookAsync(ct), ct).ConfigureAwait(false); }
        catch (Exception) { /* live scores are an extra: the cards keep what the database says */ }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private async Task LookAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        IReadOnlyList<(string GameId, DateOnly Date)> on;
        using (var db = _openDb()) on = db.GetGamesAwaitingResult(now - LongestGame, now);
        if (on.Count == 0)
        {
            Show([]);
            return;
        }

        // Once every game is over there is nothing left to follow, only results to wait for.
        if (now >= _notBefore && !on.All(g => Games.TryGetValue(g.GameId, out var known) && known.IsFinal))
        {
            try
            {
                var found = new List<LiveGame>();
                foreach (var day in on.Select(g => g.Date).Distinct()) // two only around a long night
                    found.AddRange(LiveScoreboard.Parse(await _client.GetJsonAsync("scoreboardv3", new Dictionary<string, string>
                    {
                        ["GameDate"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ["LeagueID"] = "00",
                    }, ct, RequestOptions.OnDemand).ConfigureAwait(false)));
                now = _time.GetUtcNow();
                (_lastAnswer, _backoff, _notBefore) = (now, TimeSpan.Zero, now + MinGap);
                var waiting = on.Select(g => g.GameId).ToHashSet();
                Show(found.Where(g => waiting.Contains(g.GameId)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                now = _time.GetUtcNow();
                // 403 and 429 are NBA.com asking for fewer requests: wait longer from the start.
                var first = ex is NbaApiException { StatusCode: 403 or 429 } ? RefusedBackoff : FirstBackoff;
                _backoff = Min(_backoff == TimeSpan.Zero ? first : _backoff * 2, LongestBackoff);
                _notBefore = now + _backoff;
            }
        }
        if (now - _lastAnswer > StaleAfter) Show(Games.Values.Where(g => g.IsFinal)); // a final score can't go stale

        var ended = on.Where(g => Games.TryGetValue(g.GameId, out var live) && live.IsFinal).Select(g => g.GameId).ToList();
        if (ended.Count > 0) AskForResults(ended, now);
    }

    private void AskForResults(List<string> ended, DateTimeOffset now)
    {
        var isNew = false;
        foreach (var id in ended) isNew |= _ended.Add(id);
        if (isNew) (_syncGap, _nextSync) = (FirstSyncGap, _lastSync + FirstSyncGap);
        if (now < _nextSync) return;
        (_lastSync, _nextSync) = (now, now + _syncGap);
        _syncGap = Min(_syncGap * 2, LongestSyncGap);
        _dispatch(() => _ = _syncResults());
    }

    private void Show(IEnumerable<LiveGame> games)
    {
        var next = games.GroupBy(g => g.GameId).ToDictionary(g => g.Key, g => g.First());
        if (next.Count == Games.Count && next.All(g => Games.TryGetValue(g.Key, out var before) && before == g.Value)) return;
        Games = next;
        _dispatch(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
