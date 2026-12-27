using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Pivot.App.Controls;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Images;
using Pivot.Core.Stats;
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

    /// <summary>Shows an error in the bar above the page, for a control that has no bar of its own.</summary>
    internal void ShowError(string message) => _window?.ShowAppError(message);

    internal static void Log(Exception? ex, string message)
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

    /// <summary>
    /// Pivot runs once: it may be hidden, with only the score popup on screen, and starting it again should bring that one back.
    /// True when another copy runs, which has been told; a copy elsewhere on the disk counts as another app.
    /// </summary>
    private async Task<bool> RunsAlready()
    {
        try
        {
            var first = AppInstance.FindOrRegisterForKey("Pivot");
            if (first.IsCurrent)
            {
                var ui = DispatcherQueue.GetForCurrentThread();
                first.Activated += (_, _) => ui.TryEnqueue(() => _window?.BringBack());
                return false;
            }
            AllowSetForegroundWindow(first.ProcessId); // only the program just started may hand over the focus
            await first.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            return true;
        }
        catch (Exception ex)
        {
            Log(ex, "Looking for a running Pivot failed");
            return false; // a second copy is better than none
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint process);

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        if (await RunsAlready())
        {
            Environment.Exit(0);
            return;
        }
        Services = AppServices.Build(DispatcherQueue.GetForCurrentThread());
        Window? waiting = null;

        // Migrate before the shell view model exists: its constructor reads the sync settings.
        Exception? migrateError = null;
        try
        {
            using var db = Services.GetRequiredService<Func<PivotDb>>()();
            if (db.MigratesSlowly())
            {
                waiting = WaitingWindow();
                await Task.Run(db.Migrate); // nothing else uses the database yet
            }
            else db.Migrate();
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

        Accent.Use(Services.GetRequiredService<AppSettings>().Colour); // before the first window makes its brushes
        _window = new MainWindow(shell, Services.GetRequiredService<Navigator>(), Services.GetRequiredService<Func<PivotDb>>(),
            Services.GetRequiredService<AppSettings>(), Services.GetRequiredService<Pivot.Core.Live.LiveScores>(), Services.GetRequiredService<MiniPlayers>());
        _window.Activate();
        waiting?.Close(); // after the main window is there: the app ends with its last window

        // Comparisons update as new games sync: once per finished run (raised on the UI thread), not on every progress tick.
        shell.SyncCompleted += async (_, _) =>
        {
            // New games change the league averages: mark them out of date (readers keep the last ones meanwhile), recompute
            // off the UI thread, and refresh Compare only once the new figures are in so it never computes them itself.
            _prefetchCts?.Cancel(); // a pass from the previous sync is out of date
            if (shell.LastSyncError is null) // an offline or failed sync would only queue doomed downloads
            {
                PrefetchLogos();
                _ = WarmLatestLogosAsync();
            }
            try { await WarmLeagueAverages(invalidate: true); }
            catch (Exception ex) { Log(ex, "Computing the league averages after sync failed"); }
            try { Services.GetRequiredService<CompareViewModel>().Refresh(); }
            catch (Exception ex) { Log(ex, "Refreshing Compare after sync failed"); }
            if (shell.LastSyncError is null) _ = Task.Run(() => Services.GetRequiredService<Pivot.Core.Awards.AwardsService>().RunAsync(CancellationToken.None));
            if (shell.LastSyncError is null) _ = Task.Run(() => Services.GetRequiredService<Pivot.Core.Quarters.QuarterStatsService>().RefreshAsync());
        };

        if (migrateError == null) _ = WarmLatestLogosAsync();
        if (migrateError == null) _ = WarmLeagueAverages().ContinueWith(t => Log(t.Exception, "Warming the league averages failed"), TaskContinuationOptions.OnlyOnFaulted);
        if (migrateError == null && shell.SyncOnStartup)
            _ = shell.StartSyncAsync();
    }

    /// <summary>A small window for an update that goes through every stored game, which takes too long to show nothing.</summary>
    private static Window WaitingWindow()
    {
        var text = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock { Text = "Getting Pivot ready", Style = (Style)Current.Resources["BodyStrongTextBlockStyle"] });
        text.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = "Making room for every season back to 1946-47. This happens once and takes less than a minute.", TextWrapping = TextWrapping.Wrap, MaxWidth = 300,
        });
        var window = new Window
        {
            Title = "Pivot", SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop(),
            Content = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 24, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Children = { new Microsoft.UI.Xaml.Controls.ProgressRing { IsActive = true }, text },
            },
        };
        window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        window.AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode; // as the rest of it
        window.Activate();
        var scale = window.Content.XamlRoot?.RasterizationScale ?? 1;
        window.AppWindow.Resize(new((int)(460 * scale), (int)(200 * scale)));
        return window;
    }

    /// <summary>
    /// Computes the league averages on the thread pool so Player and Compare find them ready. With <paramref name="invalidate"/>
    /// the cached ones are first marked out of date. Throws when the computation fails.
    /// </summary>
    private Task WarmLeagueAverages(bool invalidate = false)
    {
        var cache = Services.GetRequiredService<LeagueAveragesCache>();
        if (invalidate) cache.Invalidate();
        return cache.GetAsync(Services.GetRequiredService<Func<PivotDb>>());
    }

    /// <summary>Finds the latest synced season off the UI thread, then warms its logos. Does nothing before the first sync.</summary>
    private async Task WarmLatestLogosAsync()
    {
        try
        {
            var openDb = Services.GetRequiredService<Func<PivotDb>>();
            var season = await Task.Run(() =>
            {
                using var db = openDb();
                return db.LatestStandingsSeason();
            });
            if (season is not null) await WarmLogos(season);
        }
        catch (Exception ex) { Log(ex, "Warming the logos failed"); }
    }

    /// <summary>
    /// Decodes the logos already on disk for every team in <paramref name="season"/> into the image memory cache so pages
    /// show them at once. Runs on the UI thread, yielding to the dispatcher at low priority between teams; never downloads.
    /// </summary>
    internal async Task WarmLogos(string season)
    {
        var openDb = Services.GetRequiredService<Func<PivotDb>>();
        var cache = Services.GetRequiredService<ImageCache>();
        var queue = DispatcherQueue.GetForCurrentThread();
        var teams = await Task.Run(() =>
        {
            using var db = openDb();
            return db.GetTeamsInSeason(season);
        });
        foreach (var t in teams)
        {
            if (ImageKeys.Logo(t.TeamId, season) is not { } key) continue;
            try
            {
                foreach (var size in (double[])[56, 28, 20]) await ImageLoader.WarmAsync(key, cache, size); // cards, Home's rows, lists
            }
            catch (Exception) { /* one bad file must not stop the rest */ }
            var yielded = new TaskCompletionSource();
            if (!queue.TryEnqueue(DispatcherQueuePriority.Low, () => yielded.SetResult())) return;
            await yielded.Task;
        }
    }

    private int _prefetching; // 1 while a logo prefetch pass runs
    private CancellationTokenSource? _prefetchCts;

    /// <summary>
    /// After a sync: one background pass that fetches the current season's team logos so they are on disk for offline use.
    /// Never touches the UI thread; skipped while the previous pass runs; errors are ignored.
    /// </summary>
    private void PrefetchLogos()
    {
        if (Interlocked.Exchange(ref _prefetching, 1) == 1) return;
        var openDb = Services.GetRequiredService<Func<PivotDb>>();
        var cache = Services.GetRequiredService<ImageCache>();
        var cts = _prefetchCts = new CancellationTokenSource();
        var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                var season = Seasons.Current(DateOnly.FromDateTime(DateTime.Now));
                IReadOnlyList<TeamSeason> teams;
                using (var db = openDb()) teams = db.GetTeamsInSeason(season);
                foreach (var t in teams)
                {
                    if (ImageKeys.Logo(t.TeamId, season) is { } key)
                    {
                        ct.ThrowIfCancellationRequested();
                        await cache.GetAsync(key, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log(ex, "Logo prefetch failed"); }
            finally { Interlocked.Exchange(ref _prefetching, 0); }
        });
    }
}
