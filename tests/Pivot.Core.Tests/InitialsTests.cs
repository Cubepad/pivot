using Pivot.Core.Players;
using Xunit;

namespace Pivot.Core.Tests;

public class InitialsTests
{
    [Theory]
    [InlineData("LeBron James", "LJ")]
    [InlineData("Shaquille O'Neal", "SO")]
    [InlineData("Karl-Anthony Towns", "KT")]
    [InlineData("Nenê", "N")]
    [InlineData("  ", "")]
    [InlineData("", "")]
    [InlineData("  stephen   curry ", "SC")]
    public void From_takes_first_letters_of_first_and_last_word(string name, string expected) =>
        Assert.Equal(expected, Initials.From(name));
}
