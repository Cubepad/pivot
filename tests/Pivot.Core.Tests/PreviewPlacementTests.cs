using Pivot.Core.Layout;

namespace Pivot.Core.Tests;

public class PreviewPlacementTests
{
    private static LayoutRect Card(double x, double y) => new(x, y, 400, 140);

    [Fact]
    public void The_panel_is_twice_the_card_and_centred_on_it() =>
        Assert.Equal(new LayoutRect(400, 270, 800, 500), PreviewPlacement.Fit(Card(600, 450), 500, 1920, 1080));

    [Theory]
    [InlineData(32, 60, 12, 60)]          // top left: below the title bar
    [InlineData(1500, 900, 1108, 568)]    // bottom right
    public void The_panel_stays_inside_the_window(double x, double y, double left, double top)
    {
        var r = PreviewPlacement.Fit(Card(x, y), 500, 1920, 1080, top: 48);
        Assert.Equal((left, top), (r.X, r.Y));
    }

    [Fact]
    public void A_window_smaller_than_the_panel_gets_a_smaller_panel()
    {
        var r = PreviewPlacement.Fit(Card(32, 100), 500, 500, 400, top: 48);
        Assert.Equal(new LayoutRect(12, 60, 476, 328), r);
    }

    [Theory]
    [InlineData(200, 560)]
    [InlineData(360, 720)]
    [InlineData(700, 860)]
    public void The_width_stays_between_its_limits(double card, double width) =>
        Assert.Equal(width, PreviewPlacement.Width(card, 1920));

    [Fact]
    public void A_tiny_window_never_gives_a_negative_size()
    {
        var r = PreviewPlacement.Fit(Card(0, 0), 500, 10, 10, top: 48);
        Assert.Equal((0, 0), (r.Width, r.Height));
    }
}
