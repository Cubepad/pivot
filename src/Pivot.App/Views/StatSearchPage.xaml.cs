using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
        "Teams that held opponents under 90 points",
    };

    private readonly Navigator _navigator;
    private readonly ScrollRestore _scroll;
    private bool _renderQueued;
    private IReadOnlyList<string> _columns = [];

    public StatSearchViewModel ViewModel { get; }

    public StatSearchPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<StatSearchViewModel>(); // transient: owned by this page
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        HeaderRow.MinName = StatResultRow.NameWidth;
        _scroll = new ScrollRestore(() => ScrollRestore.Inside(ResultsList));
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
        _ = ViewModel.Ask(e.Parameter as string ?? "");
        Render();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Cancel(); // the model may still be thinking
    }

    private sealed record State(StatQuery Query, StatReading Reading, string Unread, double Scroll);

    public object? SaveState() => ViewModel.Query is { } q ? new State(q, ViewModel.Reading, ViewModel.Unread, _scroll.Offset) : null;

    /// <summary>Runs the kept query, so removed filters, the order and what the model found come back without reading again.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        ViewModel.Restore(ViewModel.Question, s.Reading, s.Unread);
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

    private StatResult? _rendered;

    private void Render()
    {
        var vm = ViewModel;
        QuestionText.Text = vm.Question.Length > 0 ? char.ToUpper(vm.Question[0]) + vm.Question[1..] : "What are you looking for?";
        if (!ReferenceEquals(ChipsRepeater.Tag, vm.Chips))
        {
            ChipsRepeater.Tag = vm.Chips;
            ChipsRepeater.ItemsSource = vm.Chips.Select(c => new StatChipItem(c)).ToList();
        }
        ChipsRepeater.Visibility = Visible(vm.Chips.Count > 0);

        ErrorBar.Message = vm.Error ?? "";
        ErrorBar.IsOpen = !string.IsNullOrEmpty(vm.Error);
        UnreadBar.Title = vm.Unread.Length > 0 ? $"Left out: {vm.Unread}" : "";
        UnreadBar.Message = vm.Unread.Length > 0 ? "Pivot couldn't match this to a stat it has." : "";
        UnreadBar.IsOpen = vm.Unread.Length > 0 && vm.Query != null;
        ModelBar.IsOpen = vm.OfferModel || vm.SettingUp;
        SetUpButton.IsEnabled = !vm.SettingUp;
        SetUpButton.Content = vm.SettingUp ? "Setting up…" : "Set up";

        var result = vm.Result;
        var found = result is { Rows.Count: > 0 };
        ResultsPanel.Visibility = Visible(found);
        ResultsPanel.Opacity = vm.Loading && !vm.Thinking ? 0.5 : 1; // the old results stay while a changed search runs
        LoadingPanel.Visibility = Visible(vm.Loading && !found);
        LoadingText.Text = vm.Thinking ? "Reading your question with on-device AI…" : "Searching…";
        var done = !vm.Loading && !found && string.IsNullOrEmpty(vm.Error);
        EmptyPanel.Visibility = Visible(done);
        if (done)
        {
            EmptyTitle.Text = vm.NotUnderstood ? "Pivot didn't understand that" : "Nothing matches";
            EmptyDetail.Text = vm.NotUnderstood ? "Ask about players or teams, their stats and when. For example:"
                : "Take out a filter above, or search all time.";
            ExamplesPanel.Visibility = Visible(vm.NotUnderstood);
        }

        if (!found) return;
        var more = result!.Total > result.Rows.Count ? $" · showing the first {result.Rows.Count}" : "";
        CountText.Text = vm.CountText + more + (vm.Reading == StatReading.Model ? " · Read with on-device AI, so check the filters above" : "")
            + (vm.Thinking ? " · Reading the rest with on-device AI…" : "");
        if (ReferenceEquals(_rendered, result)) return;
        _rendered = result;
        _columns = [];
        ShowRows();
        _scroll.TryApply();
    }

    /// <summary>Builds the header and rows for the columns that fit. Called again when the width changes that.</summary>
    private void ShowRows()
    {
        if (_rendered is not { } result || ViewModel.Query is not { } query) return;
        var asked = query.Conditions.Select(c => c.Stat).Append(query.Sort).ToHashSet();
        var width = ResultsPanel.ActualWidth > 0 ? ResultsPanel.ActualWidth : ActualWidth > 0 ? ActualWidth - 64 : 1200;
        var columns = StatResultRow.Fit(result.Columns, asked, width - 24);
        if (columns.SequenceEqual(_columns)) return;
        _columns = columns;

        HeaderRow.Children.Clear();
        HeaderRow.Children.Add(new TextBlock
        {
            Text = query.Teams ? "Team" : "Player", Margin = new Thickness(96, 0, 0, 0),
            Style = (Style)Application.Current.Resources["StatHeaderTextStyle"], HorizontalAlignment = HorizontalAlignment.Left,
        });
        foreach (var stat in columns)
        {
            var sorted = query.Sort == stat;
            var button = new Button
            {
                Style = (Style)Resources["SortHeaderStyle"], Tag = stat,
                Content = new TextBlock
                {
                    Text = StatNames.Short(stat) + (sorted ? query.Descending ? " ↓" : " ↑" : ""), FontSize = 12, TextWrapping = TextWrapping.NoWrap,
                    FontWeight = sorted ? FontWeights.SemiBold : FontWeights.Normal,
                },
            };
            AutomationProperties.SetName(button, $"Sort by {StatNames.Plural(stat)}" + (sorted ? query.Descending ? ", sorted highest first" : ", sorted lowest first" : ""));
            ToolTipService.SetToolTip(button, $"Sort by {StatNames.Plural(stat)}");
            button.Click += SortHeader_Click;
            HeaderRow.Children.Add(button);
        }
        ResultsList.ItemsSource = result.Rows.Select(r => new StatResultItem(r, query, columns, asked)).ToList();
    }

    private void ResultsPanel_SizeChanged(object sender, SizeChangedEventArgs e) => ShowRows();

    // ---- UI → view model and navigation ----

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string stat }) _ = ViewModel.SortBy(stat);
    }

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
