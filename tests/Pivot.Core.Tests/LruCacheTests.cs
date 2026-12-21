using Pivot.Core.Images;

namespace Pivot.Core.Tests;

public class LruCacheTests
{
    [Fact]
    public void Set_beyond_capacity_evicts_the_least_recently_used()
    {
        var c = new LruCache<string, int>(2);
        c.Set("a", 1); c.Set("b", 2); c.Set("c", 3);
        Assert.False(c.TryGet("a", out _));
        Assert.True(c.TryGet("b", out var b)); Assert.Equal(2, b);
        Assert.True(c.TryGet("c", out var cv)); Assert.Equal(3, cv);
        Assert.Equal(2, c.Count);
    }

    [Fact]
    public void TryGet_refreshes_recency()
    {
        var c = new LruCache<string, int>(2);
        c.Set("a", 1); c.Set("b", 2);
        Assert.True(c.TryGet("a", out _));
        c.Set("c", 3);
        Assert.False(c.TryGet("b", out _));
        Assert.True(c.TryGet("a", out _));
    }

    [Fact]
    public void Set_existing_key_replaces_value_without_growing()
    {
        var c = new LruCache<string, int>(2);
        c.Set("a", 1); c.Set("b", 2); c.Set("a", 9);
        Assert.Equal(2, c.Count);
        Assert.True(c.TryGet("a", out var a)); Assert.Equal(9, a);
        c.Set("c", 3); // b is now the oldest
        Assert.False(c.TryGet("b", out _));
    }

    [Fact]
    public void Capacity_below_one_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<string, int>(0));
    }
}
