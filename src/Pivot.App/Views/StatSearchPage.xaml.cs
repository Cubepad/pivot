using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>One piece of how the question was read.</summary>
public sealed record StatChipItem(StatChip Chip)
{
    public string Text => Chip.Text;
    public string RemoveLabel => $"Remove {Chip.Text}";
    public Visibility FixedVisibility => Chip.Without is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RemoveVisibility => Chip.Without is null ? Visibility.Collapsed : Visibility.Visible;
    public override string ToString() => Chip.Text;
}

/// <summary>The answer to an advanced search: the question, how it was read, and a sortable table.</summary>
public sealed partial class StatSearchPage : Page, IPageState
{
    /// <summary>Questions to try, for the empty search box and when a question isn't understood.</summary>
    public static readonly IReadOnlyList<string> Examples = new[]
    {
        "Players under 30 points with over 70% true shooting this month",
        "Triple-doubles with no turnovers this season",
        "Players averaging 25 points and 10 rebounds",
        "Most 40 point games since 2020",
        "Most points in a 4th quarter this season",
        "Longest streak of 30 point games",
        "Teams that held opponents under 90 points",
        "Which seasons was LeBron James an All-Star",
        "Most MVPs",
        "First overall picks since 2010",
    };

    public const string RecordsTitle = "Records and milestones";

    private readonly Navigator _navigator;
    private readonly ScrollRestore _scroll;
    private readonly Core.AppSettings _settings;
    private bool _renderQueued, _filling;
    private IReadOnlyList<string> _columns = [];

    public StatSearchViewModel ViewModel { get; }
    public RecordsViewModel Records { get; }

    /// <summary>Nothing asked: the page shows the records.</summary>
    private bool Browsing => ViewModel.Question.Length == 0;

    public StatSearchPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<StatSearchViewModel>(); // transient: owned by this page
        _navigator = services.GetRequiredService<Navigator>();
        Records = services.GetRequiredService<RecordsViewModel>();
        _settings = services.GetRequiredService<Core.AppSettings>();
        InitializeComponent();
        foreach (var era in Core.AppSettings.Eras) EraBox.Items.Add(era);
        HeaderRow.MinName = StatResultRow.NameWidth;
        _scroll = new ScrollRestore(() => Browsing ? RecordsScroll : ScrollRestore.Inside(ViewModel.Honours is null ? ResultsList : HonoursList));
        Loaded += (_, _) => { if (Browsing) _scroll.TryApply(); };
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        foreach (var example in Examples)
        {
            var link = new HyperlinkButton { Content = example, HorizontalAlignment = HorizontalAlignment.Center };
            link.Click += (_, _) => _navigator.Go("StatSearch", example);
            ExamplesPanel.Children.Add(link);
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var question = e.Parameter as string ?? "";
        if (System.Text.RegularExpressions.Regex.IsMatch(question, @"^\s*(?:records?|milestones?|records? (?:and|&) milestones?)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) question = "";
        if (question.Trim().Length > 0) _ = ViewModel.Ask(question);
        else ShowRecords();
        Render();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Records.Cancel();
        ViewModel.Cancel(); // the model may still be thinking
    }

    private sealed record State(StatQuery Query, StatReading Reading, string Unread, string Missing, string ReadAs, double Scroll);

    /// <summary>Questions about awards and the draft are asked again: reading them is instant.</summary>
    private sealed record HonoursState(double Scroll);

    private sealed record RecordsState(bool AllTime, double Scroll);

    public object? SaveState() => Browsing ? new RecordsState(Records.AllTime, _scroll.Offset) : ViewModel.Query is { } q ? new State(q, ViewModel.Reading, ViewModel.Unread, ViewModel.Missing, ViewModel.ReadAs, _scroll.Offset) : ViewModel.Honours is null ? null : new HonoursState(_scroll.Offset);

    /// <summary>Runs the kept query, so removed filters, the order and what the model found come back without reading again.</summary>
    public void RestoreState(object state)
    {
        if (state is RecordsState r)
        {
            _scroll.Request(r.Scroll);
            if (!r.AllTime) return;
            Records.AllTime = true;
            ScopeBar.SelectedItem = ScopeAll; // raises its change later, when there is nothing left to do
            ShowEra();
            FillRecords();
            return;
        }
        if (state is HonoursState h) _scroll.Request(h.Scroll);
        if (state is not State s) return;
        ViewModel.Restore(ViewModel.Question, s.Reading, s.Unread, s.Missing, s.ReadAs);
        _scroll.Request(s.Scroll);
        _ = ViewModel.Change(s.Query);
    }

    // ---- View model → UI ----

    /// <summary>A search sets several properties in one go; render once after the batch.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_renderQueued) return;
        _renderQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _renderQueued = false;
            Render();
        });
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The era box, where it changes something: all-time records, and questions that don't say when.</summary>
    private void ShowEra()
    {
        EraBox.Visibility = Visible(Browsing ? Records.AllTime : ViewModel.Query?.SpansEras == true);
        _filling = true;
        EraBox.SelectedIndex = (int)(Browsing ? _settings.Era : ViewModel.Query?.Era ?? _settings.Era);
        _filling = false;
    }

