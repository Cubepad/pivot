using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class StandingsPage : Page, IPageState
{
    private static readonly (string Tag, string Label)[] Columns =
    {
        ("Rank", "Rank"), ("Team", "Team"), ("Wins", "W"), ("Losses", "L"), ("WinPct", "PCT"),
        ("GamesBack", "GB"), ("Home", "Home"), ("Road", "Road"), ("Last10", "Last 10"), ("Streak", "Streak"),
    };

    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private readonly ScrollRestore _scroll;
    private readonly AppSettings _settings;
    private bool _left, _restored; // the page is kept between visits: seen before, and shown by Back or Forward

    public StandingsViewModel ViewModel { get; }

    public StandingsPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<StandingsViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _settings = services.GetRequiredService<AppSettings>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => ScrollRestore.Inside(RowsList));

        ViewBar.SelectedItem = ViewBar.Items.First(i => (string)i.Tag == ViewModel.View);
        UpdateHeaders();
        Loaded += (_, _) =>
        {
            Unsubscribe(); // Loaded can repeat without an Unloaded in between
            if (_left) Return();
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _shell.SyncDataChanged += OnSyncDataChanged;
            _scroll.TryApply(); // the rows are there (the view model loads synchronously) and now have a layout
        };
        Unloaded += (_, _) =>
        {
            Unsubscribe();
            _left = true;
        };
    }

    /// <summary>
    /// Shown again: Back and Forward have put their view back, anything else starts afresh. Either way the data is read
    /// again, and only rows that changed are redrawn.
    /// </summary>
    private void Return()
    {
        if (_restored) ViewModel.Refresh();
        else
        {
            ViewModel.Reset(_settings.StandingsView);
            ViewBar.SelectedItem = ViewBar.Items.First(i => (string)i.Tag == ViewModel.View);
            UpdateHeaders();
            _scroll.Request(0);
        }
        _left = _restored = false;
    }

    private void Unsubscribe()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _shell.SyncDataChanged -= OnSyncDataChanged;
    }

    private void OnSyncDataChanged(object? sender, EventArgs e) => ViewModel.Refresh();

    private sealed record State(string Season, string View, string SortColumn, bool SortDescending, double Scroll);

    public object? SaveState() =>
        new State(ViewModel.SelectedSeason, ViewModel.View, ViewModel.SortColumn, ViewModel.SortDescending, _scroll.Offset);

    /// <summary>
    /// Called before Loaded, so the view model's PropertyChanged isn't subscribed yet: the headers are updated here.
    /// The season and view each reset the sort, so the sort comes last.
    /// </summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        _restored = true;
        if (s.Season != ViewModel.SelectedSeason && ViewModel.SeasonOptions.Contains(s.Season))
            ViewModel.SelectedSeason = s.Season; // the season box follows through its x:Bind
        if (s.View != ViewModel.View && ViewBar.Items.FirstOrDefault(i => (string)i.Tag == s.View) is { } view)
        {
            ViewBar.SelectedItem = view;
            ViewModel.View = s.View; // ViewBar_SelectionChanged normally has already; setting the same value is a no-op
        }
        if (s.SortColumn != ViewModel.SortColumn && Columns.Any(c => c.Tag == s.SortColumn))
            ViewModel.SortBy(s.SortColumn);
        if (s.SortColumn == ViewModel.SortColumn && s.SortDescending != ViewModel.SortDescending)
            ViewModel.SortBy(s.SortColumn); // the same column again flips the direction
        UpdateHeaders();
        _scroll.Request(s.Scroll); // applied on Loaded; clamped when the list is shorter now
    }

    private bool _narrow, _tight; // the last ten show as a record; and there is no room for the records at home and away

    /// <summary>Where the last ten results no longer fit as badges, the room kept for them goes to the team names.</summary>
    private void HeaderRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 955;
        var tight = e.NewSize.Width < 640;
        if (narrow == _narrow && tight == _tight) return;
        (_narrow, _tight) = (narrow, tight);
        ShareWidth(HeaderRow);
        for (var i = 0; i < RowsList.Items.Count; i++)
            if (RowsList.ContainerFromIndex(i) is ListViewItem { ContentTemplateRoot: Grid row }) ShareWidth(row);
    }

    private void RowsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.ItemContainer.ContentTemplateRoot is Grid row) ShareWidth(row);
    }

    private void ShareWidth(Grid row)
    {
        row.ColumnDefinitions[1].Width = _narrow ? new GridLength(_tight ? 4.2 : 6, GridUnitType.Star) : (GridLength)Resources["ColTeam"];
        row.ColumnDefinitions[8].Width = _narrow ? new GridLength(1.7, GridUnitType.Star) : (GridLength)Resources["ColLast10"];
        row.ColumnDefinitions[0].Width = _tight ? new GridLength(46) : (GridLength)Resources["ColRank"];
        row.ColumnDefinitions[4].Width = _tight ? new GridLength(1.35, GridUnitType.Star) : (GridLength)Resources["ColPct"];
        row.ColumnDefinitions[5].Width = _tight ? new GridLength(1.35, GridUnitType.Star) : (GridLength)Resources["ColNum"];
        row.ColumnDefinitions[9].Width = _tight ? new GridLength(1.5, GridUnitType.Star) : (GridLength)Resources["ColStreak"];
        row.ColumnDefinitions[6].Width = row.ColumnDefinitions[7].Width = _tight ? new GridLength(0) : (GridLength)Resources["ColRecord"];
        foreach (var cell in row.Children)
            if (Grid.GetColumn((FrameworkElement)cell) is 6 or 7) cell.Visibility = _tight ? Visibility.Collapsed : Visibility.Visible;
    }

    public Visibility ShowWhenEmpty(bool isEmpty) => isEmpty ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ShowWhenLoaded(bool isEmpty) => isEmpty ? Visibility.Collapsed : Visibility.Visible;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Subscribed only from Loaded, so these are the user's changes, not the restore's.
        if (e.PropertyName is nameof(StandingsViewModel.SelectedSeason) or nameof(StandingsViewModel.View)
            or nameof(StandingsViewModel.SortColumn) or nameof(StandingsViewModel.SortDescending))
            _scroll.Cancel();
        if (e.PropertyName is nameof(StandingsViewModel.SortColumn) or nameof(StandingsViewModel.SortDescending))
            UpdateHeaders();
        // Leaving 1949-50 while its Central Division is shown goes back to the East.
        if (e.PropertyName is nameof(StandingsViewModel.View) && (string?)ViewBar.SelectedItem?.Tag != ViewModel.View)
            ViewBar.SelectedItem = ViewBar.Items.First(i => (string)i.Tag == ViewModel.View);
    }

    private void UpdateHeaders()
    {
        foreach (var button in HeaderRow.Children.OfType<Button>())
        {
            var tag = (string)button.Tag;
            var label = Columns.First(c => c.Tag == tag).Label;
            var sorted = tag == ViewModel.SortColumn;
            if (sorted) label += ViewModel.SortDescending ? " \u2193" : " \u2191";
            button.Content = new TextBlock
            {
                Text = label, FontSize = 12, TextWrapping = TextWrapping.NoWrap,
                FontWeight = sorted ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            };
            AutomationProperties.SetName(button, "Sort by " + (tag switch
            {
                "Wins" => "wins", "Losses" => "losses", "WinPct" => "win percentage", "GamesBack" => "games behind", _ => tag == "Last10" ? "last 10" : tag.ToLowerInvariant(),
            }) + (!sorted ? "" : ViewModel.SortDescending ? ", sorted highest first" : ", sorted lowest first"));
        }
    }

    public static string TeamLabel(string team) => $"{team}, team page";

    private void TeamLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id } && id != 0)
            _navigator.Go("Team", new TeamRef(id, ViewModel.SelectedSeason));
    }

    private void Header_Click(object sender, RoutedEventArgs e) =>
        ViewModel.SortBy((string)((Button)sender).Tag);

    private void ViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string view)
            ViewModel.View = view;
    }
}
