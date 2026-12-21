using System.Globalization;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Teams;

/// <summary>One of a team's games, seen from that team's side.</summary>
public sealed record CalendarGame(int TeamId, GameListItem Game)
{
    public DateOnly Date => Game.Date;
    public bool IsHome => Game.HomeTeamId == TeamId;
    public int OppTeamId => IsHome ? Game.AwayTeamId : Game.HomeTeamId;
    public string OppAbbr => IsHome ? Game.AwayAbbr : Game.HomeAbbr;

    /// <summary>Whether the team won; null until the game has a score.</summary>
    public bool? Won => Game.Winner is { } winner ? winner == (IsHome ? GameSide.Home : GameSide.Away) : null;

    /// <summary>"vs BKN" at home, "at BKN" away.</summary>
    public string Matchup => $"{(IsHome ? "vs" : "at")} {OppAbbr}";

    /// <summary>The team's points first ("108-99"); empty until the game has a score.</summary>
    public string Score => Game is { Played: true, HomePts: { } home, AwayPts: { } away }
        ? IsHome ? $"{home}-{away}" : $"{away}-{home}" : "";
}

/// <summary>Lays a team's season out month by month.</summary>
public static class SeasonCalendar
{
    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>The first day of every month from the first game to the last, months without games included.</summary>
    public static IReadOnlyList<DateOnly> Months(IReadOnlyList<CalendarGame> games)
    {
        var months = new List<DateOnly>();
        if (games.Count == 0) return months;
        var last = MonthOf(games.Max(g => g.Date));
        for (var m = MonthOf(games.Min(g => g.Date)); m <= last; m = m.AddMonths(1)) months.Add(m);
        return months;
    }

    /// <summary>The month to open on: today's, else the season's nearest end to today.</summary>
    public static DateOnly StartMonth(IReadOnlyList<DateOnly> months, DateOnly today)
    {
        var now = MonthOf(today);
        if (months.Count == 0) return now;
        return now < months[0] ? months[0] : now > months[^1] ? months[^1] : now;
    }

    /// <summary>The month's whole weeks, seven days each, with the neighbouring months' days at either end.</summary>
    public static IReadOnlyList<DateOnly> Days(DateOnly month, DayOfWeek firstDay)
    {
        var first = MonthOf(month);
        var start = first.AddDays(-(((int)first.DayOfWeek - (int)firstDay + 7) % 7));
        var end = first.AddMonths(1);
        var days = new List<DateOnly>();
        for (var d = start; d < end || days.Count % 7 != 0; d = d.AddDays(1)) days.Add(d);
        return days;
    }

    /// <summary>"8-3" over the decided games; empty when there are none.</summary>
    public static string Record(IEnumerable<CalendarGame> games)
    {
        var decided = games.Where(g => g.Won != null).ToList();
        var wins = decided.Count(g => g.Won == true);
        return decided.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{wins}-{decided.Count - wins}");
    }
}
