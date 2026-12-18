using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");

        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string name })
            ContentFrame.Navigate(typeof(PlaceholderPage), name);
    }
}
