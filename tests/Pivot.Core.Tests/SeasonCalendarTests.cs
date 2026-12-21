using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class SeasonCalendarTests
{
    private const int Bos = 1, Bkn = 2;

    private static CalendarGame G(DateOnly date, bool home, int? own = null, int? opp = null) => new(Bos, new GameListItem(
        $"{date:yyyyMMdd}", home ? "BKN" : "BOS", home ? opp : own, home ? "BOS" : "BKN", home ? own : opp, "Final", null,
        home ? Bkn : Bos, home ? Bos : Bkn, "2026-27", own != null, Date: date));

    [Fact]
    public void A_game_reads_from_the_teams_side()
    {
        var home = G(new(2026, 12, 1), true, 108, 99);
        Assert.Equal(("vs BKN", "108-99", true, Bkn), (home.Matchup, home.Score, home.Won, home.OppTeamId));
        var away = G(new(2026, 12, 2), false, 90, 101);
        Assert.Equal(("at BKN", "90-101", false, Bkn), (away.Matchup, away.Score, away.Won, away.OppTeamId));
        var next = G(new(2026, 12, 3), true);
        Assert.Equal(("", null), (next.Score, next.Won));
    }

    [Fact]
    public void Months_run_from_the_first_game_to_the_last_without_gaps()
    {
        var months = SeasonCalendar.Months([G(new(2027, 1, 5), true), G(new(2026, 10, 21), true)]);
        Assert.Equal([new(2026, 10, 1), new(2026, 11, 1), new(2026, 12, 1), new DateOnly(2027, 1, 1)], months);
        Assert.Empty(SeasonCalendar.Months([]));
    }

    [Theory]
    [InlineData("2026-12-21", "2026-12-01")]
    [InlineData("2026-08-01", "2026-10-01")] // before the season
    [InlineData("2028-01-01", "2027-04-01")] // a past season
    public void Opens_on_todays_month_or_the_nearest_end(string today, string expected)
    {
        var months = SeasonCalendar.Months([G(new(2026, 10, 21), true), G(new(2027, 4, 9), true)]);
        Assert.Equal(DateOnly.Parse(expected), SeasonCalendar.StartMonth(months, DateOnly.Parse(today)));
    }

    [Theory]
    [InlineData(2026, 12, DayOfWeek.Sunday, "2026-11-29", 35)]
    [InlineData(2026, 12, DayOfWeek.Monday, "2026-11-30", 35)]
    [InlineData(2027, 5, DayOfWeek.Sunday, "2027-04-25", 42)]
    [InlineData(2026, 2, DayOfWeek.Sunday, "2026-02-01", 28)] // starts on the first day and fills four weeks exactly
    public void Days_are_whole_weeks_around_the_month(int year, int month, DayOfWeek first, string start, int count)
    {
        var days = SeasonCalendar.Days(new(year, month, 1), first);
        Assert.Equal((DateOnly.Parse(start), count), (days[0], days.Count));
        Assert.Contains(new DateOnly(year, month, DateTime.DaysInMonth(year, month)), days);
    }

    [Fact]
    public void Record_counts_decided_games_only()
    {
        Assert.Equal("1-1", SeasonCalendar.Record([G(new(2026, 12, 1), true, 2, 1), G(new(2026, 12, 2), false, 1, 2), G(new(2026, 12, 3), true)]));
        Assert.Equal("", SeasonCalendar.Record([G(new(2026, 12, 3), true)]));
    }
}
