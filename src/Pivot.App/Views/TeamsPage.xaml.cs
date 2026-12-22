using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class TeamsPage : Page, IPageState
{
    private readonly ScrollRestore _scroll;
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private bool _renderQueued;

    // What the groups panel was last built from; Loading/Message changes alone don't rebuild it (keeps focus and scroll).
    private IReadOnlyList<TeamGroup>? _renderedGroups;
    private string? _renderedSeason;

    // The items each repeater was built from, so a star toggle updates them (a recycled card then rebinds correctly).
    private readonly List<List<TeamCardItem>> _tiles = new();

    public TeamsViewModel ViewModel { get; }

    public TeamsPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<TeamsViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => ContentScroll);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _scroll.TryApply();
        };
        Unloaded += (_, _) => _shell.SyncCompleted -= OnSyncCompleted;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Read on this thread so the groups are built before Frame.Navigate returns and the entrance transition animates them.
        Load(now: true);
        Render();
        _scroll.Request(0); // the page is kept between visits; Back asks for its own place after this
    }

    public object? SaveState() => _scroll.Offset;

    public void RestoreState(object state)
    {
        if (state is double offset) _scroll.Request(offset);
    }

    private void Load(bool now = false)
    {
        try { if (now) ViewModel.LoadNow(); else ViewModel.Load(); }
        catch (Exception ex) { ShowError("Couldn't load teams", ex); }
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it).</summary>
    private void OnSyncCompleted(object? sender, EventArgs e) => Load();

    // ---- View model → UI ----

    /// <summary>A load sets several properties in one go; render once after the batch.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(TeamsViewModel.Loading) or nameof(TeamsViewModel.Message)
            or nameof(TeamsViewModel.Season) or nameof(TeamsViewModel.Groups))) return;
        if (_renderQueued) return;
        _renderQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _renderQueued = false;
            Render();
        });
        if (!_renderQueued) Render();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        TitleText.Text = ViewModel.Season.Length > 0 ? $"Teams · {ViewModel.Season}" : "Teams";

        var message = ViewModel.Message;
        var loading = ViewModel.Loading;
        MessageText.Text = message ?? "";
        MessageText.Visibility = Visible(!loading && !string.IsNullOrEmpty(message));
        LoadingPanel.Visibility = Visible(loading && ViewModel.Groups.Count == 0); // a refresh keeps the list in view
        ContentScroll.Visibility = Visible(ViewModel.Groups.Count > 0 && string.IsNullOrEmpty(message));
        if (!ReferenceEquals(_renderedGroups, ViewModel.Groups) || _renderedSeason != ViewModel.Season) RenderGroups();
    }

    private void RenderGroups()
    {
        // The page is kept between visits and reads its teams again on each: the same teams keep their cards.
        var same = _renderedSeason == ViewModel.Season && _renderedGroups is { } old && old.Count == ViewModel.Groups.Count
            && old.Zip(ViewModel.Groups).All(p => p.First.Conference == p.Second.Conference && p.First.Teams.SequenceEqual(p.Second.Teams));
        _renderedGroups = ViewModel.Groups;
        _renderedSeason = ViewModel.Season;
        if (same) return;
        GroupsPanel.Children.Clear();
        _tiles.Clear();
        var template = (DataTemplate)Resources["TeamCardTemplate"];
        foreach (var group in ViewModel.Groups)
        {
            var section = new StackPanel { Spacing = (double)Application.Current.Resources["Space12"] };
            section.Children.Add(new TextBlock
            {
                Text = group.Conference,
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
            });
            var tiles = group.Teams.Select(TileOf).ToList();
            _tiles.Add(tiles);
            var repeater = new ItemsRepeater
            {
                ItemTemplate = template,
                Layout = new CardGridLayout(),
                ItemsSource = tiles,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(repeater, $"{group.Conference} teams");
            section.Children.Add(repeater);
            GroupsPanel.Children.Add(section);
        }
    }

    private TeamCardItem TileOf(TeamListItem t) => new(t, ViewModel.Season);

    // ---- UI → navigation ----

    /// <summary>
    /// Stars or unstars the team. The card is updated in place, and the Groups change this causes is not re-rendered, so
    /// the grid isn't rebuilt and focus stays on the star.
    /// </summary>
    private void TeamCard_StarClick(object sender, RoutedEventArgs e)
    {
        if (sender is not TeamCard { Item: { } shown } card) return;
        var id = shown.Team.TeamId;
        var favourite = !shown.Team.IsFavourite;
        // Only when the screen shows the current Groups can it be patched in place; otherwise a load's rebuild is pending.
        var wasCurrent = ReferenceEquals(_renderedGroups, ViewModel.Groups);
        try { ViewModel.SetFavourite(id, favourite); }
        catch (Exception ex)
        {
            ShowError("Couldn't change favourites", ex);
            return;
        }
        if (!wasCurrent) return; // the queued render rebuilds from the new Groups, which carry the change
        _renderedGroups = ViewModel.Groups; // the queued render sees nothing new to build
        var changed = shown with { Team = shown.Team with { IsFavourite = favourite } };
        foreach (var list in _tiles) // so a recycled card binds to the new state
            if (list.FindIndex(t => t.Team.TeamId == id) is >= 0 and var index) list[index] = changed;
        card.Item = changed;
    }

    private void TeamCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not TeamCard { Item.Team.TeamId: var id }) return;
        var season = ViewModel.Season.Length > 0 ? ViewModel.Season : null;
        _navigator.Go("Team", new TeamRef(id, season));
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
