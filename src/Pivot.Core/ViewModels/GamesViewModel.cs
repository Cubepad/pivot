using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.ViewModels;

/// <summary>One game in the day's list. The sparkline comes from the cached flow only; Status is "Final", "Final/OT" or "Not final".</summary>
public record GameListItem(string GameId, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status,
    IReadOnlyList<(double X, double Margin)>? Sparkline);

/// <summary>Browse games by date. Reads SQLite only; previous/next skip days without games.</summary>
public partial class GamesViewModel : ObservableObject
{
    private const int SparklineBuckets = 24;

    private readonly Func<PivotDb> _openDb;
    private bool _suppress;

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

    public GamesViewModel(Func<PivotDb> openDb, Func<DateOnly> today)
    {
        _openDb = openDb;
        var now = today();
        DateOnly? latest;
        using (var db = _openDb()) latest = db.LatestGameDateOnOrBefore(now);
        _suppress = true;
        try { Date = latest ?? now; }
        finally { _suppress = false; }
        Reload();
    }

    public void GoTo(DateOnly date) => Date = date;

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
        var items = db.GetGamesOn(date).Select(g => Item(db, g)).ToList();
        var hasPrevious = db.AdjacentGameDate(date, -1) != null;
        var hasNext = db.AdjacentGameDate(date, 1) != null;
        Games = items;
        HasPrevious = hasPrevious;
        HasNext = hasNext;
        Message = items.Count > 0 ? null : hasPrevious || hasNext ? "No games on this day" : "No games synced yet";
    }

    private static GameListItem Item(PivotDb db, GameSummary g)
    {
        var flow = GameFlowJson.Deserialize(db.GetFlowJson(g.GameId));
        var final = g.HomePts != null && g.AwayPts != null;
        var status = !final ? "Not final" : flow is { Periods: > 4 } ? "Final/OT" : "Final";
        return new GameListItem(g.GameId, g.AwayAbbr, g.AwayPts, g.HomeAbbr, g.HomePts, status,
            flow == null ? null : GameAnalysis.Sparkline(flow, SparklineBuckets));
    }
}
