using Pivot.Core.Data;

namespace Pivot.Core.Live;

/// <summary>
/// The scores of the games being played now. The window calls <see cref="TickAsync"/> every <see cref="Interval"/> while it
/// is on screen; a tick asks the scoreboard only when a stored game has tipped off and has no result yet, and one request covers
/// the whole day. Failures back off. When a game ends, the normal NBA.com sync is asked for its result, again at growing gaps until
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
    private static readonly TimeSpan FirstSyncGap = TimeSpan.FromMinutes(2);  // NBA.com's game logs follow by minutes
    private static readonly TimeSpan LongestSyncGap = TimeSpan.FromMinutes(30);

    private readonly Func<DateOnly, CancellationToken, Task<IReadOnlyList<ScoreboardGame>>> _scoreboard;
    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly Func<Task> _syncResults;
    private readonly TimeProvider _time;
    private readonly Func<bool> _enabled, _fetchResults;
    private readonly HashSet<string> _ended = [];
    private int _busy;
    private DateTimeOffset _notBefore, _lastAnswer, _lastSync, _nextSync;
    private TimeSpan _backoff, _syncGap = FirstSyncGap;

    /// <summary>By game id. Replaced, never changed; empty when nothing is on.</summary>
    public IReadOnlyDictionary<string, LiveGame> Games { get; private set; } = new Dictionary<string, LiveGame>();

    /// <summary>The user's Live scores switch.</summary>
    public bool IsOn => _enabled();

    /// <summary>
    /// A game has ended and its result is being asked for. How often that was done is only known here: a Pivot starting afresh
    /// meanwhile would ask at once.
    /// </summary>
    public bool AwaitsResults => _enabled() && _fetchResults() && Games.Values.Any(g => g.IsFinal);

    /// <summary>When the scoreboard last answered. Set through the dispatcher.</summary>
    public DateTimeOffset? CheckedAt { get; private set; }

    /// <summary>Raised through the dispatcher after <see cref="Games"/> changed.</summary>
    public event EventHandler? Changed;

    /// <param name="scoreboard">One day's games, see <see cref="EspnScoreboard.GetAsync"/>.</param>
    /// <param name="dispatch">Runs an action on the UI thread; in place by default.</param>
    /// <param name="syncResults">Starts the normal sync, on the UI thread. It may do nothing (one already runs): it is asked again.</param>
    /// <param name="enabled">The user's Live scores switch; off means nothing is asked for or shown.</param>
    /// <param name="fetchResults">The user's switch for syncing when a game ends.</param>
    public LiveScores(Func<DateOnly, CancellationToken, Task<IReadOnlyList<ScoreboardGame>>> scoreboard, Func<PivotDb> openDb, Func<Task> syncResults,
        Action<Action>? dispatch = null, TimeProvider? time = null, Func<bool>? enabled = null, Func<bool>? fetchResults = null)
    {
        _scoreboard = scoreboard;
        _openDb = openDb;
        _syncResults = syncResults;
        _dispatch = dispatch ?? (a => a());
        _time = time ?? TimeProvider.System;
        _enabled = enabled ?? (() => true);
        _fetchResults = fetchResults ?? (() => true);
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
        if (!_enabled())
        {
            Show([]);
            return;
        }
        var now = _time.GetUtcNow();
        IReadOnlyList<AwaitedGame> on;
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
                foreach (var day in on.GroupBy(g => g.Date)) // two only around a long night
                {
                    var board = await _scoreboard(day.Key, ct).ConfigureAwait(false);
                    found.AddRange(day.Select(g => Match(g, board)).OfType<LiveGame>());
                }
                now = _time.GetUtcNow();
                (_lastAnswer, _backoff, _notBefore) = (now, TimeSpan.Zero, now + MinGap);
                var answered = now;
                _dispatch(() => CheckedAt = answered);
                Show(_enabled() ? found : []); // it may have been switched off meanwhile
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                now = _time.GetUtcNow();
                var first = EspnScoreboard.IsRefusal(ex) ? RefusedBackoff : FirstBackoff;
                _backoff = Min(_backoff == TimeSpan.Zero ? first : _backoff * 2, LongestBackoff);
                _notBefore = now + _backoff;
            }
        }
        if (now - _lastAnswer > StaleAfter) Show(Games.Values.Where(g => g.IsFinal)); // a final score can't go stale

        var ended = on.Where(g => Games.TryGetValue(g.GameId, out var live) && live.IsFinal).Select(g => g.GameId).ToList();
        if (ended.Count > 0 && _fetchResults()) AskForResults(ended, now);
    }

    /// <summary>The day's scoreboard game between the same two teams, which meet once a day at most. On a neutral court the two
    /// sources can disagree on who is at home, so the points go by team.</summary>
    private static LiveGame? Match(AwaitedGame g, IReadOnlyList<ScoreboardGame> board)
    {
        foreach (var b in board)
        {
            if (b.AwayTeamId == g.AwayTeamId && b.HomeTeamId == g.HomeTeamId) return new LiveGame(g.GameId, b.IsFinal, b.AwayPts, b.HomePts, b.Text, b.EventId);
            if (b.AwayTeamId == g.HomeTeamId && b.HomeTeamId == g.AwayTeamId) return new LiveGame(g.GameId, b.IsFinal, b.HomePts, b.AwayPts, b.Text, b.EventId);
        }
        return null;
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
        var next = games.ToDictionary(g => g.GameId);
        if (next.Count == Games.Count && next.All(g => Games.TryGetValue(g.Key, out var before) && before == g.Value)) return;
        Games = next;
        _dispatch(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
