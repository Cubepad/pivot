namespace Pivot.Core.Images;

/// <summary>A small least-recently-used cache. Not thread-safe: callers keep it on one thread.</summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<KeyValuePair<TKey, TValue>>> _map = new();
    private readonly LinkedList<KeyValuePair<TKey, TValue>> _order = new(); // first = newest

    public LruCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public int Count => _map.Count;

    /// <summary>Finds <paramref name="key"/>; a hit makes the entry the newest.</summary>
    public bool TryGet(TKey key, out TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>Adds or replaces the entry as the newest, evicting the oldest when over capacity.</summary>
    public void Set(TKey key, TValue value)
    {
        if (_map.TryGetValue(key, out var existing)) _order.Remove(existing);
        var node = new LinkedListNode<KeyValuePair<TKey, TValue>>(new(key, value));
        _order.AddFirst(node);
        _map[key] = node;
        if (_map.Count > _capacity)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _map.Remove(oldest.Value.Key);
        }
    }
}
