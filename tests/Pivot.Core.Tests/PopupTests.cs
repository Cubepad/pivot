using Pivot.Core.Layout;
using Pivot.Core.Live;
using Pivot.Core.ViewModels;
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
        Assert.Equal((2, 0), Card(12, 8).Gained(Card(10, 8)));
        Assert.Equal((2, 3), Card(12, 11).Gained(Card(10, 8)));
        Assert.Equal((0, 1), Card(10, 9, live: false).Gained(Card(10, 8))); // the last basket comes with the final
        Assert.Equal((-1, 0), Card(9, 8).Gained(Card(10, 8))); // corrected
        Assert.Equal((0, 0), Card(12, 8).Gained(null));
        Assert.Equal((0, 0), Card(12, 8).Gained(Card(10, 8, live: false))); // was out of date
        Assert.Equal((0, 0), Card(12, 8).Gained(Card(10, 8, id: "G2")));
        Assert.Equal((0, 0), Card(0, 0).Gained(Card(null, null, live: false)));
    }

    private static IReadOnlyList<BoxTeam> Box(params (string Name, int Pts)[] away)
    {
        BoxRow Row(string name, int pts) => new(0, name, "", "", pts, null, null, null, null, null, null, "", "", "", "");
        BoxTeam Team(int id, params (string Name, int Pts)[] rows) => new(id, "", "", id == 2, rows.Take(1).Select(r => Row(r.Name, r.Pts)).ToList(), rows.Skip(1).Select(r => Row(r.Name, r.Pts)).ToList(), true, Row("", 0));
        return [Team(1, away), Team(2, ("Home", 8))];
    }

    private static string Said(TeamNews news) => (news.Scored ? "scored " : "") + string.Join(" / ", news.Lines.Select(l => $"{l.Plus} {l.Text}".Trim()));

    [Fact]
    public void Who_scored_by_name()
    {
        var watch = new ScoreWatch();
        Assert.False(watch.Look(Card(10, 8), Box(("Luka", 10), ("Ayton", 0))).Away.IsNews); // the first look
        var (away, home) = watch.Look(Card(13, 8), Box(("Luka", 13), ("Ayton", 0)));
        Assert.Equal("scored +3 Luka / now 13 pts", Said(away));
        Assert.False(home.IsNews);
        Assert.Equal("scored +3 Ayton / +2 Luka", Said(watch.Look(Card(18, 8), Box(("Luka", 15), ("Ayton", 3))).Away));
        Assert.Equal("scored +2 Ayton / +2 2 others", Said(watch.Look(Card(22, 8), Box(("Luka", 16), ("Ayton", 5), ("New", 1))).Away));
        Assert.False(watch.Look(Card(22, 8), Box(("Luka", 16), ("Ayton", 5), ("New", 1))).Away.IsNews);
    }

    [Fact]
    public void A_long_name_is_shortened()
    {
        Assert.Equal("+3 Gilgeous-Alexander / +2 Karl-Anthony Towns",
            Said(new TeamNews(false, [new("Shai Gilgeous-Alexander", 3, 30), new("Karl-Anthony Towns", 2, 20)])));
    }

    [Fact]
    public void A_name_can_come_after_the_score_or_before_it()
    {
        var watch = new ScoreWatch();
        watch.Look(Card(10, 8), Box(("Luka", 10)));
        Assert.Equal("scored ", Said(watch.Look(Card(12, 8), Box(("Luka", 10))).Away));
        Assert.Equal("+2 Luka / now 12 pts", Said(watch.Look(Card(12, 8), Box(("Luka", 12))).Away));

        Assert.False(watch.Look(Card(12, 8), Box(("Luka", 15))).Away.IsNews);
        Assert.Equal("scored +3 Luka / now 15 pts", Said(watch.Look(Card(15, 8), Box(("Luka", 15))).Away));
    }

    [Fact]
    public void Names_that_keep_coming_a_look_late_are_all_told()
    {
        var watch = new ScoreWatch();
        watch.Look(Card(10, 8), Box(("Luka", 10), ("Ayton", 0)));
        Assert.Equal("scored ", Said(watch.Look(Card(12, 8), Box(("Luka", 10), ("Ayton", 0))).Away));
        Assert.Equal("scored +2 Luka / now 12 pts", Said(watch.Look(Card(15, 8), Box(("Luka", 12), ("Ayton", 0))).Away));
        Assert.Equal("+3 Ayton / now 3 pts", Said(watch.Look(Card(15, 8), Box(("Luka", 12), ("Ayton", 3))).Away));
        // As seen on 26 December: a two first given as a three.
        Assert.Equal("scored +3 Luka / now 15 pts", Said(watch.Look(Card(17, 8), Box(("Luka", 15), ("Ayton", 3))).Away));
        Assert.False(watch.Look(Card(17, 8), Box(("Luka", 14), ("Ayton", 3))).Away.IsNews);
    }

    [Fact]
    public void A_correction_or_a_first_box_score_names_nobody()
    {
        var watch = new ScoreWatch();
        watch.Look(Card(10, 8), []);
        Assert.False(watch.Look(Card(10, 8), Box(("Luka", 10), ("Ayton", 0))).Away.IsNews); // everyone's points so far
        Assert.False(watch.Look(Card(10, 8), Box(("Luka", 8), ("Ayton", 2))).Away.IsNews); // given to somebody else
        Assert.Equal("scored +1 Luka / now 9 pts", Said(watch.Look(Card(11, 8), Box(("Luka", 9), ("Ayton", 2))).Away));
        Assert.False(watch.Look(Card(20, 8, live: false), Box(("Luka", 9), ("Ayton", 2))).Home.IsNews);
        Assert.False(watch.Look(Card(30, 8), Box(("Luka", 28), ("Ayton", 2))).Away.IsNews); // was out of date
        Assert.False(watch.Look(Card(40, 8, id: "G2"), Box(("Luka", 38), ("Ayton", 2))).Away.IsNews);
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

    [Fact]
    public void Another_copy_of_Pivot_goes_on_with_the_time()
    {
        var rest = new PopupRest();
        Assert.False(Wait(rest, 20));
        var next = new PopupRest();
        next.GoOn(rest.Since);
        Assert.False(Wait(next, 10));
        Assert.True(next.IsOver(_now, true));
    }

    // ---- Starting again as the popup alone ----

    /// <summary>Asks every 10 seconds for a while, as the app does; whether any answer was yes.</summary>
    private bool Ask(PopupAlone rule, double minutes, bool idle = true)
    {
        var due = false;
        for (var end = _now.AddMinutes(minutes); _now < end; _now = _now.AddSeconds(10)) due |= rule.IsDue(_now, idle);
        return due;
    }

    [Fact]
    public void Closed_for_a_minute_Pivot_may_start_again_as_the_popup()
    {
        var rule = new PopupAlone();
        Assert.False(Ask(rule, 60, idle: false));
        Assert.False(Ask(rule, 1));
        Assert.True(rule.IsDue(_now, true));
    }

    [Fact]
    public void Coming_back_to_Pivot_or_waking_the_PC_starts_the_minute_again()
    {
        var rule = new PopupAlone();
        Assert.False(Ask(rule, 0.9));
        Assert.False(rule.IsDue(_now, false));
        Assert.False(Ask(rule, 1));
        _now = _now.AddHours(8);
        Assert.False(Ask(rule, 1));
        Assert.True(Ask(rule, 0.5));
    }

    [Fact]
    public void After_a_failure_it_waits_ten_minutes()
    {
        var rule = new PopupAlone();
        Assert.True(Ask(rule, 1.5));
        rule.Failed(_now);
        Assert.False(Ask(rule, 10));
        Assert.True(rule.IsDue(_now, true));
    }

    // ---- Mentioning another game ----

    private HintGame On(string id, string text, int away, int home, bool favourite = false) =>
        new(new(id, $"{id} {away}-{home}", text), new(id, text.StartsWith("Final", StringComparison.Ordinal), away, home, text), null, favourite);

    private HintGame ToCome(string id, double hours, bool favourite = false) => new(new(id, id, "20:00"), null, _now.AddHours(hours), favourite);

    private string Look(PopupHints hints, bool isOver, params HintGame[] games) =>
        hints.Look(games, "Mine", isOver, _now) is { } h ? $"{h.Label} {h.GameId}" : "";

    [Theory]
    [InlineData("Q4 5:00", true)]
    [InlineData("Q4 0:07", true)]
    [InlineData("End of Q4", true)]
    [InlineData("OT1 5:00", true)]
    [InlineData("End of OT2", true)]
    [InlineData("Q4 5:01", false)]
    [InlineData("Q4 12:00", false)]
    [InlineData("Q3 1:00", false)]
    [InlineData("End of Q3", false)]
    [InlineData("Half-time", false)]
    [InlineData("Q4", false)]
    [InlineData("Final", false)]
    public void The_last_minutes(string text, bool late) => Assert.Equal(late, PopupHints.IsLate(text));

    [Fact]
    public void A_close_game_is_mentioned_until_it_is_decided()
    {
        var hints = new PopupHints();
        Assert.Equal("", Look(hints, false, On("Mine", "Q4 1:00", 90, 90), On("A", "Q3 1:00", 80, 80), On("B", "Q4 3:00", 90, 96), ToCome("C", 1)));
        Assert.Equal("Close game B", Look(hints, false, On("B", "Q4 2:40", 91, 96)));
        Assert.Equal("Close game B", Look(hints, false, On("B", "Q4 2:10", 91, 99))); // not away and back with every basket
        Assert.Equal("", Look(hints, false, On("B", "Q4 1:50", 91, 100)));
        Assert.Equal("", Look(hints, false, On("B", "Q4 1:30", 92, 100)));
        Assert.Equal("Close game B", Look(hints, false, On("B", "Q4 0:50", 97, 100)));
        Assert.Equal("", Look(hints, false, On("B", "Final", 99, 100)));
    }

    [Fact]
    public void Of_several_close_games_the_favourites_go_first_and_the_one_mentioned_stays()
    {
        HintGame a = On("A", "Q4 3:00", 90, 94), b = On("B", "Q4 3:00", 90, 91), mine = On("C", "Q4 3:00", 90, 95, favourite: true);
        Assert.Equal("Close game B", Look(new(), false, a, b));
        Assert.Equal("Close game C", Look(new(), false, a, b, mine));
        var hints = new PopupHints();
        Assert.Equal("Close game A", Look(hints, false, a));
        Assert.Equal("Close game A", Look(hints, false, a, b, mine));
        hints.Hide("A");
        Assert.Equal("Close game C", Look(hints, false, a, b, mine));
    }

    [Fact]
    public void After_the_final_it_offers_a_game_that_is_on_and_then_one_to_come()
    {
        HintGame far = On("A", "Q2 3:00", 50, 70), near = On("B", "Q1 3:00", 20, 22), later = ToCome("C", 2), soon = ToCome("D", 1), mine = ToCome("E", 3, favourite: true);
        Assert.Equal("", Look(new(), false, far, near, later));
        Assert.Equal("On now B", Look(new(), true, far, near, later));
        Assert.Equal("On now A", Look(new(), true, far with { IsFavourite = true }, near));
        Assert.Equal("Next D", Look(new(), true, later, soon));
        Assert.Equal("Next E", Look(new(), true, later, soon, mine));
        Assert.Equal("Close game F", Look(new(), true, near, On("F", "OT1 2:00", 110, 111)));
        Assert.Equal("", Look(new(), true, On("Mine", "Final", 99, 90), On("G", "Final", 80, 90), ToCome("H", -1)));
    }

    [Fact]
    public void Either_can_be_switched_off()
    {
        HintGame close = On("A", "Q4 3:00", 90, 91), later = ToCome("B", 1);
        HintKind? Kind(bool isOver, bool closeOn, bool nextOn, params HintGame[] games) => new PopupHints().Look(games, "Mine", isOver, _now, closeOn, nextOn)?.Kind;
        Assert.Null(Kind(false, false, true, close));
        Assert.Equal(HintKind.On, Kind(true, false, true, close, later)); // still a game that is on
        Assert.Equal(HintKind.Close, Kind(true, true, false, close, later));
        Assert.Null(Kind(true, true, false, later));
        Assert.Null(Kind(true, false, false, close, later));
    }

    [Fact]
    public void Another_copy_of_Pivot_mentions_the_same_game_and_keeps_quiet_about_the_same_ones()
    {
        HintGame a = On("A", "Q4 3:00", 90, 97), b = On("B", "Q4 3:00", 90, 91), c = On("C", "Q4 3:00", 90, 90);
        var hints = new PopupHints();
        hints.Hide("C");
        Look(hints, false, On("A", "Q4 3:20", 90, 95), c);
        var next = new PopupHints();
        next.GoOn(hints.State);
        Assert.Equal("Close game A", Look(next, false, a, b, c));
        next = new();
        next.GoOn(new PopupHints().State);
        Assert.Equal("Close game C", Look(next, false, a, b, c));
    }
}
