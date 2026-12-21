using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>App preferences. Edits the shell's view model, which saves each change at once.</summary>
public sealed partial class SettingsPage : Page
{
    public ShellViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = ((App)Application.Current).Services.GetRequiredService<ShellViewModel>();
        InitializeComponent();
        Loaded += (_, _) => Bindings.Initialize(); // re-hooks x:Bind after StopTracking; no-op otherwise
        Unloaded += (_, _) => Bindings.StopTracking(); // the view model is a singleton: don't keep this page alive
    }
}
