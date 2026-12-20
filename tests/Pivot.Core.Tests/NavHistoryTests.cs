using Pivot.Core.Navigation;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class NavHistoryTests
{
    private static NavHistory Of(params string[] tags)
    {
        var h = new NavHistory();
        foreach (var t in tags) h.Push(t, null);
        return h;
    }

    [Fact]
    public void Push_back_forward_walk_the_list()
    {
        var h = Of("A", "B", "C");
        Assert.Equal("B", h.Back()!.Tag);
        Assert.Equal("A", h.Back()!.Tag);
        Assert.False(h.CanGoBack);
        Assert.Null(h.Back());
        Assert.Equal("A", h.Current!.Tag);
        Assert.Equal("B", h.Forward()!.Tag);
    }

    [Fact]
    public void Push_after_back_drops_forward_entries()
    {
        var h = Of("A", "B", "C");
        h.Back();
        h.Push("D", null);
        Assert.False(h.CanGoForward);
        Assert.Equal("B", h.Back()!.Tag);
    }

    [Fact]
    public void Same_tag_and_parameter_is_not_pushed()
    {
        var h = new NavHistory();
        h.Push("Team", new TeamRef(5, "2025-26"));
        h.Push("Team", new TeamRef(5, "2025-26"));
        Assert.False(h.CanGoBack);
    }

    [Fact]
    public void State_is_kept_per_entry()
    {
        var h = new NavHistory();
        h.Push("A", null);
        h.SaveState("s1");
        h.Push("B", null);
        Assert.Equal("s1", h.Back()!.State);
        Assert.Equal("s1", h.Current!.State);
        Assert.Null(h.Forward()!.State);
    }

    [Fact]
    public void Capacity_drops_the_oldest()
    {
        var h = new NavHistory();
        for (var i = 0; i < 51; i++) h.Push("P", i);
        for (var i = 0; i < 49; i++) Assert.NotNull(h.Back());
        Assert.Equal(1, h.Current!.Parameter);
        Assert.False(h.CanGoBack);
    }
}
