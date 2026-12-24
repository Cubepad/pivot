namespace Pivot.Core.Live;

/// <summary>
/// Follows one game's box score while its page is on screen. The page asks every <see cref="Interval"/>; failures back off, and
/// after the final whistle one more answer is enough. Nothing is stored: results and stats come from NBA.com's sync.
/// </summary>
public sealed class LiveBoxFeed(Func<string, CancellationToken, Task<LiveBox?>> summary, TimeProvider? time = null)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RefusedBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private string _event = "";
    private DateTimeOffset _notBefore;
    private TimeSpan _backoff;
    private bool _busy;

    /// <summary>The last answer; null before the first.</summary>
    public LiveBox? Box { get; private set; }

    /// <summary>When <see cref="Box"/> arrived.</summary>
    public DateTimeOffset AnsweredAt { get; private set; }

    /// <summary>ESPN hasn't answered for minutes while the game went on.</summary>
    public bool IsStale => Box is { Score.IsFinal: false } && _time.GetUtcNow() - AnsweredAt > StaleAfter;

    /// <summary>The game's first request has come back, with a box score or without.</summary>
    public bool HasAsked { get; private set; }

    /// <summary>The last request failed.</summary>
    public bool HasFailed => _backoff > TimeSpan.Zero;

    public void Clear()
    {
        _event = "";
        HasAsked = false;
        Box = null;
        (_notBefore, _backoff) = (default, TimeSpan.Zero);
    }

    /// <summary>Asks if it is time to. Call it from one thread; it comes back there. Never throws.</summary>
    /// <returns>Whether there is a new answer.</returns>
    public async Task<bool> TickAsync(string eventId, CancellationToken ct = default)
    {
        if (eventId.Length == 0) return false;
        if (eventId != _event)
        {
            Clear();
            _event = eventId;
        }
        if (_busy || Box is { Score.IsFinal: true } || _time.GetUtcNow() < _notBefore) return false;
        _busy = true;
        try
        {
            var box = await Task.Run(() => summary(eventId, ct), ct);
            if (eventId != _event) return false; // another game meanwhile, or cleared
            HasAsked = true;
            (_backoff, _notBefore) = (TimeSpan.Zero, _time.GetUtcNow() + MinGap);
            if (box is null) return false;
            (Box, AnsweredAt) = (box, _time.GetUtcNow());
            return true;
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested || eventId != _event) return false;
            HasAsked = true;
            var next = _backoff == TimeSpan.Zero ? EspnScoreboard.IsRefusal(ex) ? RefusedBackoff : FirstBackoff : 2 * _backoff;
            _backoff = next < LongestBackoff ? next : LongestBackoff;
            _notBefore = _time.GetUtcNow() + _backoff;
            return false;
        }
        finally { _busy = false; }
    }
}
