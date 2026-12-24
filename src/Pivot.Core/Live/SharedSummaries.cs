namespace Pivot.Core.Live;

/// <summary>
/// One request for everyone who follows the same game: its page and any number of mini players. An answer is handed out again
/// for a few seconds, a failed one too, so none of them makes ESPN work twice.
/// </summary>
public sealed class SharedSummaries(Func<string, CancellationToken, Task<LiveBox?>> summary, TimeProvider? time = null)
{
    /// <summary>Shorter than <see cref="LiveBoxFeed.Interval"/>, so that nobody gets the answer they already have.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, (Task<LiveBox?> Answer, DateTimeOffset AskedAt)> _recent = new();

    /// <summary>Cancelling only stops the caller's own wait: others may want the answer.</summary>
    public Task<LiveBox?> GetAsync(string eventId, CancellationToken ct = default)
    {
        lock (_recent)
        {
            var now = _time.GetUtcNow();
            foreach (var old in _recent.Where(r => r.Value.Answer.IsCompleted && now - r.Value.AskedAt >= Keep).Select(r => r.Key).ToList()) _recent.Remove(old);
            if (!_recent.TryGetValue(eventId, out var kept)) _recent[eventId] = kept = (summary(eventId, CancellationToken.None), now);
            return kept.Answer.WaitAsync(ct);
        }
    }
}
