using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;
using Windows.UI.Text;

namespace Pivot.App.Views;

/// <summary>
/// One line of a team's box score list: a heading ("Starters", "Bench"), a note ("Starters not loaded"), a player
/// or the totals. Exactly one of the three visibilities is Visible.
/// </summary>
public sealed record BoxLineItem(
    string Heading, Visibility HeadingVisibility, Visibility NoteVisibility, Visibility RowVisibility,
    int PlayerId, string Name, string Position, string Min, string Pts, string Reb, string Ast, string Stl, string Blk,
    string Tov, string Pf, string Fg, string Fg3, string Ft, string PlusMinus,
    Visibility LinkVisibility, Visibility PlainNameVisibility, FontWeight Weight, Thickness Border, Brush RowBorderBrush,
    string OpenLabel, string AddLabel, string AutomationName);

/// <summary>One team's box score card. <see cref="Accent"/> is the team's game colour; <see cref="Band"/> its tinted header band.</summary>
public sealed record BoxTeamItem(
    int TeamId, string Season, string Abbr, string Title, string OpenLabel, Brush Accent, Brush Band, IReadOnlyList<BoxLineItem> Lines);

public sealed partial class GamePage : Page
{
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private readonly CompareNote _note;

    public GameViewModel ViewModel { get; }

