using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Live;
using Pivot.Core.Sync;

namespace Pivot.Core.ViewModels;

/// <summary>State of the app shell: background sync status shown in the navigation footer.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly Func<IProgress<SyncProgress>, CancellationToken, Task> _runSync;
    private readonly Action<Action> _dispatch;
    private readonly Func<PivotDb>? _openDb;
    private readonly TimeProvider _time;
    private readonly bool _loaded;

    private const string SyncOnStartupKey = "sync.on_startup";
    private const string LastUpdatedKey = "sync.last_updated";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDetail))]
    public partial string SyncStatusText { get; set; } = "Not synced yet";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh), nameof(StatusText), nameof(StatusDetail), nameof(ShowsLive))]
    public partial bool IsSyncing { get; set; }

    /// <summary>
    /// Whether syncing can work at all this session; false when the database couldn't be migrated, so a sync would
    /// run against the wrong schema. Defaults to true.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    public partial bool SyncAvailable { get; set; } = true;

    /// <summary>Whether a new sync may be started: never while one is running or when sync is unavailable.</summary>
    public bool CanRefresh => SyncAvailable && !IsSyncing;

    /// <summary>When the last clean sync finished, or null if none is recorded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastUpdatedText), nameof(StatusText), nameof(StatusDetail))]
    public partial DateTimeOffset? LastUpdated { get; set; }

    public string LastUpdatedText =>
        SyncText.LastUpdated(LastUpdated, _time.GetUtcNow(), TimeZoneInfo.Local, CultureInfo.CurrentCulture);

    /// <summary>Re-reads every text that depends on the clock, so "5 min ago" and "yesterday" stay correct.</summary>
    public void RefreshLastUpdatedText()
    {
        OnPropertyChanged(nameof(LastUpdatedText));
        LiveChanged();
    }

    private LiveScores? _live;

    /// <summary>Shows these live scores in the status. Called once, after both exist: the live scores start this view model's sync.</summary>
    public void Follow(LiveScores live)
    {
        _live = live;
        live.Changed += (_, _) => LiveChanged();
        LiveChanged();
    }

    private void LiveChanged()
    {
        OnPropertyChanged(nameof(LiveCount));
        OnPropertyChanged(nameof(LiveDetail));
        OnPropertyChanged(nameof(ShowsLive));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusDetail));
    }

    /// <summary>How many games are being played now.</summary>
    public int LiveCount => _live?.Games.Values.Count(g => !g.IsFinal) ?? 0;

    /// <summary>Whether the status says that games are on.</summary>
    public bool ShowsLive => LiveCount > 0 && !IsSyncing;

    /// <summary>The one status in the title bar: a running update, then games being played, then the age of the stats.</summary>
    public string StatusText => IsSyncing ? "Updating stats\u2026" : ShowsLive ? $"Live \u00b7 {Games(LiveCount)}" : LastUpdatedText;

    /// <summary>The status in full, for its tooltip: a line for the update, for live scores and for the stats.</summary>
    public string StatusDetail => string.Join("\n", new[]
    {
        IsSyncing ? SyncStatusText.StartsWith("Syncing", StringComparison.Ordinal) ? SyncStatusText : "Getting the latest stats from NBA.com" : null,
        LiveCount > 0 ? $"Live scores from ESPN: {LiveDetail}" : null,
        LastUpdatedText + (!IsSyncing && LastSyncError is not null ? ", with errors" : ""),
    }.OfType<string>());

    /// <summary>"3 games on now, checked 11:37 PM"; empty when nothing is on.</summary>
    public string LiveDetail => LiveCount == 0 ? "" : $"{Games(LiveCount)} on now"
        + (_live?.CheckedAt is { } at ? ", checked " + TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).ToString("t", CultureInfo.CurrentCulture) : "");

    private static string Games(int n) => n == 1 ? "1 game" : $"{n} games";

    /// <summary>Whether the app syncs when it starts. Changes are saved at once.</summary>
    [ObservableProperty]
    public partial bool SyncOnStartup { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusDetail))]
    public partial string? LastSyncError { get; set; }

    /// <summary>Raised on the UI thread whenever sync may have written new data, and once when a run ends.</summary>
    public event EventHandler? SyncDataChanged;

    /// <summary>Raised on the UI thread once per run, after it ends and the status is final.</summary>
    public event EventHandler? SyncCompleted;

    /// <param name="dispatch">Runs an action on the UI thread. Defaults to running inline.</param>
    /// <param name="openDb">Opens a database for one settings read or write. Null means nothing is persisted.</param>
    /// <param name="time">Clock for "last updated". Defaults to the system clock.</param>
    public ShellViewModel(
        Func<IProgress<SyncProgress>, CancellationToken, Task> runSync,
        Action<Action>? dispatch = null,
        Func<PivotDb>? openDb = null,
        TimeProvider? time = null)
    {
        _runSync = runSync;
        _dispatch = dispatch ?? (a => a());
        _openDb = openDb;
        _time = time ?? TimeProvider.System;

        try
        {
            if (_openDb is not null)
            {
                using var db = _openDb();
                SyncOnStartup = db.GetSetting(SyncOnStartupKey) != "false";
                if (DateTimeOffset.TryParse(db.GetSetting(LastUpdatedKey), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var last))
                    LastUpdated = last;
            }
        }
        catch (Exception)
        {
            // Settings are a convenience; defaults apply.
        }

        _loaded = true;
    }

    partial void OnSyncOnStartupChanged(bool value)
    {
        if (_loaded) Save(SyncOnStartupKey, value ? "true" : "false");
    }

    private void Save(string key, string value)
    {
        if (_openDb is null) return;
        try
        {
            using var db = _openDb();
            db.SetSetting(key, value);
        }
        catch (Exception)
        {
            // The value still applies for this session.
        }
    }

    private DateTimeOffset? _lastAttempt; // also after a failed run, so being offline doesn't retry every minute

    /// <summary>Syncs when the last run, finished or failed, is at least <paramref name="minutes"/> old. 0 never syncs.</summary>
    public Task SyncIfDue(int minutes)
    {
        if (minutes <= 0) return Task.CompletedTask;
        var last = _lastAttempt is { } a && !(LastUpdated > a) ? a : LastUpdated;
        return last is { } at && _time.GetUtcNow() - at < TimeSpan.FromMinutes(minutes) ? Task.CompletedTask : StartSyncAsync();
    }

    /// <summary>Runs the sync; never throws into the caller. Does nothing while one runs or when sync is unavailable.</summary>
    public async Task StartSyncAsync()
    {
        if (!CanRefresh) return;
        _lastAttempt = _time.GetUtcNow();
        IsSyncing = true;
        LastSyncError = null;
        var ranToEnd = false;
        try
        {
            await _runSync(new DispatchingProgress(this), CancellationToken.None);
            ranToEnd = true;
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
                if (ranToEnd && LastSyncError is null)
                {
                    var now = _time.GetUtcNow();
                    LastUpdated = now;
                    Save(LastUpdatedKey, now.ToString("O", CultureInfo.InvariantCulture));
                }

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
