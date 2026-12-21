using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.ViewModels;

/// <summary>
/// One game in the day's list. The sparkline comes from the cached flow only. Status is "Final" or "Final/OT" for a
/// played game; for one without a score it is "Live", "Final" (score not synced yet), the local tip-off time,
/// "Scheduled" or "Not final" (see <see cref="GameStatusText.Unplayed"/>). Played is false until both scores are synced.
/// The team ids and season pick the sparkline's team colours.
/// </summary>
public record GameListItem(string GameId, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status,
    IReadOnlyList<SparkPoint>? Sparkline, int AwayTeamId, int HomeTeamId, string Season, bool Played = true);

/// <summary>Browse games by date. Reads SQLite only, from <see cref="Load"/> on; previous/next skip days without games.</summary>
public partial class GamesViewModel : ObservableObject
{
    private const int SparklineBuckets = 24;

    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private bool _suppress;
    // True until the user moves to a day themselves: Refresh then follows the default day (e.g. to today once the
    // first schedule sync brings today's games).
    private bool _onDefaultDay = true;

    [ObservableProperty]
    public partial DateOnly Date { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> Games { get; set; } = [];

    [ObservableProperty]
    public partial bool HasPrevious { get; set; }

    [ObservableProperty]
    public partial bool HasNext { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <param name="zone">For tip-off times; the machine's zone by default.</param>
    /// <param name="culture">For tip-off times; the current culture by default.</param>
    public GamesViewModel(Func<PivotDb> openDb, Func<DateOnly> today, TimeZoneInfo? zone = null, CultureInfo? culture = null)
    {
        _openDb = openDb;
        _today = today;
        _zone = zone ?? TimeZoneInfo.Local;
        _culture = culture ?? CultureInfo.CurrentCulture;
        // No database here: the page builds this inside Frame.Navigate, where a throw would crash navigation.
        _suppress = true;
        try { Date = today(); }
        finally { _suppress = false; }
    }

    /// <summary>First read: moves to the default day (the latest game day on or before today) and lists it. Throws on a
    /// database failure, for the page to show.</summary>
    public void Load()
    {
        SetDefaultDate();
        Reload();
    }

    /// <summary>
    /// Re-reads the current day, e.g. after a sync. While the user hasn't moved off the default day, it recomputes the
    /// default day (the latest game day on or before today), so a sync that brings today's schedule moves the page to
    /// today. A day the user went to is kept, except that when nothing had been synced yet (no games anywhere) and the
    /// day is still empty it moves to the default day, so a first sync takes the empty page to real games.
    /// </summary>
    public void Refresh()
    {
        if (_onDefaultDay)
        {
            SetDefaultDate();
            Reload();
            return;
        }
        var wasUnsynced = Games.Count == 0 && !HasPrevious && !HasNext;
        Reload();
        if (!wasUnsynced || Games.Count > 0) return;
        SetDefaultDate();
        Reload();
    }

    private void SetDefaultDate()
    {
        var now = _today();
        DateOnly? latest;
        using (var db = _openDb()) latest = db.LatestGameDateOnOrBefore(now);
        _suppress = true;
        try { Date = latest ?? now; }
        finally { _suppress = false; }
        _onDefaultDay = true;
    }

    /// <summary>Shows a day the user chose; later refreshes keep it.</summary>
    public void GoTo(DateOnly date)
    {
        _onDefaultDay = false;
        Date = date;
    }

    public void Previous()
    {
        DateOnly? d;
        using (var db = _openDb()) d = db.AdjacentGameDate(Date, -1);
        if (d is { } date) GoTo(date);
    }

    public void Next()
    {
        DateOnly? d;
        using (var db = _openDb()) d = db.AdjacentGameDate(Date, 1);
        if (d is { } date) GoTo(date);
    }

    partial void OnDateChanged(DateOnly value)
    {
        if (!_suppress) Reload();
    }

    private void Reload()
    {
        var date = Date;
        using var db = _openDb();
        var items = db.GetGamesOn(date).Select(g => Item(db, g, _zone, _culture)).ToList();
        var hasPrevious = db.AdjacentGameDate(date, -1) != null;
        var hasNext = db.AdjacentGameDate(date, 1) != null;
        Games = items;
        HasPrevious = hasPrevious;
        HasNext = hasNext;
        Message = items.Count > 0 ? null : hasPrevious || hasNext ? "No games on this day" : "No games synced yet";
    }

    private static GameListItem Item(PivotDb db, GameSummary g, TimeZoneInfo zone, CultureInfo culture)
    {
        var played = GameStatusText.Played(g);
        var flow = played ? GameFlowJson.Deserialize(db.GetFlowJson(g.GameId)) : null;
        var status = !played ? GameStatusText.Unplayed(g, zone, culture) : flow is { Periods: > 4 } ? "Final/OT" : "Final";
        return new GameListItem(g.GameId, g.AwayAbbr, g.AwayPts, g.HomeAbbr, g.HomePts, status,
            flow == null ? null : GameAnalysis.Sparkline(flow, SparklineBuckets), g.AwayTeamId, g.HomeTeamId, g.Season, played);
    }
}
