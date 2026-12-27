namespace Pivot.Core.Live;

/// <summary>
/// When Pivot, closed with only its score popup open, may start itself again as that popup alone, which needs a third of the memory:
/// after <see cref="After"/> of nothing else going on. Asked every few seconds; not having been asked for a while means the PC slept,
/// and the time starts again so that the network is back first.
/// </summary>
public sealed class PopupAlone
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Slept = TimeSpan.FromMinutes(2), AgainAfter = TimeSpan.FromMinutes(10);

    private DateTimeOffset? _since, _asked, _notBefore;

    /// <summary>It didn't work out. Not again for a while, or a start that can't succeed would be tried all evening.</summary>
    public void Failed(DateTimeOffset now) => _notBefore = now + AgainAfter;

    /// <param name="idle">Pivot's window is closed, the popup is the only small one, and nothing is being fetched or waited for.</param>
    public bool IsDue(DateTimeOffset now, bool idle)
    {
        if (!idle || _asked is { } asked && (now < asked || now - asked > Slept)) _since = null;
        _asked = now;
        if (!idle) return false;
        _since ??= now;
        return now - _since >= After && !(now < _notBefore);
    }
}
