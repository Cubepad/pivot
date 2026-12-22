using Pivot.Core.Data;
using Pivot.Core.Sync;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class ShellViewModelTests : IDisposable
{
    private static ShellViewModel Make(Func<IProgress<SyncProgress>, CancellationToken, Task>? run = null) =>
        new(run ?? ((_, _) => Task.CompletedTask));

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 41, 0, TimeSpan.Zero);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-shell-{Guid.NewGuid():N}.db");

    public ShellViewModelTests()
    {
        using var db = Open();
        db.Migrate();
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private ShellViewModel MakeWithDb(Func<IProgress<SyncProgress>, CancellationToken, Task>? run = null, FakeTime? time = null) =>
        new(run ?? ((_, _) => Task.CompletedTask), null, Open, time ?? new FakeTime(T0));

    private string? Stored(string key)
    {
        using var db = Open();
        return db.GetSetting(key);
    }

    [Fact]
    public async Task Successful_run_sets_last_updated_and_persists_it()
    {
        var vm = MakeWithDb();
        Assert.Null(vm.LastUpdated);
        await vm.StartSyncAsync();

        Assert.Equal(T0, vm.LastUpdated);
        Assert.Equal(T0.ToString("O"), Stored("sync.last_updated"));
        Assert.Equal(T0, MakeWithDb().LastUpdated);
    }

    [Fact]
    public async Task SyncIfDue_waits_for_the_interval_also_after_a_failure()
    {
        var (runs, fail) = (0, false);
        var time = new FakeTime(T0);
        var vm = MakeWithDb((_, _) => { runs++; return fail ? throw new IOException("offline") : Task.CompletedTask; }, time);
        await vm.SyncIfDue(0);
        Assert.Equal(0, runs);
        await vm.SyncIfDue(30); // never synced
        time.Now = T0.AddMinutes(29);
        await vm.SyncIfDue(30);
        Assert.Equal(1, runs);
        time.Now = T0.AddMinutes(30);
        fail = true;
        await vm.SyncIfDue(30);
        time.Now = T0.AddMinutes(31);
        await vm.SyncIfDue(30);
        Assert.Equal(2, runs);
        time.Now = T0.AddMinutes(60);
        await vm.SyncIfDue(30);
        Assert.Equal(3, runs);
    }

    [Fact]
    public async Task LastUpdatedText_follows_LastUpdated()
    {
        var vm = MakeWithDb();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Not synced yet", vm.LastUpdatedText);
        await vm.StartSyncAsync();
        Assert.Contains(nameof(ShellViewModel.LastUpdatedText), changed);
        Assert.StartsWith("Stats updated", vm.LastUpdatedText);
    }

    [Fact]
    public async Task RefreshLastUpdatedText_rewords_for_the_current_time()
    {
        var time = new FakeTime(T0);
        var vm = MakeWithDb(time: time);
        await vm.StartSyncAsync();
        var sameDay = vm.LastUpdatedText;

        time.Now = T0.AddDays(2);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.RefreshLastUpdatedText();

        Assert.Contains(nameof(ShellViewModel.LastUpdatedText), changed);
        Assert.Contains(nameof(ShellViewModel.StatusText), changed);
        Assert.NotEqual(sameDay, vm.LastUpdatedText);
    }

    [Fact]
    public async Task Run_with_progress_error_does_not_move_last_updated()
    {
        var vm = MakeWithDb((p, _) =>
        {
            p.Report(new("2019-20", "Playoffs", 1, 2, "HTTP 500"));
            return Task.CompletedTask;
        });
        await vm.StartSyncAsync();
        Assert.Null(vm.LastUpdated);
        Assert.Null(Stored("sync.last_updated"));
    }

    [Fact]
    public async Task Throwing_run_does_not_move_last_updated()
    {
        var vm = MakeWithDb((_, _) => throw new InvalidOperationException("boom"));
        await vm.StartSyncAsync();
        Assert.Null(vm.LastUpdated);
        Assert.Null(Stored("sync.last_updated"));
    }

    [Fact]
    public async Task Cancelled_run_does_not_move_last_updated()
    {
        var vm = MakeWithDb((_, _) => throw new OperationCanceledException());
        await vm.StartSyncAsync();
        Assert.Null(vm.LastUpdated);
        Assert.Null(Stored("sync.last_updated"));
    }

    [Fact]
    public async Task Failed_run_keeps_the_previous_last_updated()
    {
        var time = new FakeTime(T0);
        var fail = false;
        var vm = MakeWithDb((_, _) => fail ? throw new InvalidOperationException("x") : Task.CompletedTask, time);
        await vm.StartSyncAsync();
        fail = true;
        time.Now = T0.AddHours(3);
        await vm.StartSyncAsync();
        Assert.Equal(T0, vm.LastUpdated);
        Assert.Equal(T0.ToString("O"), Stored("sync.last_updated"));
    }

    [Fact]
    public async Task Second_start_while_syncing_is_ignored()
    {
        var gate = new TaskCompletionSource();
        var calls = 0;
        var vm = MakeWithDb((_, _) => { calls++; return gate.Task; });

        var first = vm.StartSyncAsync();
        await vm.StartSyncAsync();
        Assert.Equal(1, calls);

        gate.SetResult();
        await first;
        Assert.Equal(1, calls);
        Assert.False(vm.IsSyncing);
    }

    [Fact]
    public async Task Error_is_cleared_when_a_new_run_starts()
    {
        var first = true;
        string? seenAtStart = "unset";
        ShellViewModel? vm = null;
        vm = MakeWithDb((_, _) =>
        {
            if (first) throw new InvalidOperationException("boom");
            seenAtStart = vm!.LastSyncError;
            return Task.CompletedTask;
        });
        await vm.StartSyncAsync();
        Assert.Equal("boom", vm.LastSyncError);

        first = false;
        await vm.StartSyncAsync();
        Assert.Null(seenAtStart);
        Assert.Null(vm.LastSyncError);
        Assert.Equal("Up to date", vm.SyncStatusText);
    }

    [Fact]
    public void Sync_on_startup_defaults_true_and_persists_false()
    {
        var vm = MakeWithDb();
        Assert.True(vm.SyncOnStartup);
        Assert.Null(Stored("sync.on_startup"));

        vm.SyncOnStartup = false;
        Assert.Equal("false", Stored("sync.on_startup"));
        Assert.False(MakeWithDb().SyncOnStartup);

        vm.SyncOnStartup = true;
        Assert.Equal("true", Stored("sync.on_startup"));
        Assert.True(MakeWithDb().SyncOnStartup);
    }

    [Fact]
    public void Broken_database_falls_back_to_defaults()
    {
        var vm = new ShellViewModel((_, _) => Task.CompletedTask, null,
            () => throw new Microsoft.Data.Sqlite.SqliteException("disk I/O error", 10), new FakeTime(T0));
        Assert.True(vm.SyncOnStartup);
        Assert.Null(vm.LastUpdated);
        vm.SyncOnStartup = false;
        Assert.False(vm.SyncOnStartup);
    }

    [Fact]
    public async Task CanRefresh_follows_IsSyncing()
    {
        var gate = new TaskCompletionSource();
        var vm = MakeWithDb((_, _) => gate.Task);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(vm.CanRefresh);

        var run = vm.StartSyncAsync();
        Assert.False(vm.CanRefresh);
        Assert.Contains(nameof(ShellViewModel.CanRefresh), changed);

        gate.SetResult();
        await run;
        Assert.True(vm.CanRefresh);
    }

    [Fact]
    public void Sync_is_available_by_default()
    {
        var vm = Make();
        Assert.True(vm.SyncAvailable);
        Assert.True(vm.CanRefresh);
    }

    [Fact]
    public void CanRefresh_is_false_when_sync_is_unavailable_and_raises_change()
    {
        var vm = Make();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SyncAvailable = false;

        Assert.False(vm.CanRefresh);
        Assert.Contains(nameof(ShellViewModel.CanRefresh), changed);
    }

    [Fact]
    public async Task Start_does_nothing_when_sync_is_unavailable()
    {
        var calls = 0;
        var vm = Make((_, _) => { calls++; return Task.CompletedTask; });
        vm.SyncAvailable = false;
        vm.LastSyncError = "Database: broken";
        vm.SyncStatusText = "Sync unavailable";
        var completed = 0;
        vm.SyncCompleted += (_, _) => completed++;

        await vm.StartSyncAsync();

        Assert.Equal(0, calls);
        Assert.Equal(0, completed);
        Assert.False(vm.IsSyncing);
        Assert.Equal("Database: broken", vm.LastSyncError);
        Assert.Equal("Sync unavailable", vm.SyncStatusText);
    }

    [Fact]
    public void Progress_updates_status_text()
    {
        var vm = Make();
        vm.OnProgress(new("2019-20", "Regular Season", 3, 62, null));
        Assert.Equal("Syncing 2019-20 · 3 of 62", vm.SyncStatusText);
    }

    [Fact]
    public async Task Error_is_kept_but_sync_continues()
    {
        ShellViewModel? vm = null;
        var duringSync = false;
        vm = Make((p, _) =>
        {
            p.Report(new("2019-20", "Regular Season", 3, 62, "HTTP 403"));
            duringSync = vm!.IsSyncing;
            return Task.CompletedTask;
        });
        await vm.StartSyncAsync();
        Assert.True(duringSync);
        Assert.Contains("2019-20", vm.LastSyncError);
        Assert.Contains("403", vm.LastSyncError);
    }

    [Fact]
    public void Players_and_whole_run_errors_are_formatted()
    {
        var vm = Make();
        vm.OnProgress(new("players", "", 0, 62, "HTTP 403"));
        Assert.Equal("players: HTTP 403", vm.LastSyncError);
        vm.OnProgress(new("", "", 0, 0, "disk full"));
        Assert.Equal("disk full", vm.LastSyncError);
    }

    [Fact]
    public async Task Start_completes_and_stops_syncing_when_runSync_throws()
    {
        var vm = Make((_, _) => throw new InvalidOperationException("boom"));
        await vm.StartSyncAsync();
        Assert.False(vm.IsSyncing);
        Assert.Equal("boom", vm.LastSyncError);
        Assert.Equal("Synced with errors", vm.SyncStatusText);
    }

    [Fact]
    public async Task Cancelled_run_is_not_an_error()
    {
        var vm = Make((_, _) => throw new OperationCanceledException());
        await vm.StartSyncAsync();
        Assert.Null(vm.LastSyncError);
    }

    [Fact]
    public async Task Status_is_up_to_date_after_clean_run()
    {
        var vm = Make((p, _) =>
        {
            p.Report(new("2019-20", "Regular Season", 0, 2, null));
            p.Report(new("", "", 2, 2, null));
            return Task.CompletedTask;
        });
        await vm.StartSyncAsync();
        Assert.Equal("Up to date", vm.SyncStatusText);
        Assert.False(vm.IsSyncing);
        Assert.Null(vm.LastSyncError);
    }

    [Fact]
    public async Task Status_says_errors_when_a_pair_failed()
    {
        var vm = Make((p, _) =>
        {
            p.Report(new("2019-20", "Playoffs", 1, 2, "HTTP 500"));
            p.Report(new("", "", 2, 2, null));
            return Task.CompletedTask;
        });
        await vm.StartSyncAsync();
        Assert.Equal("Synced with errors", vm.SyncStatusText);
    }

    [Fact]
    public async Task SyncDataChanged_fires_on_progress_and_when_the_run_ends_but_not_on_errors()
    {
        var events = new List<string>();
        ShellViewModel? vm = null;
        vm = Make((p, _) =>
        {
            p.Report(new("2019-20", "Regular Season", 0, 2, null));
            events.Add("after progress");
            p.Report(new("2019-20", "Playoffs", 1, 2, "HTTP 500"));
            events.Add("after error");
            return Task.CompletedTask;
        });
        vm.SyncDataChanged += (_, _) => events.Add("changed");

        await vm.StartSyncAsync();

        Assert.Equal(new[] { "changed", "after progress", "after error", "changed" }, events);
    }

    [Fact]
    public async Task SyncCompleted_fires_once_per_run_after_status_is_final()
    {
        var events = new List<string>();
        ShellViewModel? vm = null;
        vm = Make((p, _) =>
        {
            p.Report(new("2019-20", "Regular Season", 0, 2, null));
            p.Report(new("2019-20", "Regular Season", 1, 2, null));
            return Task.CompletedTask;
        });
        vm.SyncCompleted += (_, _) => events.Add($"completed {vm.IsSyncing}");

        await vm.StartSyncAsync();
        Assert.Equal(new[] { "completed False" }, events);

        await vm.StartSyncAsync();
        Assert.Equal(2, events.Count);
    }
}
