using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Shots;
using Pivot.Core.Stats;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class ComparePage : Page
{
    private readonly Func<PivotDb> _openDb;
    private readonly Core.AppSettings _settings;
    private readonly Navigator _navigator;
    private bool _rebuildQueued;
    private IReadOnlyList<Brush> _brushes = []; // the players' colours, in order
    private bool _stale;
    private ElementTheme _builtTheme = ElementTheme.Default;
    private List<ChipItem> _chips = []; // what the player cards show
    private IReadOnlyList<RowSection> _sections = []; // the rows under them

    public CompareViewModel ViewModel { get; }

    public ComparePage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<CompareViewModel>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _settings = services.GetRequiredService<Core.AppSettings>();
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

    public static string Years(int fromYear, int toYear) => Pivot.Core.Seasons.Career(fromYear, toYear, DateOnly.FromDateTime(DateTime.Now));

    public static string OpenLabel(string name) => $"Open {name}";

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

    private void OnPlayersChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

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
        Select(ViewBox, ViewModel.View.ToString());
        Select(SeasonTypeBox, ViewModel.CareerSeasonType);
        Select(SeasonChartBar, ViewModel.ChartStat);
        Select(CareerChartBar, ViewModel.ChartStat);
    }

    private static void Select(SelectorBar bar, string tag)
    {
        var item = bar.Items.FirstOrDefault(i => (string)i.Tag == tag);
        if (!ReferenceEquals(bar.SelectedItem, item)) bar.SelectedItem = item;
    }

    private static void Select(ComboBox box, string tag)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (!ReferenceEquals(box.SelectedItem, item)) box.SelectedItem = item;
    }

    /// <summary>The same players in the same order: their cards are updated in place, so a season picker keeps its focus.</summary>
    private void ShowChips(List<ChipItem> chips)
    {
        var same = chips.Select(c => c.PlayerId).SequenceEqual(_chips.Select(c => c.PlayerId)) && ChipsRepeater.ItemsSource != null;
        _chips = chips;
        if (!same) ChipsRepeater.ItemsSource = chips;
        else
            for (var i = 0; i < chips.Count; i++)
                if (ChipsRepeater.TryGetElement(i) is ComparePlayerCard card) card.Show(chips[i]);
        AddBox.Visibility = Collapsed(chips.Count >= CompareViewModel.MaxPlayers); // four is the limit
    }

    private void Rebuild()
    {
        var view = ViewModel.View;
        var players = ViewModel.Players;
        var names = players.Select(p => p.Name).ToList();
        var teams = players.Select((p, i) => i < ViewModel.Teams.Count ? ViewModel.Teams[i] : new PlayerTeam(0, p.Season, "")).ToList();
        var brushes = TeamBrushes.ForCompare(teams.Select(t => (t.TeamId, t.Season)), ActualTheme);
        var rows = ViewModel.Mode switch
        {
            "HeadToHead" => ViewModel.H2HData?.Rows,
            "Career" => ViewModel.CareerData?.Rows,
            _ => ViewModel.SeasonData?.Rows,
        } ?? [];
        // A result still on its way for a player just added or removed: the next pass draws it.
        if (rows.Any(r => r.Values.Count != names.Count)) rows = [];

        var scores = rows.FirstOrDefault(r => r.Key == "SCORE")?.Values;
        var led = rows.Where(r => r.LeaderIndexes.Count > 0 && CompareRows.HasRow(r.Key)).ToList();
        _brushes = brushes;
        ShowChips(players.Select((p, i) => new ChipItem(p.PlayerId, p.Name, p.Years, brushes[i], p.Season, p.Seasons, ViewModel.Mode == "Season", teams[i],
            scores?[i] ?? double.NaN, players.Count > 1 && led.Count > 0 ? $"Leads {led.Count(r => r.LeaderIndexes.Contains(i))} of {led.Count} stats" : "")).ToList());
        SeasonChart.Colors = CareerChart.Colors = brushes;

        var sections = names.Count == 0 || rows.Count == 0 ? []
            : CompareRows.Build(rows, view, names, brushes, ViewModel.Mode == "Season" ? ViewModel.SeasonData?.GamesPlayed : null);
        var template = (DataTemplate)Resources[names.Count == 2 ? "DuelSectionTemplate" : "SectionTemplate"];
        if (!ReferenceEquals(SectionsRepeater.ItemTemplate, template))
        {
            SectionsRepeater.ItemsSource = LastSectionRepeater.ItemsSource = null;
            SectionsRepeater.ItemTemplate = LastSectionRepeater.ItemTemplate = template;
        }
        _sections = sections;
        ShareComparison.Visibility = Visible(names.Count > 1 && rows.Any(r => r.Values.Any(v => v is not null))); // players who never met have no numbers
        // The last section fills the space under the chart, unless it is the only one.
        var left = sections.Count > 1 ? sections.Count - 1 : sections.Count;
        SectionsRepeater.ItemsSource = sections.Take(left).ToList();
        LastSectionRepeater.ItemsSource = sections.Skip(left).ToList();
        LastSectionRepeater.Visibility = Visible(sections.Count > left);
        var showGames = ShowGames;
        RenderShots();
        GamesList.ItemsSource = showGames ? GameItems(ViewModel.H2HData!.Games) : null;
        GamesList.MinWidth = showGames ? GamesRowWidth(ViewModel.Players.Count) : 0;
        LegendRepeater.ItemsSource = showGames ? _chips : null;
        UpdateChartColumn();
    }

    private string _shotsShown = "";

    /// <summary>The hot spots of each player's season, fetched as needed. The same players and seasons aren't drawn again.</summary>
    private void RenderShots()
    {
        var wanted = ViewModel.Mode == "Season" ? _chips.Where(c => ShotChartService.Has(c.Season)).ToList() : [];
        ShotsCard.Visibility = Visible(wanted.Count > 0);
        var key = string.Join("|", wanted.Select(c => $"{c.PlayerId} {c.Season}"));
        if (wanted.Count == 0 || key == _shotsShown) return;
        _shotsShown = key;
        var places = new List<UIElement>();
        foreach (var c in wanted)
        {
            var place = new Grid { MinHeight = 260, Children = { new ProgressRing { IsActive = true, Width = 32, Height = 32 } } };
            places.Add(new StackPanel { Spacing = 8, Children = { new TextBlock { Text = $"{c.Name} \u00b7 {c.Season}", TextTrimming = TextTrimming.CharacterEllipsis }, place } });
            _ = Fill(place, c);
        }
        ShotsRepeater.ItemsSource = places;

        async Task Fill(Grid place, ChipItem c)
        {
            var chart = await ((App)Application.Current).Services.GetRequiredService<ShotChartService>().GetPlayerAsync(c.PlayerId, c.Season, Core.SeasonTypes.Regular, CancellationToken.None);
            if (key != _shotsShown) return;
            place.Children.Clear();
            if (chart is null)
            {
                _shotsShown = ""; // the next change tries again
                place.Children.Add(new TextBlock { Text = "Couldn't get the shots from NBA.com", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                return;
            }
            var court = new CourtChart();
            place.Children.Add(court);
            court.Show(chart, every: false, $"{c.Name}'s shots, {c.Season}");
        }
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

    /// <summary>In a narrow window the buttons keep only their icons and the box gets smaller, so that the title stays whole.</summary>
    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 660;
        SaveText.Visibility = ShareText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        AddBox.Width = Math.Clamp(e.NewSize.Width - (narrow ? 270 : 360), 150, 300);
    }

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
                points.Select((p, i) => new PointsItem(p, _brushes[i])).ToList(),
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

    private void ViewBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewBox.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<StatView>(tag, out var view)) ViewModel.View = view;
    }

    private void SeasonTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SeasonTypeBox.SelectedItem is ComboBoxItem { Tag: string type }) ViewModel.CareerSeasonType = type;
    }

    private void ChartBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string stat) ViewModel.ChartStat = stat;
    }

    private void PlayerLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id }) _navigator.Go("Player", id);
    }

    private void ChipsRepeater_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is ComparePlayerCard card && args.Index < _chips.Count) card.Show(_chips[args.Index]);
    }

    private void Player_Opened(object? sender, int playerId) => _navigator.Go("Player", playerId);

    private void Player_Removed(object? sender, int playerId) => ViewModel.RemovePlayer(playerId);

    private void Player_SeasonPicked(object? sender, (int PlayerId, string Season) e) => ViewModel.SetPlayerSeason(e.PlayerId, e.Season);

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
            return db.SearchPlayers(text, 8, _settings.Era);
        }
        catch (Exception)
        {
            return []; // a database problem shows up in the sync status; the box just finds nothing
        }
    }

    private async void Share_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var bySeason = ViewModel.Mode == "Season";
            var numbers = ViewModel.View switch { StatView.Per36 => "per 36 minutes", StatView.Totals => "totals", _ => "per game" };
            var title = ViewModel.Mode switch
            {
                "HeadToHead" => $"{GamesTitle(ViewModel.H2HData)}, {numbers}",
                "Career" => $"Career, {(ViewModel.CareerSeasonType == Core.SeasonTypes.Playoffs ? "playoffs" : "regular season")}, {numbers}",
                _ => $"Season, {numbers}",
            };
            var players = _chips.Select(c => (new ShareSubject(c.PlayerId, c.Name, c.Team.TeamId, c.Team.Season), bySeason ? c.Season : c.Years)).ToList();
            await ShareDialog.ShowAsync(this, () => SharePicture.Comparison(players, title, _sections), string.Join(" vs ", _chips.Select(c => c.Name)));
        }
        catch (Exception ex)
        {
            App.Log(ex, "Making a picture to share failed");
            (SavedBar.Severity, SavedBar.Title, SavedBar.Message, SavedBar.IsOpen) = (InfoBarSeverity.Error, "Couldn't make the picture", ex.Message, true);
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
