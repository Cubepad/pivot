using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class ComparePage : Page
{
    private readonly Func<PivotDb> _openDb;
    private readonly Navigator _navigator;
    private bool _rebuildQueued;
    private bool _stale;
    private ElementTheme _builtTheme = ElementTheme.Default;
    private bool _preparingChip; // set while a chip's season picker is filled from code: its selection events are not choices

    public CompareViewModel ViewModel { get; }

    public ComparePage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<CompareViewModel>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();

        SyncSelectors(); // before first layout, so no selector bar falls back to its first item

        // The view model is a singleton that outlives this page: subscribe only while loaded (and from OnNavigatedTo, below).
        Loaded += (_, _) =>
        {
            Bindings.Initialize(); // re-hooks x:Bind after StopTracking when the instance is reused; no-op otherwise
            Subscribe(); // Loaded can repeat without an Unloaded in between
            // OnNavigatedTo already built the content. Build again only if it went stale: an unload in between, or a theme
            // that wasn't known before the page was in the tree.
            if (_stale || _builtTheme != ActualTheme) Build();
        };
        Unloaded += (_, _) =>
        {
            Unsubscribe();
            _stale = true; // changes made while unloaded are not seen
            Bindings.StopTracking(); // stop listening to the singleton view model
        };

        // Player colours differ by theme: redraw chips, bars and game dots in the new palette.
        ActualThemeChanged += (_, _) =>
        {
            RebuildChips();
            Rebuild();
            _builtTheme = ActualTheme;
        };
    }

    /// <summary>
    /// Builds the chips, sections and message here, inside Frame.Navigate and before the first layout, so the frame's
    /// entrance transition animates finished content. Building in Loaded put it in after the animation had started.
    /// </summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Subscribe();
        Build();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Unsubscribe();
        _stale = true;
    }

    private void Build()
    {
        _stale = false;
        _builtTheme = ActualTheme;
        SyncSelectors();
        RebuildChips();
        Rebuild();
        UpdateMessage();
    }

    private void Subscribe()
    {
        Unsubscribe();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Players.CollectionChanged += OnPlayersChanged;
    }

    private void Unsubscribe()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Players.CollectionChanged -= OnPlayersChanged;
    }

    // ---- x:Bind helpers ----

    public static string Years(int fromYear, int toYear) => $"{fromYear}–{toYear + 1}";

    public static string RemoveLabel(string name) => $"Remove {name}";

    public static string OpenLabel(string name) => $"Open {name}";

    public static string SeasonLabel(string name) => $"{name} season";

    public bool Not(bool value) => !value;

    public Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ModeVisible(string mode, string expected) => Visible(mode == expected);

    public Visibility GamesVisible(string mode, HeadToHeadResult? h2h) => Visible(mode == "HeadToHead" && h2h is { Games.Count: > 0 });

    public string GamesTitle(HeadToHeadResult? h2h) => h2h is null ? "" : h2h.Games.Count == 1 ? "1 game against each other" : $"{h2h.Games.Count} games against each other";

    public IReadOnlyList<Series>? LastTen(SeasonResult? data) => data?.LastTen;

    public IReadOnlyList<Series>? CareerSeries(CareerResult? data) => data?.BySeason;

    public string CareerXTitle(CareerResult? data) => data?.Axis == CareerAxis.SeasonOfCareer ? "Season of career" : "Age";

    public string CareerTitle(CareerResult? data) => data?.Axis == CareerAxis.SeasonOfCareer ? "Per game by season of career" : "Per game by age";

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CompareViewModel.SeasonData):
            case nameof(CompareViewModel.H2HData):
            case nameof(CompareViewModel.CareerData):
                QueueRebuild(); // Recalculate sets all three: draw once
                break;
            case nameof(CompareViewModel.Message):
            case nameof(CompareViewModel.IsEmpty):
                UpdateMessage();
                break;
            case nameof(CompareViewModel.Mode):
                UpdateChartColumn();
                SyncSelectors();
                RebuildChips(); // the chips' season pickers show only in "This season"
                break;
            case nameof(CompareViewModel.View):
            case nameof(CompareViewModel.ChartStat):
            case nameof(CompareViewModel.CareerSeasonType):
                SyncSelectors();
                break;
        }
    }

    /// <summary>The empty state has its own centred prompt, so the bar shows only for a comparison.</summary>
    private void UpdateMessage()
    {
        var message = ViewModel.IsEmpty ? null : ViewModel.Message;
        MessageBar.Message = message ?? "";
        MessageBar.IsOpen = !string.IsNullOrEmpty(message);
    }

    private void OnPlayersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // A season picked on a chip already shows in its picker: rebuilding would drop the picker's focus mid-selection.
        if (e is { Action: NotifyCollectionChangedAction.Replace, OldItems: [PlayerChip old], NewItems: [PlayerChip now] }
            && old with { Season = now.Season } == now) return;
        RebuildChips();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        });
    }

    private void SyncSelectors()
    {
        Select(ModeBar, ViewModel.Mode);
        Select(ViewBar, ViewModel.View.ToString());
        Select(SeasonTypeBar, ViewModel.CareerSeasonType);
        Select(SeasonChartBar, ViewModel.ChartStat);
        Select(CareerChartBar, ViewModel.ChartStat);
    }

    private static void Select(SelectorBar bar, string tag)
    {
        var item = bar.Items.FirstOrDefault(i => (string)i.Tag == tag);
        if (!ReferenceEquals(bar.SelectedItem, item)) bar.SelectedItem = item;
    }

    private void RebuildChips()
    {
        ChipsRepeater.ItemsSource = ChipItems();
        ChipsRepeater.Visibility = Collapsed(ViewModel.Players.Count == 0);
        // Beside the chips on the right; with none it takes their place on the left instead of standing alone.
        var alone = ViewModel.Players.Count == 0;
        Grid.SetColumn(AddBox, alone ? 0 : 1);
        AddBox.HorizontalAlignment = alone ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        AddBox.Width = alone ? 360 : double.NaN;
        var full = ViewModel.Players.Count >= CompareViewModel.MaxPlayers;
        AddBox.Visibility = Collapsed(full); // four is the limit: the chips get its room
        AddColumn.Width = new GridLength(alone || full ? 0 : 260);
    }

    private List<ChipItem> ChipItems() => ViewModel.Players
        .Select((p, i) => new ChipItem(p.PlayerId, p.Name, p.Years, PlayerColors.BrushFor(i, ActualTheme), p.Season, p.Seasons,
            Visible(ViewModel.Mode == "Season")))
        .ToList();

    private void Rebuild()
    {
        var view = ViewModel.View;
        var names = ViewModel.Players.Select(p => p.Name).ToList();
        var theme = ActualTheme;
        IReadOnlyList<RowSection> sections = ViewModel.Mode switch
        {
            "HeadToHead" when ViewModel.H2HData is { } h => CompareRows.Build(h.Rows, view, names, theme),
            "Career" when ViewModel.CareerData is { } c => CompareRows.Build(c.Rows, view, names, theme),
            "Season" when ViewModel.SeasonData is { } s => CompareRows.Build(s.Rows, view, names, theme, s.GamesPlayed),
            _ => [],
        };
        // The last section fills the space under the chart, unless it is the only one.
        var left = sections.Count > 1 ? sections.Count - 1 : sections.Count;
        SectionsRepeater.ItemsSource = sections.Take(left).ToList();
        LastSectionRepeater.ItemsSource = sections.Skip(left).ToList();
        LastSectionRepeater.Visibility = Visible(sections.Count > left);
        var showGames = ShowGames;
        GamesList.ItemsSource = showGames ? GameItems(ViewModel.H2HData!.Games) : null;
        GamesList.MinWidth = showGames ? GamesRowWidth(ViewModel.Players.Count) : 0;
        LegendRepeater.ItemsSource = showGames ? ChipItems() : null;
        UpdateChartColumn();
    }

    /// <summary>Matches <see cref="GamesVisible"/>: head-to-head mode with at least one shared game.</summary>
    private bool ShowGames => ViewModel.Mode == "HeadToHead" && ViewModel.H2HData is { Games.Count: > 0 };

    /// <summary>
    /// The right column holds the mode's card: the season and career charts always show in their mode, the shared
    /// games only when there are some; the last stat section sits below. With nothing to show it collapses, so the stat
    /// rows get the full width.
    /// </summary>
    private void UpdateChartColumn() =>
        ChartColumn.Visibility = Visible(ViewModel.Mode is "Season" or "Career" || ShowGames || LastSectionRepeater.Visibility == Visibility.Visible);

    // A shared-game row: date (96), type (104), the teams (at least 96), one 56-wide points entry per player
    // with 8 between, and 12 between the four columns.
    private static double GamesRowWidth(int players) =>
        96 + 104 + 96 + (players * 56 + Math.Max(players - 1, 0) * 8) + 3 * 12;

    private void GamesScroll_SizeChanged(object sender, SizeChangedEventArgs e) => GamesList.Width = e.NewSize.Width;

    private List<H2HGameItem> GameItems(IReadOnlyList<H2HGame> games)
    {
        if (games.Count == 0) return [];
        var abbreviations = new Dictionary<(int, string), string>();
        using var db = _openDb();
        string Team(int id, string season)
        {
            if (!abbreviations.TryGetValue((id, season), out var abbr))
            {
                var ts = db.GetTeamSeason(id, season);
                abbr = string.IsNullOrEmpty(ts?.Abbreviation) ? $"Team {id}" : ts!.Abbreviation;
                abbreviations[(id, season)] = abbr;
            }
            return abbr;
        }

        // Newest first: the most recent meetings matter most.
        var names = ViewModel.Players.Select(p => p.Name).ToList();
        return games.AsEnumerable().Reverse().Select(g =>
        {
            var date = g.Date.ToString("d MMM yyyy");
            var type = g.SeasonType == "Playoffs" ? "Playoffs" : "Regular season";
            var teams = string.Join(" vs ", g.TeamIds.Select(t => Team(t, g.Season)).Distinct());
            var points = g.Points.Select(p => StatFormat.Format("PTS", p, StatView.Totals)).ToList();
            var scored = string.Join(", ", points.Select((p, i) => i < names.Count ? $"{names[i]} {p} points" : $"{p} points"));
            return new H2HGameItem(date, type, teams,
                points.Select((p, i) => new PointsItem(p, PlayerColors.BrushFor(i, ActualTheme))).ToList(),
                g.GameId, $"{date}, {type}, {teams}: {scored}");
        }).ToList();
    }

    // ---- UI → view model ----

    private void GamesList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is H2HGameItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    private void ModeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string mode) ViewModel.Mode = mode;
    }

    private void ViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tag && Enum.TryParse<StatView>(tag, out var view)) ViewModel.View = view;
    }

    private void SeasonTypeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string type) ViewModel.CareerSeasonType = type;
    }

    private void ChartBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string stat) ViewModel.ChartStat = stat;
    }

    private void PlayerLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id }) _navigator.Go("Player", id);
    }

    private void RemovePlayer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int id }) ViewModel.RemovePlayer(id);
    }

    /// <summary>
    /// Fills a chip's season picker each time ItemsRepeater prepares (or recycles) its element, with selection events ignored,
    /// so only a person's pick reaches <see cref="CompareViewModel.SetPlayerSeason"/>.
    /// </summary>
    private void ChipsRepeater_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (sender.ItemsSourceView?.GetAt(args.Index) is not ChipItem item || FindComboBox(args.Element) is not { } box) return;
        // The view model's chip, not the item: after a season-only change the chips aren't rebuilt (see OnPlayersChanged).
        var season = ViewModel.Players.FirstOrDefault(p => p.PlayerId == item.PlayerId)?.Season ?? item.Season;
        _preparingChip = true;
        try
        {
            // The picker's own player, set here because ItemsRepeater gives x:Bind templates no DataContext.
            // Set first, so any selection event raised while filling already names this element's player.
            box.Tag = item;
            box.ItemsSource = item.Seasons;
            box.SelectedItem = item.Seasons.Contains(season) ? season : null;
            box.PlaceholderText = season;
        }
        finally { _preparingChip = false; }
    }

    private static ComboBox? FindComboBox(DependencyObject root)
    {
        if (root is ComboBox box) return box;
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindComboBox(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private void ChipSeason_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_preparingChip) return; // filling the picker, not a choice
        // The player comes from the item stored when the element was last prepared: ItemsRepeater recycles chip elements
        // between players, and gives x:Bind templates no DataContext.
        if (sender is not ComboBox { Tag: ChipItem item, SelectedItem: string season }) return;
        if (!item.Seasons.Contains(season)) return;
        // Compare with the view model's chip, not the item: after a season-only change the chips aren't rebuilt (see
        // OnPlayersChanged), so the item's Season can be the one picked before.
        if (ViewModel.Players.FirstOrDefault(p => p.PlayerId == item.PlayerId) is not { } chip || chip.Season == season) return;
        ViewModel.SetPlayerSeason(item.PlayerId, season);
    }

    private void AddBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        sender.Description = null; // typing clears the last "not added" note
        sender.ItemsSource = Search(sender.Text);
    }

    // No TextMemberPath (reflection binding, unsafe when trimmed): show the highlighted player's name ourselves.
    private void AddBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is Player player) sender.Text = player.Name;
    }

    private void AddBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var player = args.ChosenSuggestion as Player ?? Search(args.QueryText).FirstOrDefault();
        // When nothing is added, keep the text so it can be corrected, and say why.
        if (player == null)
        {
            sender.Description = "No player found";
            return;
        }
        if (ViewModel.Players.Any(p => p.PlayerId == player.PlayerId))
        {
            sender.Description = $"{player.Name} is already in this comparison";
            return;
        }
        if (!ViewModel.AddPlayer(player.PlayerId))
        {
            sender.Description = $"Couldn't add {player.Name}";
            return;
        }
        sender.Description = null;
        sender.Text = "";
        sender.ItemsSource = null;
    }

    private IReadOnlyList<Player> Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            using var db = _openDb();
            return db.SearchPlayers(text, 8);
        }
        catch (Exception)
        {
            return []; // a database problem shows up in the sync status; the box just finds nothing
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = new TextBox { Header = "Name", PlaceholderText = "Leave blank to name it after the players" };
        var dialog = new ContentDialog
        {
            RequestedTheme = ActualTheme, // a dialog sits outside the window's own theme
            XamlRoot = XamlRoot,
            Title = "Save comparison",
            Content = name,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        if (ViewModel.Players.Count == 0) return;
        if (ViewModel.Save(name.Text) == 0) // never throws: a database failure is in Message
        {
            SavedBar.Severity = InfoBarSeverity.Error;
            SavedBar.Title = "Couldn't save";
            SavedBar.Message = ViewModel.Message ?? "";
        }
        else
        {
            SavedBar.Severity = InfoBarSeverity.Success;
            SavedBar.Title = "Saved";
            SavedBar.Message = "Find it under Saved.";
        }
        SavedBar.IsOpen = true;
    }
}
