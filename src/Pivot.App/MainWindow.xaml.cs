using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    private readonly Navigator _navigator;
    private readonly Func<PivotDb> _openDb;

    public ShellViewModel ViewModel { get; }

    public MainWindow(ShellViewModel viewModel, Navigator navigator, Func<PivotDb> openDb)
    {
        ViewModel = viewModel;
        _navigator = navigator;
        _openDb = openDb;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        navigator.Attach(ContentFrame, Nav);
        navigator.Go("Home");
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    public static string Years(int fromYear, int toYear) => $"{fromYear}–{toYear + 1}";

    // ---- Player search ----

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        sender.Description = null; // typing clears the last "No player found"
        sender.ItemsSource = Search(sender.Text);
    }

    // Clicking a suggestion, or Enter on a highlighted one, arrives here with ChosenSuggestion set.
    // SuggestionChosen alone isn't used: it also fires while arrowing through the list.
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var player = args.ChosenSuggestion as Player ?? Search(args.QueryText).FirstOrDefault();
        if (player == null)
        {
            sender.Description = string.IsNullOrWhiteSpace(args.QueryText) ? null : "No player found";
            return;
        }
        sender.Description = null;
        sender.Text = "";
        sender.ItemsSource = null;
        _navigator.Go("Player", player.PlayerId);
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
}
