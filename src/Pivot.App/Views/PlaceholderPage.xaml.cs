using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Pivot.App.Views;

/// <summary>Stand-in page that shows the name of the nav item it was opened from.</summary>
public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        NameText.Text = e.Parameter as string ?? string.Empty;
    }
}
