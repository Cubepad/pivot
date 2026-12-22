using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Live;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class GamesPage : Page, IPageState
{
    private readonly ShellViewModel _shell;
    private readonly LiveScores _live;
    private readonly Navigator _navigator;
    private bool _syncingDate;
    private readonly ScrollRestore _scroll;

    public GamesViewModel ViewModel { get; }

    public GamesPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so this subscription dies with it.
        ViewModel = services.GetRequiredService<GamesViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _live = services.GetRequiredService<LiveScores>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => GamesScroll);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The shell outlives this page: listen for finished syncs and live scores only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
            _live.Changed += OnLiveChanged;
            ViewModel.ShowLive(); // what changed while the page was away
            _scroll.TryApply();
        };
        Unloaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
        };

        RenderDate();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // The first database read happens here, not in the constructor (inside Frame.Navigate), so a failure is shown
        // in the page instead of crashing navigation.
        try
        {
            ViewModel.Load();
            if (e.Parameter is DateOnly day) ViewModel.GoTo(day); // from search: that day, which has games
        }
        catch (Exception ex) { ShowError("Couldn't load the games", ex); }
        RenderDate();
        RenderWeek();
        RenderGames();
    }

    /// <summary>The day shown.</summary>
    private sealed record State(DateOnly Date, double Scroll);

    public object? SaveState() => new State(ViewModel.Date, _scroll.Offset);

    /// <summary>Called after OnNavigatedTo has listed the default day. Any day can be shown, with or without games.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        _scroll.Request(s.Scroll); // applied on Loaded, or by the render below once the list has a layout
        if (s.Date == ViewModel.Date) return;
        try { ViewModel.GoTo(s.Date); } // re-renders the date and games through PropertyChanged
        catch (Exception ex) { ShowError("Couldn't show that day", ex); }
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it), so the view model can be touched directly.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        try { ViewModel.Refresh(); }
        catch (Exception ex) { ShowError("Couldn't refresh the games", ex); }
    }

    private void OnLiveChanged(object? sender, EventArgs e) => ViewModel.ShowLive();

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GamesViewModel.Date):
                RenderDate();
                GamesScroll.ChangeView(null, 0, null, disableAnimation: true); // a new day starts at the top
                break;
            case nameof(GamesViewModel.Week):
                RenderWeek();
                break;
            case nameof(GamesViewModel.Games):
            case nameof(GamesViewModel.Message):
                RenderGames();
                break;
        }
    }

    private void RenderDate()
    {
        _syncingDate = true;
        try { DatePicker.Date = new DateTimeOffset(ViewModel.Date.ToDateTime(TimeOnly.MinValue)); }
        finally { _syncingDate = false; }
    }

    /// <summary>One day of the strip; made once and refilled, so a clicked day keeps its focus.</summary>
    private sealed record DayTile(ToggleButton Button, TextBlock Weekday, TextBlock Number, TextBlock Games);

    private readonly List<DayTile> _days = [];
    private DateOnly? _weekDay; // the day the strip was last drawn for
    private DateOnly? _gamesDay; // the day the games were last drawn for

    /// <summary>1 when a later day replaces the one on screen, -1 for an earlier one, 0 when nothing should move.</summary>
    private int Direction(DateOnly? from) => IsLoaded && from is { } day ? ViewModel.Date.CompareTo(day) : 0;

    private void RenderWeek()
    {
        var week = ViewModel.Week;
        MoveMark();
        WeekPanel.Visibility = week.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var today = DateOnly.FromDateTime(DateTime.Now);
        TodayButton.Visibility = week.Count == 0 || ViewModel.Date == today ? Visibility.Collapsed : Visibility.Visible;
        for (var i = 0; i < week.Count; i++)
        {
            if (i == _days.Count) _days.Add(AddDay(i));
            var (day, tile) = (week[i], _days[i]);
            var games = day.Games switch { 0 => "No games", 1 => "1 game", var n => $"{n.ToString(CultureInfo.InvariantCulture)} games" };
            tile.Weekday.Text = day.IsToday ? "Today" : day.Date.ToString("ddd", CultureInfo.InvariantCulture);
            tile.Weekday.Style = (Style)Resources[day.IsToday ? "TodayCaptionStyle" : "DayCaptionStyle"];
            tile.Number.Text = day.Date.ToString(day.Date.Day == 1 ? "d MMM" : "%d", CultureInfo.InvariantCulture);
            tile.Games.Text = games;
            tile.Button.IsChecked = day.IsShown;
            tile.Button.IsEnabled = day.Games > 0 || day.IsShown;
            ((UIElement)tile.Button.Content).Opacity = tile.Button.IsEnabled ? 1 : 0.45;
            AutomationProperties.SetName(tile.Button, $"{day.Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}{(day.IsToday ? ", today" : "")}, {games}");
        }
    }

    private DayTile AddDay(int index)
    {
        var weekday = new TextBlock();
        var number = new TextBlock { FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var games = new TextBlock { Style = (Style)Resources["DayCaptionStyle"] };
        var content = new StackPanel();
        foreach (var part in new UIElement[] { weekday, number, games }) content.Children.Add(part);
        var button = new ToggleButton { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, 8, 0, 12), CornerRadius = new CornerRadius(6) };
        button.Click += (_, _) =>
        {
            if (index >= ViewModel.Week.Count) return;
            _scroll.Cancel();
            try { ViewModel.GoTo(ViewModel.Week[index].Date); }
            catch (Exception ex) { ShowError("Couldn't show that day", ex); }
            RenderWeek(); // the click toggled the button: the shown day stays on
        };
        WeekDays.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(button, index);
        WeekDays.Children.Insert(index, button); // the mark stays on top
        return new DayTile(button, weekday, number, games);
    }

    /// <summary>Puts the mark under the day shown: it slides there within a week, and another week comes in from its side.</summary>
    private void MoveMark()
    {
        var shown = ViewModel.Week.ToList().FindIndex(d => d.IsShown);
        DayMark.Visibility = shown < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (shown < 0) return;
        var (from, direction) = (_weekDay, Direction(_weekDay));
        _weekDay = ViewModel.Date;
        var before = Grid.GetColumn(DayMark);
        Grid.SetColumn(DayMark, shown);
        if (direction == 0) return;
        if (from >= ViewModel.Week[0].Date && from <= ViewModel.Week[^1].Date)
            Controls.Motion.Slide(DayMark, (float)((before - shown) * (WeekDays.ActualWidth + WeekDays.ColumnSpacing) / ViewModel.Week.Count));
        else
            Controls.Motion.Enter(WeekDays, dx: 40 * direction, dy: 0);
    }

    /// <summary>The list the grid shows; replaced only when the day's games change, otherwise updated in place.</summary>
    private List<GameListItem> _shown = [];

    private void RenderGames()
    {
        var items = ViewModel.Games.ToList();
        if (SameGames(_shown, items) && GamesList.ItemsSource == _shown)
        {
            // The same games in the same order (a fetched flow, a refreshed score): update each changed card in place,
            // so cards keep their hover, pending preview and surface instead of being recreated (and fading in again).
            for (var i = 0; i < items.Count; i++)
            {
                if (Equals(_shown[i], items[i])) continue;
                _shown[i] = items[i];
                if (GamesList.TryGetElement(i) is Controls.GameCard card) card.Game = items[i];
            }
        }
        else
        {
            _shown = items;
            GamesList.ItemsSource = items;
        }
        GamesScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        MessageText.Text = ViewModel.Message ?? "";
        MessageText.Visibility = items.Count == 0 && !string.IsNullOrEmpty(ViewModel.Message) ? Visibility.Visible : Visibility.Collapsed;
        _scroll.TryApply();

        // Another day's games come in from the side that day lies on; new scores for the same day don't move anything.
        FrameworkElement content = items.Count > 0 ? GamesList : MessageText;
        if (content == MessageText && MessageText.Visibility == Visibility.Collapsed) return; // its text is still to come
        var direction = Direction(_gamesDay);
        _gamesDay = ViewModel.Date;
        if (direction != 0) Controls.Motion.Enter(content, dx: 56 * direction, dy: 0);
    }

    // ---- UI → view model ----

    private void DatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_syncingDate) return;
        if (args.NewDate is not { } picked)
        {
            RenderDate(); // cleared: put the current day back
            return;
        }
        _scroll.Cancel();
        try { ViewModel.GoTo(DateOnly.FromDateTime(picked.Date)); }
        catch (Exception ex) { ShowError("Couldn't show that day", ex); }
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        _scroll.Cancel();
        try { ViewModel.GoTo(DateOnly.FromDateTime(DateTime.Now)); }
        catch (Exception ex) { ShowError("Couldn't show today", ex); }
    }

    private void PreviousWeek_Click(object sender, RoutedEventArgs e)
    {
        _scroll.Cancel();
        try { ViewModel.PreviousWeek(); }
        catch (Exception ex) { ShowError("Couldn't show the previous week", ex); }
    }

    private void NextWeek_Click(object sender, RoutedEventArgs e)
    {
        _scroll.Cancel();
        try { ViewModel.NextWeek(); }
        catch (Exception ex) { ShowError("Couldn't show the next week", ex); }
    }

    private void GameCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Controls.GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    private static bool SameGames(List<GameListItem> a, List<GameListItem> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (a[i].GameId != b[i].GameId) return false;
        return true;
    }

    /// <summary>The preview wants a flow: fetch it. The updated item reaches the card through RenderGames.</summary>
    private void GameCard_FlowWanted(object? sender, Controls.FlowWantedEventArgs e) => e.Result = ViewModel.RequestFlow(e.GameId);

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
