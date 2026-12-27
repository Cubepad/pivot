namespace Pivot.Core.Live;

/// <summary>
/// When a forgotten score popup may close itself: its game has been over, Pivot's window closed and the popup left alone for
/// <see cref="After"/>. Asked every few seconds; not having been asked for a while means the PC slept, and the time starts again so
/// that the final score is seen first.
/// </summary>
public sealed class PopupRest
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Slept = TimeSpan.FromMinutes(2);

    private DateTimeOffset? _since, _asked;

    /// <summary>When the time started, for the copy of Pivot that takes the popup over.</summary>
    public DateTimeOffset? Since => _since;

    /// <summary>Goes on with the time another copy of Pivot started.</summary>
    public void GoOn(DateTimeOffset? since) => _since = since;

    /// <summary>Somebody used the popup: the time starts again.</summary>
    public void Touch() => _since = null;

    /// <param name="forgotten">The game is over and Pivot's window closed.</param>
    public bool IsOver(DateTimeOffset now, bool forgotten)
    {
        if (!forgotten || _asked is { } asked && (now < asked || now - asked > Slept)) _since = null;
        _asked = now;
        if (!forgotten) return false;
        _since ??= now;
        return now - _since >= After;
    }
}
