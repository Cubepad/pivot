using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public partial class App : Application
{
    private Window? _window;

    public ServiceProvider Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        Services = AppServices.Build(DispatcherQueue.GetForCurrentThread());
        var shell = Services.GetRequiredService<ShellViewModel>();

        var migrated = false;
        try
        {
            using var db = Services.GetRequiredService<Func<PivotDb>>()();
            db.Migrate();
            migrated = true;
        }
        catch (Exception ex)
        {
            shell.LastSyncError = "Database: " + ex.Message;
            shell.SyncStatusText = "Sync unavailable";
        }

        _window = new MainWindow(shell, Services.GetRequiredService<Navigator>(), Services.GetRequiredService<Func<PivotDb>>());
        _window.Activate();

        if (migrated)
            _ = shell.StartSyncAsync();
    }
}
