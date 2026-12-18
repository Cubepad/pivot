using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class SavedPage : Page
{
    private readonly Func<PivotDb> _openDb;
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;

    public SavedViewModel ViewModel { get; }

    public SavedPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<SavedViewModel>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        ViewModel.Items.CollectionChanged += (_, _) => UpdateEmptyState();
        Loaded += (_, _) => Bindings.Initialize(); // re-hooks x:Bind after StopTracking; no-op otherwise
        Unloaded += (_, _) => Bindings.StopTracking();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try { ViewModel.Load(); }
        catch (Exception ex)
        {
            ViewModel.Items.Clear();
            ShowError("Couldn't load saved comparisons", ex);
        }
        UpdateEmptyState();
    }

    public static string ModeLabel(string mode) => mode switch
    {
        "HeadToHead" => "Head-to-head",
        "Career" => "Career",
        _ => "This season",
    };

    public static string DateLabel(DateTimeOffset createdAt) => createdAt.ToLocalTime().ToString("d MMM yyyy");

    public static string DeleteLabel(string name) => $"Delete {name}";

    private void UpdateEmptyState()
    {
        var empty = ViewModel.Items.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SavedList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SavedList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SavedItem item) return;
        try
        {
            SavedComparison? saved;
            using (var db = _openDb()) saved = db.GetSavedComparisons().FirstOrDefault(s => s.Id == item.Id);
            if (saved == null) { ViewModel.Load(); return; } // deleted elsewhere: refresh
            _compare.Load(saved);
        }
        catch (Exception ex)
        {
            ShowError($"Couldn't open \u201c{item.Name}\u201d", ex);
            return;
        }
        _navigator.Go("Compare");
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: long id }) return;
        try { ViewModel.Delete(id); }
        catch (Exception ex) { ShowError("Couldn't delete the comparison", ex); }
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
