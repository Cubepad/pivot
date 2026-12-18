using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    public ShellViewModel ViewModel { get; }

    public MainWindow(ShellViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        Nav.SelectedItem = Nav.MenuItems[0];
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string name })
            {
            if (name == "Standings") ContentFrame.Navigate(typeof(StandingsPage));
            else ContentFrame.Navigate(typeof(PlaceholderPage), name);
        }
    }
}
