using Pivot.Core.Navigation;
using Xunit;

namespace Pivot.Core.Tests;

public class NavTransitionsTests
{
    [Theory]
    [InlineData("Home")]
    [InlineData("Games")]
    [InlineData("Standings")]
    [InlineData("Playoffs")]
    [InlineData("Teams")]
    [InlineData("Compare")]
    [InlineData("Saved")]
    [InlineData("Settings")]
    [InlineData("Nonsense")]
    public void Rail_pages_settings_and_unknown_tags_enter(string tag) =>
        Assert.Equal(NavTransition.Entrance, NavTransitions.For(tag, travel: false));

    [Theory]
    [InlineData("Player")]
    [InlineData("Team")]
    [InlineData("Game")]
    [InlineData("TeamCompare")]
    public void Detail_pages_drill_in(string tag) =>
        Assert.Equal(NavTransition.DrillIn, NavTransitions.For(tag, travel: false));

    [Theory]
    [InlineData("Home")]
    [InlineData("Games")]
    [InlineData("Standings")]
    [InlineData("Teams")]
    [InlineData("Compare")]
    [InlineData("Saved")]
    [InlineData("Settings")]
    [InlineData("Player")]
    [InlineData("Team")]
    [InlineData("Game")]
    [InlineData("TeamCompare")]
    [InlineData("Nonsense")]
    public void Travel_is_never_animated(string tag) =>
        Assert.Equal(NavTransition.None, NavTransitions.For(tag, travel: true));
}
