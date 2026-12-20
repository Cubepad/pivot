using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Sync;

namespace Pivot.Core.ViewModels;

/// <summary>State of the app shell: background sync status shown in the navigation footer.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly Func<IProgress<SyncProgress>, CancellationToken, Task> _runSync;
    private readonly Action<Action> _dispatch;

    [ObservableProperty]
    public partial string SyncStatusText { get; set; } = "Not synced yet";

    [ObservableProperty]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty]
    public partial string? LastSyncError { get; set; }

    /// <summary>Raised on the UI thread whenever sync may have written new data, and once when a run ends.</summary>
    public event EventHandler? SyncDataChanged;

    /// <summary>Raised on the UI thread once per run, after it ends and the status is final.</summary>
    public event EventHandler? SyncCompleted;

    /// <param name="dispatch">Runs an action on the UI thread. Defaults to running inline.</param>
    public ShellViewModel(Func<IProgress<SyncProgress>, CancellationToken, Task> runSync, Action<Action>? dispatch = null)
    {
        _runSync = runSync;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Runs the sync; never throws into the caller.</summary>
    public async Task StartSyncAsync()
    {
        if (IsSyncing) return;
        IsSyncing = true;
        try
        {
            await _runSync(new DispatchingProgress(this), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Cancelling is not a failure.
        }
        catch (Exception ex)
        {
            // Sync failure must never reach the UI as an exception, but it must not read as "Up to date".
            _dispatch(() => LastSyncError = ex.Message);
        }
        finally
        {
            _dispatch(() =>
            {
                IsSyncing = false;
                SyncStatusText = FinalText();
                SyncDataChanged?.Invoke(this, EventArgs.Empty);
                SyncCompleted?.Invoke(this, EventArgs.Empty);
            });
        }
    }

    public void OnProgress(SyncProgress p)
    {
        if (p.Error != null)
        {
            LastSyncError = p.Season is ""
                ? p.Error
                : $"{p.Season} {p.SeasonType}".TrimEnd() + ": " + p.Error;
            return;
        }

        SyncStatusText = p.Season is "" ? FinalText() : $"Syncing {p.Season} · {p.Done} of {p.Total}";
        SyncDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private string FinalText() => LastSyncError is null ? "Up to date" : "Synced with errors";

    private sealed class DispatchingProgress(ShellViewModel vm) : IProgress<SyncProgress>
    {
        public void Report(SyncProgress value) => vm._dispatch(() => vm.OnProgress(value));
    }
}