    public GamePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<GameViewModel>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _note = new CompareNote(CompareBar);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) => _note.Stop();
        // The bands and accents are built for one theme: build them again when it changes.
        ActualThemeChanged += (_, _) => RenderBox();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // A new page per navigation, and Navigator won't re-navigate to the same id, so each arrival loads its game.
        try
        {
            ViewModel.Load(e.Parameter as string ?? "");
        }
        catch (Exception ex)
        {
            ShowError("Couldn't load the game", ex);
        }
        RenderAll();
    }

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GameViewModel.Game):
            case nameof(GameViewModel.NotFound):
            case nameof(GameViewModel.SubText):
                RenderHeader();
                break;
            case nameof(GameViewModel.Summary):
                RenderLineScore();
                RenderFlow();
                break;
            case nameof(GameViewModel.Flow):
            case nameof(GameViewModel.FlowLoading):
            case nameof(GameViewModel.FlowMessage):
            case nameof(GameViewModel.RunLabels):
                RenderFlow();
                break;
            case nameof(GameViewModel.Teams):
                RenderBox();
                break;
        }
    }

    private void RenderAll()
    {
        RenderHeader();
        RenderLineScore();
        RenderFlow();
        RenderBox();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void RenderHeader()
    {
        var game = ViewModel.Game;
        NotFoundPanel.Visibility = Visible(ViewModel.NotFound);
        ContentPanel.Visibility = Visible(game != null);
        if (game == null || ViewModel.NotFound)
        {
            Surface.Clear();
            HeaderSurface.Clear();
            if (game == null) return;
        }
        else
        {
            Surface.SetGame(game.HomeTeamId, game.AwayTeamId, game.Season);
            HeaderSurface.SetGame(game.HomeTeamId, game.AwayTeamId, game.Season);
        }

        var final = game.HomePts != null && game.AwayPts != null;
        AwayLogo.TeamId = game.AwayTeamId;
        AwayLogo.Season = game.Season;
        AwayLogo.Abbreviation = game.AwayAbbr;
        HomeLogo.TeamId = game.HomeTeamId;
        HomeLogo.Season = game.Season;
        HomeLogo.Abbreviation = game.HomeAbbr;
        AwayNameText.Text = game.AwayName;
        AwayScoreText.Text = game.AwayPts?.ToString(CultureInfo.InvariantCulture) ?? "";
        HomeNameText.Text = game.HomeName;
        AutomationProperties.SetName(AwayNameLink, $"{game.AwayName}, team page");
        AutomationProperties.SetName(HomeNameLink, $"{game.HomeName}, team page");
        HomeScoreText.Text = game.HomePts?.ToString(CultureInfo.InvariantCulture) ?? "";
        SeparatorText.Text = final ? "–" : "@";
        // As on the game card: the winner's score and name are primary and SemiBold, the loser's secondary and Normal.
        GameSide? winner = !final || game.HomePts == game.AwayPts ? null : game.HomePts > game.AwayPts ? GameSide.Home : GameSide.Away;
        AwayScoreText.Style = (Style)Resources[winner == GameSide.Home ? "HeaderLoserScoreStyle" : "HeaderScoreStyle"];
        HomeScoreText.Style = (Style)Resources[winner == GameSide.Away ? "HeaderLoserScoreStyle" : "HeaderScoreStyle"];
        AwayNameText.Style = (Style)Resources[winner == GameSide.Home ? "LoserNameStyle" : "WinnerNameStyle"];
        HomeNameText.Style = (Style)Resources[winner == GameSide.Away ? "LoserNameStyle" : "WinnerNameStyle"];
        SubTextBlock.Text = ViewModel.SubText;
    }

    /// <summary>Team abbreviation, one column per period (OT included), then "T" from the game's final points.</summary>
    private void RenderLineScore()
    {
        var grid = LineScoreGrid;
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        var game = ViewModel.Game;
        var line = ViewModel.Summary?.LineScore;
        if (game == null || line == null || line.PeriodLabels.Count == 0)
        {
            grid.Visibility = Visibility.Collapsed;
            LineScoreCard.Visibility = Visibility.Collapsed;
            return;
        }

        var periods = line.PeriodLabels.Count;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) }); // 48 for the abbreviation + 20 logo + 6 spacing
        for (var i = 0; i <= periods; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        for (var r = 0; r < 3; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Page styles carry ThemeResource foregrounds, so the headers follow a theme change.
        var headerStyle = (Style)Resources["NumberHeaderStyle"];
        void Add(int row, int column, string text, bool header, bool number, bool strong = false)
        {
            var block = new TextBlock
            {
                Text = text,
                HorizontalAlignment = number ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            if (header) block.Style = headerStyle;
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            grid.Children.Add(block);
        }

        for (var i = 0; i < periods; i++) Add(0, i + 1, line.PeriodLabels[i], header: true, number: true);
        Add(0, periods + 1, "T", header: true, number: true);

        void TeamRow(int row, int teamId, string abbr, IReadOnlyList<int> points, int? total)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TeamLogo { TeamId = teamId, Season = game.Season, Abbreviation = abbr, Size = 20, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = abbr, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow(label, row);
            grid.Children.Add(label);
            for (var i = 0; i < periods; i++)
                Add(row, i + 1, i < points.Count ? points[i].ToString(CultureInfo.InvariantCulture) : "", header: false, number: true);
            Add(row, periods + 1, (total ?? points.Sum()).ToString(CultureInfo.InvariantCulture), header: false, number: true, strong: true);
        }

        TeamRow(1, game.AwayTeamId, game.AwayAbbr, line.Away, game.AwayPts);
        TeamRow(2, game.HomeTeamId, game.HomeAbbr, line.Home, game.HomePts);
        grid.Visibility = Visibility.Visible;
        LineScoreCard.Visibility = Visibility.Visible;
    }

    private void RenderFlow()
    {
        var game = ViewModel.Game;
        if (game != null)
        {
            // Teams and season first, so the chart draws the flow in the right colours.
            FlowChart.HomeTeamId = game.HomeTeamId;
            FlowChart.AwayTeamId = game.AwayTeamId;
            FlowChart.Season = game.Season;
            FlowChart.HomeAbbr = game.HomeAbbr;
            FlowChart.AwayAbbr = game.AwayAbbr;
        }
        FlowChart.Summary = ViewModel.Summary;
        FlowChart.Flow = ViewModel.Flow;
        FlowChart.Visibility = Visible(ViewModel.Flow != null);
        FlowLoadingPanel.Visibility = Visible(ViewModel.FlowLoading);
        FlowArea.Visibility = Visible(ViewModel.Flow != null || ViewModel.FlowLoading); // no empty gap under the message

        FlowBar.Message = ViewModel.FlowMessage ?? "";
        FlowBar.IsOpen = !string.IsNullOrEmpty(ViewModel.FlowMessage);

        var summary = ViewModel.Summary;
        if (game != null && summary != null && ViewModel.Flow != null)
        {
            SummaryText.Text = $"Largest lead {game.AwayAbbr} {summary.LargestAwayLead} · {game.HomeAbbr} {summary.LargestHomeLead} · " +
                $"{Count(summary.LeadChanges, "lead change", "lead changes")} · {Count(summary.TimesTied, "time tied", "times tied")}";
            SummaryText.Visibility = Visibility.Visible;
        }
        else
        {
            SummaryText.Visibility = Visibility.Collapsed;
        }

        RunsText.Text = string.Join("   ·   ", ViewModel.RunLabels);
        RunsText.Visibility = Visible(ViewModel.RunLabels.Count > 0);
    }

    private static string Count(int n, string one, string many) =>
        $"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";

    private void RenderBox()
    {
        var game = ViewModel.Game;
        var theme = ActualTheme;
        TeamsRepeater.ItemsSource = ViewModel.Teams.Select(t => TeamItem(t, game, theme)).ToList();
    }

    private static BoxTeamItem TeamItem(BoxTeam team, GameSummary? game, ElementTheme theme)
    {
        var season = game?.Season ?? "";
        // The game's colours, so the two teams stay distinct; a team that isn't in the game keeps its own.
        Rgb accent;
        if (game != null && (team.TeamId == game.HomeTeamId || team.TeamId == game.AwayTeamId))
        {
            var (home, away) = TeamBrushes.ColorsForGame(game.HomeTeamId, game.AwayTeamId, season, theme);
            accent = team.TeamId == game.HomeTeamId ? home : away;
        }
        else
        {
            accent = TeamColors.Visible(team.TeamId, season, theme == ElementTheme.Dark ? TeamSurface.DarkBase : TeamSurface.LightBase);
        }
        var accentBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, accent.R, accent.G, accent.B));
        var fill = TeamBand.Fill(accent, theme == ElementTheme.Dark);
        var bandBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, fill.R, fill.G, fill.B));

        var lines = new List<BoxLineItem>();
        if (team.StartersKnown)
        {
            lines.Add(Heading("Starters", note: false));
            lines.AddRange(team.Starters.Select(r => Line(r, totals: false, accentBrush)));
            if (team.Bench.Count > 0)
            {
                lines.Add(Heading("Bench", note: false));
                lines.AddRange(team.Bench.Select(r => Line(r, totals: false, accentBrush)));
            }
        }
        else
        {
            lines.Add(Heading("Starters not loaded", note: true));
            lines.AddRange(team.Starters.Select(r => Line(r, totals: false, accentBrush)));
        }
        lines.Add(Line(team.Totals, totals: true, accentBrush));
        var title = string.IsNullOrEmpty(team.Name) ? team.Abbr : team.Name;
        return new BoxTeamItem(team.TeamId, season, team.Abbr, title, $"{title}, team page", accentBrush, bandBrush, lines);
    }

    private static BoxLineItem Heading(string text, bool note) => new(
        text, Visible(!note), Visible(note), Visibility.Collapsed,
        0, "", "", "", "", "", "", "", "", "", "", "", "", "", "",
        Visibility.Collapsed, Visibility.Collapsed, FontWeights.Normal, new Thickness(0), null!, "", "", text);

    private static BoxLineItem Line(BoxRow r, bool totals, Brush accent)
    {
        string N(int v) => v.ToString(CultureInfo.InvariantCulture);
        var automation = $"{r.Name}{(r.Position.Length > 0 ? ", " + r.Position : "")}: {r.Min} minutes, {r.Pts} points, " +
            $"{r.Reb} rebounds, {r.Ast} assists, {r.Stl} steals, {r.Blk} blocks, {r.Tov} turnovers, {r.Pf} fouls, " +
            $"field goals {r.Fg}, threes {r.Fg3}, free throws {r.Ft}, plus-minus {r.PlusMinus}";
        // The totals row (PlayerId 0) is plain text; every player links, even one shown by id (the Player page copes).
        var link = !totals && r.PlayerId != 0;
        return new BoxLineItem("", Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible,
            r.PlayerId, r.Name, r.Position, r.Min, N(r.Pts), N(r.Reb), N(r.Ast), N(r.Stl), N(r.Blk), N(r.Tov), N(r.Pf),
            r.Fg, r.Fg3, r.Ft, r.PlusMinus,
            Visible(link), Visible(!link), totals ? FontWeights.SemiBold : FontWeights.Normal,
            totals ? new Thickness(0, 1, 0, 0) : new Thickness(0), accent,
            $"Open {r.Name}", $"Add {r.Name} to Compare", automation);
    }

    // ---- UI → navigation and Compare ----

    private void PlayerLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id } && id != 0) _navigator.Go("Player", id);
    }

    private void AwayNameLink_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Game is { } g) GoToTeam(g.AwayTeamId, g.Season);
    }

    private void HomeNameLink_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Game is { } g) GoToTeam(g.HomeTeamId, g.Season);
    }

    /// <summary>A box score heading: the team's page for the game's season.</summary>
    private void TeamLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id } && ViewModel.Game is { } g) GoToTeam(id, g.Season);
    }

    private void GoToTeam(int teamId, string season)
    {
        if (teamId != 0) _navigator.Go("Team", new TeamRef(teamId, season.Length > 0 ? season : null));
    }

    private void AddToCompare_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BoxLineItem item } || item.PlayerId == 0) return;
        string note;
        try
        {
            note = CompareNote.Add(_compare, item.PlayerId, item.Name);
        }
        catch (Exception ex)
        {
            ShowError("Couldn't add the player to Compare", ex);
            return;
        }
        _note.Show(note);
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
