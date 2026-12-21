using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public partial class App : Application
{
    private MainWindow? _window;

    public ServiceProvider Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    /// <summary>
    /// Last line of defence for exceptions thrown on the UI thread: log them, keep the app running unless the
    /// process is in a state it can't recover from, and say something went wrong.
    /// </summary>
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        var ex = e.Exception;
        Log(ex, e.Message);
        if (_window == null) return; // failed before there was a window to recover into
        if (ex is OutOfMemoryException or AccessViolationException or BadImageFormatException or InvalidProgramException)
            return; // fatal: let it crash
        e.Handled = true;
        try { _window?.ShowAppError(ex?.Message is { Length: > 0 } m ? m : e.Message); }
        catch (Exception) { /* showing the error must not throw again */ }
    }

    private static void Log(Exception? ex, string message)
    {
        var entry = $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        Debug.WriteLine(entry);
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pivot");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "error.log"), entry);
        }
        catch (Exception) { /* logging is best effort */ }
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        Services = AppServices.Build(DispatcherQueue.GetForCurrentThread());

        // Migrate before the shell view model exists: its constructor reads the sync settings.
        Exception? migrateError = null;
        try
        {
            using var db = Services.GetRequiredService<Func<PivotDb>>()();
            db.Migrate();
        }
        catch (Exception ex)
        {
            migrateError = ex;
        }

        var shell = Services.GetRequiredService<ShellViewModel>();
        if (migrateError != null)
        {
            shell.SyncAvailable = false; // Refresh stays off: a sync would run against an unmigrated schema
            shell.LastSyncError = "Database: " + migrateError.Message;
            shell.SyncStatusText = "Sync unavailable";
        }
        else if (!shell.SyncOnStartup)
        {
            shell.SyncStatusText = ""; // nothing to report until Refresh runs a sync this session
        }

        _window = new MainWindow(shell, Services.GetRequiredService<Navigator>(), Services.GetRequiredService<Func<PivotDb>>());
        _window.Activate();

        // Comparisons update as new games sync: once per finished run (raised on the UI thread), not on every progress tick.
        shell.SyncCompleted += (_, _) =>
        {
            try { Services.GetRequiredService<CompareViewModel>().Refresh(); }
            catch (Exception ex) { Log(ex, "Refreshing Compare after sync failed"); }
        };

        if (migrateError == null && shell.SyncOnStartup)
            _ = shell.StartSyncAsync();
    }
}
