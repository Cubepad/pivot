using Pivot.Core.Layout;
using Pivot.Core.Live;
using Xunit;

namespace Pivot.Core.Tests;

public class PopupTests
{
    private static readonly Place Screen = new(1920, 0, 1920, 1040); // the second screen

    private static Place At(string place, params Place[] taken) => PopupPlaces.Next(place, Screen, 320, 136, 8, taken);

    [Theory]
    [InlineData("BottomRight", 3512, 896)]
    [InlineData("BottomCentre", 2720, 896)]
    [InlineData("BottomLeft", 1928, 896)]
    [InlineData("TopRight", 3512, 8)]
    [InlineData("TopCentre", 2720, 8)]
    [InlineData("TopLeft", 1928, 8)]
    public void Fixed_places(string place, int x, int y)
    {
        Assert.Contains(place, PopupPlaces.All);
        Assert.Equal(new Place(x, y, 320, 136), At(place));
    }

    [Fact]
    public void It_stands_beside_mini_players_in_the_way()
    {
        var mini = new Place(3412, 372, 420, 660);
        Assert.Equal(3412 - 8 - 320, At("BottomRight", mini).X);
        var second = new Place(2984, 372, 420, 660);
        Assert.Equal(2984 - 8 - 320, At("BottomRight", mini, second).X);
        Assert.Equal(3512, At("TopRight", mini).X); // above it there is room
        Assert.Equal(1928 + 420 + 8, At("BottomLeft", new Place(1928, 372, 420, 660)).X);
        Assert.Equal(2700 + 100 + 8, At("BottomCentre", new Place(2700, 900, 100, 100)).X); // the nearer side
        Assert.Equal(new Place(3512, 896, 320, 136), At("BottomRight", Screen)); // no room at all
    }

    [Fact]
    public void It_never_leaves_a_small_screen()
    {
        foreach (var place in PopupPlaces.All)
            Assert.Equal(new Place(0, 0, 300, 100), PopupPlaces.Next(place, new Place(0, 0, 300, 100), 320, 136, 8, []));
    }

    [Fact]
    public void A_corner_stays_a_corner_on_another_screen()
    {
        var small = new Place(0, 40, 1280, 680);
        foreach (var (x, y) in new[] { (1920, 0), (3520, 0), (1920, 904), (3520, 904) })
        {
            var spot = PopupSpot.Of(Screen, new Place(x, y, 320, 136));
            Assert.Equal(new Place(x, y, 320, 136), spot.On(Screen, 320, 136));
            Assert.Equal(new Place(x == 1920 ? 0 : 1280 - 480, y == 0 ? 40 : 720 - 204, 480, 204), spot.On(small, 480, 204)); // another scaling too
        }
        Assert.Equal((2880, 520), (PopupSpot.Of(Screen, new Place(2000, 10, 320, 136)).ScreenX, PopupSpot.Of(Screen, new Place(2000, 10, 320, 136)).ScreenY));
    }

    [Fact]
    public void Half_off_the_screen_comes_back_onto_it()
    {
        Assert.Equal(new Place(3520, 904, 320, 136), PopupSpot.Of(Screen, new Place(3700, 1000, 320, 136)).On(Screen, 320, 136));
        Assert.Equal(new Place(0, 0, 100, 100), PopupSpot.Of(Screen, new Place(3700, 1000, 320, 136)).On(new Place(0, 0, 100, 100), 320, 136));
    }

    [Fact]
    public void A_spot_is_stored_and_read_back()
    {
        var spot = PopupSpot.Of(new Place(-1920, -200, 1920, 1040), new Place(-1500, 300, 320, 136));
        var read = PopupSpot.Parse(spot.Text)!.Value;
        Assert.Equal((-960, 320), (read.ScreenX, read.ScreenY));
        Assert.Equal(new Place(-1500, 300, 320, 136), read.On(new Place(-1920, -200, 1920, 1040), 320, 136));
        foreach (var bad in new[] { null, "", "1 2", "0.5 1.5 0 0", "-0.5 0 0 0", "a b c d", "NaN 0 0 0" }) Assert.Null(PopupSpot.Parse(bad));
    }

    // ---- Scoring ----

    private static ScoreCard Card(int? away, int? home, bool live = true, string id = "G1") =>
        new(id, "2026-27", "", live, false, new ScoreTeam(1, "A", "A", away, false, null), new ScoreTeam(2, "H", "H", home, false, null));

    [Fact]
    public void Who_scored()
    {
        Assert.Equal((true, false), Card(12, 8).Scored(Card(10, 8)));
        Assert.Equal((true, true), Card(12, 11).Scored(Card(10, 8)));
        Assert.Equal((false, true), Card(10, 9, live: false).Scored(Card(10, 8))); // the last basket comes with the final
        Assert.Equal((false, false), Card(10, 8).Scored(Card(10, 8)));
        Assert.Equal((false, false), Card(9, 8).Scored(Card(10, 8))); // corrected
        Assert.Equal((false, false), Card(12, 8).Scored(null));
        Assert.Equal((false, false), Card(12, 8).Scored(Card(10, 8, live: false))); // was out of date
        Assert.Equal((false, false), Card(12, 8).Scored(Card(10, 8, id: "G2")));
        Assert.Equal((false, false), Card(0, 0).Scored(Card(null, null, live: false)));
    }

    // ---- Closing itself ----

    private DateTimeOffset _now = new(2026, 12, 27, 4, 0, 0, TimeSpan.Zero);

    /// <summary>Asks every 15 seconds for a while, as the app does; whether any answer was yes.</summary>
    private bool Wait(PopupRest rest, double minutes, bool forgotten = true)
    {
        var over = false;
        for (var end = _now.AddMinutes(minutes); _now < end; _now = _now.AddSeconds(15)) over |= rest.IsOver(_now, forgotten);
        return over;
    }

    [Fact]
    public void A_forgotten_popup_closes_after_half_an_hour()
    {
        var rest = new PopupRest();
        Assert.False(Wait(rest, 120, forgotten: false)); // the game is on, or Pivot open
        Assert.False(Wait(rest, 30));
        Assert.True(rest.IsOver(_now, true));
    }

    [Fact]
    public void Using_it_opening_Pivot_or_waking_the_PC_starts_the_time_again()
    {
        var rest = new PopupRest();
        Assert.False(Wait(rest, 29));
        rest.Touch();
        Assert.False(Wait(rest, 29));
        Assert.False(Wait(rest, 1, forgotten: false));
        Assert.False(Wait(rest, 29));
        _now = _now.AddHours(8);
        Assert.False(Wait(rest, 30));
        Assert.True(Wait(rest, 1));
    }
}
