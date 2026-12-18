using Pivot.Core.Sync;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public class ShellViewModelTests
{
    private static ShellViewModel Make(Func<IProgress<SyncProgress>, CancellationToken, Task>? run = null) =>
        new(run ?? ((_, _) => Task.CompletedTask));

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
