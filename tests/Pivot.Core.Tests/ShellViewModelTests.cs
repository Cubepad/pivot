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
}
