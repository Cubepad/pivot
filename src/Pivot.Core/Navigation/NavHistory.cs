namespace Pivot.Core.Navigation;

public sealed record NavEntry(string Tag, object? Parameter, object? State);

/// <summary>Back/forward history: a bounded list of entries plus a current index.</summary>
public sealed class NavHistory
{
    public const int Capacity = 50;

    private readonly List<NavEntry> _entries = new();
    private int _index = -1;

    public NavEntry? Current => _index >= 0 ? _entries[_index] : null;
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index >= 0 && _index < _entries.Count - 1;

    public void Push(string tag, object? parameter)
    {
        if (Current is { } cur && cur.Tag == tag && Equals(cur.Parameter, parameter)) return;

        if (_index + 1 < _entries.Count) _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);
        _entries.Add(new NavEntry(tag, parameter, null));
        if (_entries.Count > Capacity) _entries.RemoveAt(0);
        _index = _entries.Count - 1;
    }

    public void SaveState(object? state)
    {
        if (Current is { } cur) _entries[_index] = cur with { State = state };
    }

    public NavEntry? Back()
    {
        if (!CanGoBack) return null;
        _index--;
        return Current;
    }

    public NavEntry? Forward()
    {
        if (!CanGoForward) return null;
        _index++;
        return Current;
    }
}
