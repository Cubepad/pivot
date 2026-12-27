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
    private DispatcherQueueTimer? _aloneTimer, _lightTimer; // kept here: a timer nobody holds on to stops
    private bool _alone; // running as the score popup, with no main window yet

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
        if (_window == null && !_alone) return; // failed before there was a window to recover into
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
                first.Activated += (_, _) => ui.TryEnqueue(() =>
                {
                    if (_window is not null) _window.BringBack();
                    else if (_alone) OpenMain();
                });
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
        var restart = LightRestart.From(Environment.GetCommandLineArgs());
        if (restart is null && await RunsAlready())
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
        shell.SyncCompleted += OnSyncCompleted;
        if (restart is not null)
        {
            if (migrateError is not null || !await RunAloneAsync(restart)) Environment.Exit(1); // the copy that started this one stays
            StayLight();
            return;
        }
        MakeMain();
        waiting?.Close(); // after the main window is there: the app ends with its last window
        StayLight();
        if (migrateError != null) return;
        WarmUp();
        if (shell.SyncOnStartup) _ = shell.StartSyncAsync();
    }

    private MainWindow MakeMain()
    {
        _window = new MainWindow(Services.GetRequiredService<ShellViewModel>(), Services.GetRequiredService<Navigator>(), Services.GetRequiredService<Func<PivotDb>>(),
            Services.GetRequiredService<AppSettings>(), Services.GetRequiredService<Pivot.Core.Live.LiveScores>(), Services.GetRequiredService<MiniPlayers>());
        _window.Activate();
        return _window;
    }

    /// <summary>What the first pages need, made in the background.</summary>
    private void WarmUp()
    {
        _ = WarmLatestLogosAsync();
        _ = WarmLeagueAverages().ContinueWith(t => Log(t.Exception, "Warming the league averages failed"), TaskContinuationOptions.OnlyOnFaulted);
    }

    // ---- The score popup alone ----

    /// <summary>
    /// Runs as the popup of the copy that started this one, in its place: no main window, no sync at the start and nothing warmed up.
    /// False when that copy goes on instead.
    /// </summary>
    private async Task<bool> RunAloneAsync(LightRestart restart)
    {
        var minis = Services.GetRequiredService<MiniPlayers>();
        var live = Services.GetRequiredService<Pivot.Core.Live.LiveScores>();
        Motion.Allowed = Services.GetRequiredService<AppSettings>().Animations;
        minis.IsAlone = true;
        minis.MainIsHidden = () => true; // until there is one, which then answers itself
        minis.GameWanted += id => { if (_window is null) OpenMain(id); };
        if (!await minis.PrepareAsync(restart.Popup) || !await restart.MayShowAsync()) return false;
        await minis.ShowPreparedAsync(restart.Popup);
        await restart.TakeOverAsync();
        _alone = true;
        await RunsAlready(); // makes this the copy that starting Pivot again brings back

        _aloneTimer = DispatcherQueue.GetForCurrentThread().CreateTimer(); // the main window has its own
        _aloneTimer.Interval = Pivot.Core.Live.LiveScores.Interval;
        _aloneTimer.Tick += (_, _) =>
        {
            if (_window is not null) _aloneTimer.Stop();
            else if (minis.AnyVisible) _ = live.TickAsync();
        };
        _aloneTimer.Start();
        return true;
    }

    /// <summary>The main window, wanted after all, with what an ordinary start does besides.</summary>
    private void OpenMain(string? gameId = null)
    {
        Services.GetRequiredService<MiniPlayers>().IsAlone = false;
        var window = MakeMain();
        if (gameId is null) window.BringBack();
        else window.OpenGame(gameId);
        WarmUp();
        _ = Services.GetRequiredService<ShellViewModel>().SyncIfDue(Services.GetRequiredService<AppSettings>().SyncEveryMinutes);
    }

    private bool _synced; // since this copy started

    /// <summary>
    /// Closed with only the score popup open, Pivot soon starts itself again as that alone: the pages, pictures and window it still
    /// holds are two thirds of its memory, and nothing short of ending gives them back. A sync leaves much behind as well.
    /// </summary>
    private void StayLight()
    {
        if (Debugger.IsAttached) return; // the new copy would run without it
        var minis = Services.GetRequiredService<MiniPlayers>();
        var live = Services.GetRequiredService<Pivot.Core.Live.LiveScores>();
        var shell = Services.GetRequiredService<ShellViewModel>();
        var rule = new Pivot.Core.Live.PopupAlone();
        var restarting = false;
        _lightTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _lightTimer.Interval = TimeSpan.FromSeconds(10);
        _lightTimer.Tick += async (_, _) =>
        {
            if (restarting || !rule.IsDue(DateTimeOffset.UtcNow, IsIdle()) || minis.OnlyScore() is not { } popup) return;
            restarting = true;
            try
            {
                if (await LightRestart.StartAsync(popup, () => IsIdle() && minis.OnlyScore() is { } now && now.GameId == popup.GameId && now.At == popup.At))
                    Environment.Exit(0);
            }
            catch (Exception ex) { Log(ex, "Starting again as the score popup failed"); }
            rule.Failed(DateTimeOffset.UtcNow);
            restarting = false;
        };
        _lightTimer.Start();

        bool IsIdle() => (_window is not null || _synced) && minis.AnyVisible && minis.MainIsHidden() && !shell.IsSyncing && !live.AwaitsResults;
    }

    private async void OnSyncCompleted(object? sender, EventArgs e)
    {
        _synced = true;
        if (_window is null) // the popup alone has no use for the rest, and the next sync catches up
        {
            Services.GetRequiredService<LeagueAveragesCache>().Invalidate();
            return;
        }
        var shell = Services.GetRequiredService<ShellViewModel>();
        // Comparisons update as new games sync: once per finished run (raised on the UI thread), not on every progress tick.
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
