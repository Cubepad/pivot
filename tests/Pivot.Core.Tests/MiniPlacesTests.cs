using Pivot.Core.Layout;
using Xunit;

namespace Pivot.Core.Tests;

public class MiniPlacesTests
{
    private static readonly Place Screen = new(1920, 0, 1920, 1040); // the second screen

    private static Place Next(params Place[] taken) => MiniPlaces.Next(Screen, 420, 660, 8, 32, taken);

    [Fact]
    public void Starts_bottom_right_and_goes_left()
    {
        var first = Next();
        Assert.Equal(new Place(3412, 372, 420, 660), first);
        var second = Next(first);
        Assert.Equal(new Place(2984, 372, 420, 660), second);
        Assert.Equal(first, Next(second)); // the corner is free again
        Assert.Equal(first, Next(new Place(1920, 0, 420, 300))); // moved away
    }

    [Fact]
    public void Without_a_free_place_it_steps_up_and_left()
    {
        Assert.Equal(new Place(3380, 340, 420, 660), Next(Screen));
    }

    [Fact]
    public void Never_leaves_a_small_screen()
    {
        Assert.Equal(new Place(0, 0, 400, 500), MiniPlaces.Next(new Place(0, 0, 400, 500), 420, 660, 8, 32, []));
    }
}
