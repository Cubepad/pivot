using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class HomePage : Page
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private readonly Func<PivotDb> _openDb;
    private readonly CompareViewModel _compare;
    private bool _stopped;

    public HomeViewModel ViewModel { get; }

    public HomePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page.
        ViewModel = services.GetRequiredService<HomeViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _compare = services.GetRequiredService<CompareViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            if (_stopped) // unloaded and shown again: the pass was cancelled
            {
                _stopped = false;
                StartLoad();
            }
        };
        Unloaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted;
            _stopped = true;
            ViewModel.Cancel();
        };
        RenderAll();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        StartLoad();
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it).</summary>
    private void OnSyncCompleted(object? sender, EventArgs e) => StartLoad();

    private void StartLoad() => _ = ViewModel.Load(); // never faults: failures land in ErrorMessage

    public static string Record(int wins, int losses) => $"{wins}-{losses}";

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => RenderAll();

    private void RenderAll()
    {
        var results = ViewModel.Results.Select(GamesPage.Item).ToList();
        ResultsList.ItemsSource = results;
        ResultsList.Visibility = results.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ResultsEmptyText.Text = HomeViewModel.NoResultsText;
        ResultsEmptyText.Visibility = ViewModel.ResultsEmpty ? Visibility.Visible : Visibility.Collapsed;
        ResultsTitle.Text = ViewModel.ResultsDate is { } d
            ? $"Latest results \u2014 {d.ToString("d MMM", CultureInfo.CurrentCulture)}"
            : "Latest results";

        var today = ViewModel.Today.Select(GamesPage.Item).ToList();
        TodayList.ItemsSource = today;
        TodaySection.Visibility = today.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        EastList.ItemsSource = ViewModel.East;
        WestList.ItemsSource = ViewModel.West;
        StandingsTables.Visibility = ViewModel.StandingsEmpty ? Visibility.Collapsed : Visibility.Visible;
        StandingsEmptyText.Text = HomeViewModel.NoStandingsText;
        StandingsEmptyText.Visibility = ViewModel.StandingsEmpty ? Visibility.Visible : Visibility.Collapsed;

        SavedList.ItemsSource = ViewModel.Saved;
        SavedList.Visibility = ViewModel.SavedEmpty ? Visibility.Collapsed : Visibility.Visible;
        SavedEmptyText.Text = HomeViewModel.NoSavedText;
        SavedEmptyText.Visibility = ViewModel.SavedEmpty ? Visibility.Visible : Visibility.Collapsed;

        if (ViewModel.ErrorMessage is { } message)
        {
            ErrorBar.Title = "Couldn't load Home";
            ErrorBar.Message = message;
            ErrorBar.IsOpen = true;
        }
        else ErrorBar.IsOpen = false;
    }

    // ---- UI → navigation ----

    private void GameList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameRowItem game) _navigator.Go("Game", game.GameId);
    }

    private void Standing_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StandingRowVm { TeamId: not 0 } row) _navigator.Go("Team", new TeamRef(row.TeamId, row.Season));
    }

    /// <summary>Opens the comparison the way the Saved page does: loads it into Compare, then goes there.</summary>
    private void Saved_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SavedItem item) return;
        try
        {
            SavedComparison? saved;
            using (var db = _openDb()) saved = db.GetSavedComparisons().FirstOrDefault(s => s.Id == item.Id);
            if (saved == null) { StartLoad(); return; } // deleted elsewhere: refresh
            _compare.Load(saved);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = $"Couldn't open \u201c{item.Name}\u201d";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return;
        }
        _navigator.Go("Compare");
    }

    private void SeeGames_Click(object sender, RoutedEventArgs e) => _navigator.Go("Games", ViewModel.ResultsDate);

    private void SeeStandings_Click(object sender, RoutedEventArgs e) => _navigator.Go("Standings");

    private void SeeSaved_Click(object sender, RoutedEventArgs e) => _navigator.Go("Saved");
}
