using Microsoft.UI.Xaml;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    public ShellViewModel ViewModel { get; }

    public MainWindow(ShellViewModel viewModel, Navigator navigator)
    {
        ViewModel = viewModel;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        navigator.Attach(ContentFrame, Nav);
        navigator.Go("Home");
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);
}
