using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Live;

namespace Pivot.Core.Injuries;

/// <summary>
/// Keeps ESPN's injury list in the database. Pages ask for it when they are shown, and it is fetched again when it is
/// an hour old. One instance: everyone shares the request. Nothing here throws.
/// </summary>
/// <param name="fetch">Asks ESPN.</param>
/// <param name="enabled">Whether the user lets Pivot ask ESPN; the list isn't shown either when not.</param>
/// <param name="dispatch">Runs <see cref="Changed"/> on the UI thread.</param>
public sealed class InjuryService(Func<CancellationToken, Task<IReadOnlyList<Injury>>> fetch, Func<PivotDb> openDb, Func<bool> enabled, Func<DateOnly> today,
    Action<Action>? dispatch = null, TimeProvider? time = null)
{
    internal const string FetchedKey = "injuries.fetched_at";
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(1);
    /// <summary>An older list says too little about who is hurt now.</summary>
    public static readonly TimeSpan UsefulFor = TimeSpan.FromDays(2);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private Task? _running;
    private DateTimeOffset _notBefore;

    /// <summary>The list has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Everyone listed; empty when the list is too old, or the user doesn't want ESPN asked.</summary>
    public InjuryList Read(PivotDb db) =>
        !enabled() || FetchedAt(db) is not { } at || _time.GetUtcNow() - at > UsefulFor ? InjuryList.Empty : new InjuryList(db.GetInjuries());

    /// <summary>The season the injuries are of: this one.</summary>
    public string Season => Seasons.Current(today());

    public DateOnly Today => today();

    private static DateTimeOffset? FetchedAt(PivotDb db) =>
        DateTimeOffset.TryParse(db.GetSetting(FetchedKey), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;

    /// <summary>Fetches the list if it is an hour old. The task ends when that is done; it never faults.</summary>
    public Task RefreshAsync()
    {
        lock (_lock)
        {
            if (_running is { IsCompleted: false }) return _running;
            if (!enabled() || _time.GetUtcNow() < _notBefore) return Task.CompletedTask;
            return _running = Task.Run(RunAsync);
        }
    }

    private async Task RunAsync()
    {
        try
        {
            var now = _time.GetUtcNow();
            using (var db = openDb())
                if (FetchedAt(db) is { } at && now - at < Fresh && now >= at)
                {
                    _notBefore = at + Fresh;
                    return;
                }
            var listed = await fetch(CancellationToken.None).ConfigureAwait(false);
            bool changed;
            using (var db = openDb())
            {
                var before = Read(db).All.ToHashSet();
                var injuries = Match(listed, db.GetCurrentPlayers(Seasons.StartYear(Season)));
                db.InTransaction(d =>
                {
                    d.ReplaceInjuries(injuries);
                    d.SetSetting(FetchedKey, now.ToString("O", CultureInfo.InvariantCulture));
                    return 0;
                });
                changed = !before.SetEquals(injuries);
            }
            _notBefore = now + Fresh;
            if (changed) (dispatch ?? (a => a()))(() => Changed?.Invoke(this, EventArgs.Empty));
        }
        catch (Exception) { _notBefore = _time.GetUtcNow() + RetryAfter; } // offline, or ESPN has changed its list: what is stored stands until it is too old
    }

    /// <summary>Puts Pivot's players to ESPN's names. Of two with the same name, the one on ESPN's team; id 0 when that doesn't settle it, or for a stranger.</summary>
    internal static IReadOnlyList<Injury> Match(IReadOnlyList<Injury> listed, IReadOnlyList<(int PlayerId, string Name, int TeamId)> players)
    {
        var byName = players.ToLookup(p => EspnSummary.NameKey(p.Name));
        return listed.Select(l =>
        {
            var same = byName[EspnSummary.NameKey(l.Name)].ToList();
            if (same.Count > 1) same = same.Where(p => p.TeamId == l.TeamId).ToList();
            return same is [var one] ? l with { PlayerId = one.PlayerId, Name = one.Name } : l;
        }).DistinctBy(i => (i.TeamId, i.Name)).ToList();
    }
}
