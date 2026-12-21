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

/// <summary>A team button on the Teams screen; <see cref="Accent"/> is the team's colour for the current theme.</summary>
public sealed record TeamTileItem(int TeamId, string Name, string Abbr, string Record, Brush Accent, string AutomationName, string Season = "")
{
    public override string ToString() => AutomationName;
}

public sealed partial class TeamsPage : Page
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private bool _renderQueued;

    // What the groups grid was last built from; Loading/Message changes alone don't rebuild it (keeps focus and scroll).
    private IReadOnlyList<TeamGroup>? _renderedGroups;
    private string? _renderedSeason;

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
        GroupsGrid.Children.Clear();
        GroupsGrid.ColumnDefinitions.Clear();
        var groups = ViewModel.Groups;
        var template = (DataTemplate)Resources["TeamButtonTemplate"];
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            GroupsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var column = new StackPanel { Spacing = 8 };
            column.Children.Add(new TextBlock
            {
                Text = group.Conference,
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
            });
            var repeater = new ItemsRepeater
            {
                ItemTemplate = template,
                Layout = new StackLayout { Orientation = Orientation.Vertical, Spacing = 4 },
                ItemsSource = group.Teams.Select(TileOf).ToList(),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(repeater, $"{group.Conference} teams");
            column.Children.Add(repeater);

            Grid.SetColumn(column, i);
            GroupsGrid.Children.Add(column);
        }
    }

    private TeamTileItem TileOf(TeamListItem t) => new(t.TeamId, t.Name, t.Abbr, t.RecordText,
        TeamBrushes.Visible(t.TeamId, ViewModel.Season, ActualTheme),
        $"{t.Name}, {t.RecordText}, open team page", ViewModel.Season);

    // ---- UI → navigation ----

    private void TeamButton_Click(object sender, RoutedEventArgs e)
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
