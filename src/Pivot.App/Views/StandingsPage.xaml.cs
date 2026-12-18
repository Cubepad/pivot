using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class StandingsPage : Page
{
    private static readonly (string Tag, string Label)[] Columns =
    {
        ("Rank", "Rank"), ("Team", "Team"), ("Wins", "W"), ("Losses", "L"), ("WinPct", "PCT"),
        ("GamesBack", "GB"), ("Home", "Home"), ("Road", "Road"), ("Last10", "L10"), ("Streak", "Streak"),
    };

    private readonly ShellViewModel _shell;

    public StandingsViewModel ViewModel { get; }

    public StandingsPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<StandingsViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        InitializeComponent();

        ViewBar.SelectedItem = ViewBar.Items.First(i => (string)i.Tag == ViewModel.View);
        UpdateHeaders();
        Loaded += (_, _) =>
        {
            Unsubscribe(); // Loaded can repeat without an Unloaded in between
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            _shell.SyncDataChanged += OnSyncDataChanged;
        };
        Unloaded += (_, _) => Unsubscribe();
    }

    private void Unsubscribe()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _shell.SyncDataChanged -= OnSyncDataChanged;
    }

    private void OnSyncDataChanged(object? sender, EventArgs e) => ViewModel.Refresh();

    public Visibility ShowWhenEmpty(bool isEmpty) => isEmpty ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ShowWhenLoaded(bool isEmpty) => isEmpty ? Visibility.Collapsed : Visibility.Visible;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StandingsViewModel.SortColumn) or nameof(StandingsViewModel.SortDescending))
            UpdateHeaders();
    }

    private void UpdateHeaders()
    {
        foreach (var button in HeaderRow.Children.OfType<Button>())
        {
            var tag = (string)button.Tag;
            var label = Columns.First(c => c.Tag == tag).Label;
            if (tag == ViewModel.SortColumn)
                label += ViewModel.SortDescending ? " ▼" : " ▲";
            button.Content = label;
        }
    }

    private void Header_Click(object sender, RoutedEventArgs e) =>
        ViewModel.SortBy((string)((Button)sender).Tag);

    private void ViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string view)
            ViewModel.View = view;
    }

    /// <summary>Shades playoff and play-in spots in the conference views (see <see cref="StandingsFormat.Zone"/>).</summary>
    private void RowsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is not ListViewItem container || args.Item is not StandingRowVm row) return;
        container.Background = StandingsFormat.Zone(row.Rank, ViewModel.View, ViewModel.SelectedSeason) switch
        {
            StandingsZone.Playoff => (Brush)Resources["PlayoffZoneBrush"],
            StandingsZone.PlayIn => (Brush)Resources["PlayInZoneBrush"],
            _ => null,
        };
    }
}
