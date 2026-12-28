using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>
/// A team's season as a calendar, one month at a time: every game on its day with the opponent and the result, the
/// month's record, and the team's record on each day of the week.
/// </summary>
public sealed partial class TeamCalendar : UserControl
{
    private const double Gap = 6, MinDayHeight = 88, MaxDayHeight = 150;
    /// <summary>The arrows and the weekdays, with the space around them.</summary>
    private const double HeaderHeight = 84;

    private static readonly DayOfWeek FirstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    private IReadOnlyList<CalendarGame> _games = [];
    private IReadOnlyList<DateOnly> _months = [];
    private List<CalendarDay> _days = [];
    private DateOnly _month, _today;
    private double _room;
    private bool _narrow; // the month's record is without its name

    public TeamCalendar()
    {
        InitializeComponent();
        for (var i = 0; i < 7; i++) WeekdayRow.ColumnDefinitions.Add(new ColumnDefinition());
    }

    /// <summary>Fetches a game's flow for its preview; set by the page.</summary>
    public Func<string, Task<bool>> RequestFlow { get; set; } = _ => Task.FromResult(false);

    /// <summary>A click, Enter or Space on a game, with its id.</summary>
    public event EventHandler<string>? GameClick;

    /// <summary>The first day of the month shown; null before there are games.</summary>
    public DateOnly? Month => _months.Count == 0 ? null : _month;

    /// <summary>
    /// Shows a season's games. <paramref name="month"/> is the month wanted, if this season has it; without one the
    /// month on screen stays when it can. The same games with more known about them (a downloaded flow) update in place.
    /// </summary>
    public void Show(IReadOnlyList<CalendarGame> games, DateOnly today, DateOnly? month = null)
    {
        if (ReferenceEquals(games, _games) && month is null) return;
        var sameSeason = games.Count > 0 && _games.Count > 0 && games[0].Game.Season == _games[0].Game.Season && games[0].TeamId == _games[0].TeamId;
        var sameDays = sameSeason && today == _today && games.Select(g => (g.Game.GameId, g.Date)).SequenceEqual(_games.Select(g => (g.Game.GameId, g.Date)));
        var wanted = month ?? (sameSeason ? _month : null);
        (_games, _today, _months) = (games, today, SeasonCalendar.Months(games));
        var next = wanted is { } w && _months.Contains(w) ? w : SeasonCalendar.StartMonth(_months, today);
        if (sameDays && next == _month) FillGames();
        else
        {
            _month = next;
            BuildMonth(0);
        }
        RenderHeader();
    }

    /// <summary>The height the calendar may take; its weeks share it, within limits, so a month fits the window.</summary>
    public void SetRoom(double height)
    {
        _room = height;
        SizeDays();
    }

    private void Go(DateOnly month)
    {
        if (month == _month || !_months.Contains(month)) return;
        var direction = month > _month ? 1 : -1;
        _month = month;
        BuildMonth(direction);
        RenderHeader();
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Go(_month.AddMonths(-1));

    private void Next_Click(object sender, RoutedEventArgs e) => Go(_month.AddMonths(1));

    private void Today_Click(object sender, RoutedEventArgs e) => Go(SeasonCalendar.MonthOf(_today));

    // ---- Rendering ----

    private void RenderHeader()
    {
        MonthText.Text = _month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        PreviousButton.IsEnabled = _months.Count > 0 && _month > _months[0];
        NextButton.IsEnabled = _months.Count > 0 && _month < _months[^1];
        var now = SeasonCalendar.MonthOf(_today);
        TodayButton.Visibility = _months.Contains(now) ? Visibility.Visible : Visibility.Collapsed;
        TodayButton.IsEnabled = _month != now;
        if (_narrow && _month == now) TodayButton.Visibility = Visibility.Collapsed; // the month's record needs the room
        var record = SeasonCalendar.Record(_games.Where(g => SeasonCalendar.MonthOf(g.Date) == _month));
        RecordText.Text = record.Length > 0 && _narrow ? record : record.Length > 0 ? $"{record} in {_month.ToString("MMMM", CultureInfo.InvariantCulture)}" : "";

        WeekdayRow.Children.Clear();
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)FirstDay + i) % 7);
            var name = CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(day);
            var full = CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day);
            var onDay = SeasonCalendar.Record(_games.Where(g => g.Date.DayOfWeek == day));
            var text = new TextBlock
            {
                Text = onDay.Length > 0 ? $"{name}  {onDay}" : name,
                Style = (Style)Resources["WeekdayStyle"],
            };
            if (onDay.Length > 0) ToolTipService.SetToolTip(text, $"{onDay} on {full}s this season");
            AutomationProperties.SetName(text, onDay.Length > 0 ? $"{full}, {onDay} this season" : full);
            Grid.SetColumn(text, i);
            WeekdayRow.Children.Add(text);
        }
    }

    /// <summary>Builds the month's days; <paramref name="direction"/> is where they come from: 1 the right, −1 the left, 0 no movement.</summary>
    private void BuildMonth(int direction)
    {
        var grid = new Grid { ColumnSpacing = Gap, RowSpacing = Gap, VerticalAlignment = VerticalAlignment.Top };
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        _days = [];
        var dates = SeasonCalendar.Days(_month, FirstDay);
        for (var i = 0; i < dates.Count; i++)
        {
            if (i % 7 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var day = new CalendarDay(dates[i], SeasonCalendar.MonthOf(dates[i]) == _month, dates[i] == _today,
                id => RequestFlow(id), id => GameClick?.Invoke(this, id));
            Grid.SetColumn(day, i % 7);
            Grid.SetRow(day, i / 7);
            grid.Children.Add(day);
            _days.Add(day);
        }
        FillGames();

        MonthHost.Children.Clear();
        MonthHost.Children.Add(grid);
        SizeDays();
        if (direction != 0) Motion.Enter(grid, dx: 56 * direction, dy: 0, durationMs: 360);
    }

    /// <summary>Puts this month's games on their days. Two on one day can only be a postponed game and its neighbour: the scored one shows.</summary>
    private void FillGames()
    {
        var byDate = _games.GroupBy(g => g.Date).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Won != null).First());
        foreach (var day in _days)
            if (SeasonCalendar.MonthOf(day.Date) == _month && byDate.TryGetValue(day.Date, out var game) && !Equals(day.Item, game)) day.Show(game);
    }

    private void MonthHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width == e.PreviousSize.Width) return;
        SizeDays();
        if (e.NewSize.Width < 520 == _narrow) return;
        _narrow = !_narrow;
        if (_months.Count > 0) RenderHeader();
    }

    private void SizeDays()
    {
        if (_days.Count == 0 || MonthHost.ActualWidth <= 0) return;
        var weeks = _days.Count / 7;
        var height = Math.Clamp(Math.Floor((_room - HeaderHeight - Gap * (weeks - 1)) / weeks), MinDayHeight, MaxDayHeight);
        var width = (MonthHost.ActualWidth - Gap * 6) / 7;
        foreach (var day in _days) day.SetSize(width, height);
    }
}