    private void EraBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || EraBox.SelectedIndex < 0) return;
        _settings.Era = (Core.SeasonEra)EraBox.SelectedIndex;
        if (Browsing) FillRecords();
        else _ = ViewModel.ApplyEra();
    }

    private StatResult? _rendered;
    private StatQuery? _renderedQuery;

    private void Render()
    {
        var vm = ViewModel;
        QuestionText.Text = Browsing ? RecordsTitle : char.ToUpper(vm.Question[0]) + vm.Question[1..];
        RecordsPanel.Visibility = Visible(Browsing);
        ShowEra();
        if (!ReferenceEquals(ChipsRepeater.Tag, vm.Chips))
        {
            ChipsRepeater.Tag = vm.Chips;
            ChipsRepeater.ItemsSource = vm.Chips.Select(c => new StatChipItem(c)).ToList();
        }
        ChipsRepeater.Visibility = Visible(vm.Chips.Count > 0);

        ErrorBar.Message = vm.Error ?? "";
        ErrorBar.IsOpen = !string.IsNullOrEmpty(vm.Error);
        UnreadBar.Title = vm.Unread.Length > 0 ? $"Left out: {vm.Unread}" : "";
        UnreadBar.Message = vm.Unread.Length == 0 ? "" : vm.Missing.Length > 0 ? vm.Missing : "Pivot couldn't match this to a stat it has.";
        UnreadBar.IsOpen = vm.Unread.Length > 0 && (vm.Query != null || vm.Honours != null);
        HonoursBar.Message = vm.Honours is not null ? vm.HonoursNote : vm.Loading ? "" : vm.QuartersNote;
        HonoursBar.IsOpen = HonoursBar.Message.Length > 0;
        ModelBar.IsOpen = vm.OfferModel || vm.SettingUp;
        SetUpButton.IsEnabled = !vm.SettingUp;
        SetUpButton.Content = vm.SettingUp ? "Setting up…" : "Set up";

        var result = vm.Result;
        var found = result is { Rows.Count: > 0 };
        ResultsPanel.Visibility = Visible(found);
        ResultsPanel.Opacity = vm.Loading && !vm.Thinking ? 0.5 : 1; // the old results stay while a changed search runs
        var honours = vm.Honours is { Rows.Count: > 0 };
        HonoursPanel.Visibility = Visible(honours);
        LoadingPanel.Visibility = Visible(vm.Loading && !found && !honours);
        LoadingText.Text = vm.Thinking ? "Reading your question with on-device AI…" : vm.QuartersNote.Length > 0 ? vm.QuartersNote : "Searching…";
        var done = !Browsing && !vm.Loading && !found && !honours && string.IsNullOrEmpty(vm.Error);
        EmptyPanel.Visibility = Visible(done);
        if (done)
        {
            EmptyTitle.Text = vm.NotUnderstood ? "Pivot didn't understand that" : "Nothing matches";
            EmptyDetail.Text = vm.NotUnderstood ? (vm.Missing.Length > 0 ? vm.Missing + " " : "") + "Ask about players or teams, their stats and when. For example:"
                : vm.Honours is { Query.Show: HonourShow.Draft } ? "No draft pick matches that."
                : vm.Honours is not null ? "NBA.com lists no award like that."
                : "Take out a filter above, or search all time.";
            EmptyReader.Text = vm.Honours is null ? vm.ReaderText : "";
            ExamplesPanel.Visibility = Visible(vm.NotUnderstood);
        }

        if (honours) ShowHonours(vm.Honours!);
        if (!found) return;
        var more = result!.Total > result.Rows.Count ? $" · showing the first {result.Rows.Count}" : "";
        CountText.Text = vm.CountText + more + " · " + (vm.Thinking ? "Reading the rest with on-device AI…" : vm.ReaderText);
        if (ReferenceEquals(_rendered, result)) return;
        // The same question with another season's quarters: the list stays where it was scrolled to.
        if (ReferenceEquals(_renderedQuery, vm.Query)) _scroll.Request(_scroll.Offset);
        (_rendered, _renderedQuery) = (result, vm.Query);
        _columns = [];
        ShowRows();
        _scroll.TryApply();
    }

    private HonourResult? _renderedHonours;

    private void ShowHonours(HonourResult result)
    {
        if (ReferenceEquals(_renderedHonours, result)) return;
        _renderedHonours = result;
        HonoursCount.Text = ViewModel.CountText + (result.Total > result.Rows.Count ? $" · showing the first {result.Rows.Count}" : "")
            + (result.Query.Show == HonourShow.Awards ? " · averages are that season's" : " · averages are the career's");
        HonourResultRow.FillHeader(HonoursHeader, result.Query.Show);
        HonoursList.ItemsSource = result.Rows.Select(r => new HonourItem(r)).ToList();
        _scroll.TryApply();
    }

    private void Honour_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HonourItem { Row.PlayerId: var id }) _navigator.Go("Player", id);
    }

    /// <summary>Builds the header and rows for the columns that fit. Called again when the width changes that.</summary>
    private void ShowRows()
    {
        if (_rendered is not { } result || ViewModel.Query is not { } query) return;
        var asked = query.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat]).Append(query.Sort).ToHashSet();
        var width = ResultsPanel.ActualWidth > 0 ? ResultsPanel.ActualWidth : ActualWidth > 0 ? ActualWidth - 64 : 1200;
        var columns = StatResultRow.Fit(result.Columns, asked, width - 24);
        if (columns.SequenceEqual(_columns)) return;
        _columns = columns;

        StatResultRow.FillHeader(HeaderRow, query, columns, stat => _ = ViewModel.SortBy(stat));
        ResultsList.ItemsSource = result.Rows.Select(r => new StatResultItem(r, query, columns, asked)).ToList();
    }

    // ---- Records ----

    private readonly Dictionary<RecordPick, RecordCard> _cards = [];

    /// <summary>Lays out every card at once; each is filled in when its holder is found, so nothing moves.</summary>
    private void ShowRecords()
    {
        Records.Found += h => { if (_cards.TryGetValue(h.Pick, out var card)) card.Show(h); };
        Records.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(RecordsViewModel.Error)) return;
            RecordsError.Message = Records.Error ?? "";
            RecordsError.IsOpen = Records.Error is not null;
        };
        ScopeBar.SelectedItem = ScopeSeason; // builds the cards
        FillRecords();
    }

    private void FillRecords()
    {
        _cards.Clear();
        RecordGroups.Children.Clear();
        foreach (var group in Records.Picks.GroupBy(p => p.Group))
        {
            var cards = new List<UIElement>();
            foreach (var pick in group)
            {
                var card = _cards[pick] = new RecordCard(pick);
                card.Click += (_, _) => _navigator.Go("StatSearch", pick.Question);
                cards.Add(card);
            }
            RecordGroups.Children.Add(new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = group.Key, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                    new ItemsRepeater { ItemsSource = cards, Layout = new CardGridLayout { MinItemWidth = 320 } } },
            });
        }
        _ = Records.Load();
        _scroll.TryApply();
    }

    private void ScopeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var all = sender.SelectedItem == ScopeAll;
        if (all == Records.AllTime) return;
        Records.AllTime = all;
        ShowEra();
        FillRecords();
    }

    private void ResultsPanel_SizeChanged(object sender, SizeChangedEventArgs e) => ShowRows();

    // ---- UI → view model and navigation ----

    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: StatChipItem { Chip.Without: { } query } }) _ = ViewModel.Change(query);
    }

    private void SetUp_Click(object sender, RoutedEventArgs e) => _ = ViewModel.SetUpModel();

    private void Result_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not StatResultItem { Row: var row }) return;
        if (row.GameId.Length > 0) _navigator.Go("Game", row.GameId);
        else if (row.PlayerId != 0) _navigator.Go("Player", row.PlayerId);
        else _navigator.Go("Team", new TeamRef(row.TeamId, row.Season));
    }
}
