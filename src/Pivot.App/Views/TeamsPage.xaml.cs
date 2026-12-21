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

/// <summary>A team card on the Teams screen; <see cref="Accent"/> is the team's colour for the current theme.</summary>
public sealed record TeamTileItem(int TeamId, string Name, string Abbr, string Record, Brush Accent, string AutomationName, string Season = "",
    bool IsFavourite = false)
{
    public override string ToString() => AutomationName;

    public string StarLabel => IsFavourite ? "Remove from favourites" : "Add to favourites";
    public Visibility OutlineVisibility => IsFavourite ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FilledVisibility => IsFavourite ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The card's accessible name for this state.</summary>
    public static string AutomationOf(string name, string record, bool favourite) =>
        $"{name}, {record}, open team page" + (favourite ? ", favourite" : "");
}

public sealed partial class TeamsPage : Page
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private bool _renderQueued;

    // What the groups panel was last built from; Loading/Message changes alone don't rebuild it (keeps focus and scroll).
    private IReadOnlyList<TeamGroup>? _renderedGroups;
    private string? _renderedSeason;

    // The items each repeater was built from, so a star toggle updates them (a recycled card then rebinds correctly).
    private readonly List<List<TeamTileItem>> _tiles = new();

    public TeamsViewModel ViewModel { get; }

    public TeamsPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<TeamsViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The accent bars are theme-specific brushes: rebuild them when the theme changes.
        ActualThemeChanged += (_, _) => RenderGroups();

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
        };
        Unloaded += (_, _) => _shell.SyncCompleted -= OnSyncCompleted;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Read on this thread so the groups are built before Frame.Navigate returns and the entrance transition animates them.
        Load(now: true);
        Render();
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
        _renderedGroups = ViewModel.Groups;
        _renderedSeason = ViewModel.Season;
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

    private TeamTileItem TileOf(TeamListItem t) => new(t.TeamId, t.Name, t.Abbr, t.RecordText,
        TeamBrushes.Visible(t.TeamId, ViewModel.Season, ActualTheme),
        TeamTileItem.AutomationOf(t.Name, t.RecordText, t.IsFavourite), ViewModel.Season, t.IsFavourite);

    // ---- UI → navigation ----

    /// <summary>
    /// Stars or unstars the team. The realized card is updated in place, and the Groups change this causes is not
    /// re-rendered, so the grid isn't rebuilt, no team surface fades in again, and focus stays on the star.
    /// </summary>
    private void StarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id } button || id == 0) return;
        List<TeamTileItem>? list = null;
        var index = -1;
        foreach (var l in _tiles)
        {
            index = l.FindIndex(t => t.TeamId == id);
            if (index >= 0) { list = l; break; }
        }
        if (list == null) return;
        var tile = list[index];
        var favourite = !tile.IsFavourite;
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
        list[index] = tile = tile with { IsFavourite = favourite, AutomationName = TeamTileItem.AutomationOf(tile.Name, tile.Record, favourite) };

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, tile.StarLabel);
        ToolTipService.SetToolTip(button, tile.StarLabel);
        if (button.Content is Grid { Children: [var outline, var filled] })
        {
            outline.Visibility = tile.OutlineVisibility;
            filled.Visibility = tile.FilledVisibility;
        }
        for (DependencyObject? p = VisualTreeHelper.GetParent(button); p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is not Card card) continue;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, tile.AutomationName);
            break;
        }
    }

    private void TeamCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int id } || id == 0) return;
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
