using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Live;

namespace Pivot.Core.ViewModels;

/// <summary>
/// One game in the day's list. The sparkline comes from the cached flow only. Status is "Final" or "Final/OT" for a
/// played game; for one without a score it is "Live", "Final" (score not synced yet), the local tip-off time,
/// "Scheduled" or "Not final" (see <see cref="GameStatusText.Unplayed"/>). Played is false until both scores are synced.
/// The team ids and season pick the sparkline's team colours. The names are the teams' names ("Raptors"), empty when
/// unknown. <paramref name="FlowUnavailable"/> means NBA.com has no play-by-play for it; <paramref name="HighlightTeamId"/>
/// is the favourite team to outline the card for (0 for none). <paramref name="Label"/> and
/// <paramref name="LabelDetail"/> are the game's <see cref="GameLabel"/>, empty for an ordinary game.
/// <paramref name="Arena"/> is where it is played ("TD Garden, Boston"), empty when unknown. <paramref name="Best"/> is a played game's highest performance score.
/// <paramref name="Live"/> is the scoreboard's word on a game without a result yet; the Shown members and
/// <see cref="Winner"/> take it into account, AwayPts, HomePts and Played never do.
/// </summary>
public record GameListItem(string GameId, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status,
    IReadOnlyList<SparkPoint>? Sparkline, int AwayTeamId, int HomeTeamId, string Season, bool Played = true,
    string AwayName = "", string HomeName = "", bool FlowUnavailable = false, int HighlightTeamId = 0, DateOnly Date = default,
    string Label = "", string LabelDetail = "", string Arena = "", TopScore? Best = null, LiveGame? Live = null)
{
    /// <summary>The score to show: the result, else the live one; null before tip-off.</summary>
    public int? ShownAwayPts => Played ? AwayPts : Live?.AwayPts;
    public int? ShownHomePts => Played ? HomePts : Live?.HomePts;

    /// <summary>The status to show: a live game's quarter and clock instead of its stored status.</summary>
    public string ShownStatus => !Played && Live is { } live ? live.Text : Status;

    /// <summary>Being played right now, with a score to show.</summary>
    public bool IsUnderWay => !Played && Live is { IsFinal: false };

    /// <summary>The side with more points; null unless the game is over and not level.</summary>
    public GameSide? Winner => !(Played || Live is { IsFinal: true }) || ShownAwayPts is not { } a || ShownHomePts is not { } h || a == h ? null
        : a > h ? GameSide.Away : GameSide.Home;
}

/// <summary>A day of the week strip: how many games it has, and whether it is today or the day shown.</summary>
public record WeekDay(DateOnly Date, int Games, bool IsToday, bool IsShown);

/// <summary>Browse games by date. Reads SQLite only, from <see cref="Load"/> on; previous/next skip days without games.</summary>
public partial class GamesViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private readonly GameDetailsService? _details;
    private readonly Action<Action> _dispatch;
    private readonly TimeProvider _time;
    private readonly LiveScores? _live;
    private CancellationTokenSource _cts = new();
    private readonly object _gate = new();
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

    /// <summary>Monday to Sunday of the week the shown day is in; empty until something is synced.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WeekDay> Week { get; set; } = [];

    [ObservableProperty]
    public partial bool HasPreviousWeek { get; set; }

    [ObservableProperty]
    public partial bool HasNextWeek { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <param name="zone">For tip-off times; the machine's zone by default.</param>
    /// <param name="culture">For tip-off times; the current culture by default.</param>
    /// <param name="details">Fetches flows on demand for <see cref="RequestFlow"/>; without it that always returns false.</param>
    /// <param name="dispatch">Runs a state change on the UI thread; runs it in place by default.</param>
    /// <param name="live">The scores of the games being played; without it they show their stored status only.</param>
    public GamesViewModel(Func<PivotDb> openDb, Func<DateOnly> today, TimeZoneInfo? zone = null, CultureInfo? culture = null,
        GameDetailsService? details = null, Action<Action>? dispatch = null, TimeProvider? time = null, LiveScores? live = null)
    {
        _live = live;
        _details = details;
        _dispatch = dispatch ?? (a => a());
        _time = time ?? TimeProvider.System;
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

    public void PreviousWeek() => StepWeek(-1);

    public void NextWeek() => StepWeek(1);

    /// <summary>The same weekday a week away or, when it has no games, the nearest day of that week that does; a week
    /// without any (the summer) is skipped.</summary>
    private void StepWeek(int direction)
    {
        var target = Date.AddDays(7 * direction);
        var monday = Monday(target);
        DateOnly? day;
        using (var db = _openDb())
        {
            var counts = db.CountGamesByDay(monday, monday.AddDays(6));
            day = counts.Count > 0
                ? counts.Keys.OrderBy(d => Math.Abs(d.DayNumber - target.DayNumber)).ThenBy(d => d).First()
                : db.AdjacentGameDate(direction < 0 ? monday : monday.AddDays(6), direction);
        }
        if (day is { } date) GoTo(date);
    }

    private static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    partial void OnDateChanged(DateOnly value)
    {
        if (!_suppress) Reload();
    }

    /// <summary>
    /// Fetches the flow of a played game that has none yet (for the hover preview). True when the game now has one.
    /// False without a fetch for an unknown, unplayed or flow-less-by-NBA game; a day change drops a pending result.
    /// </summary>
    public async Task<bool> RequestFlow(string gameId)
    {
        if (_details == null) return false;
        var item = Games.FirstOrDefault(g => g.GameId == gameId);
        if (item == null || !GameRows.CanPreview(item)) return false;
        if (item.Sparkline != null) return true;
        CancellationToken ct;
        lock (_gate) ct = _cts.Token;
        try
        {
            var details = await _details.GetAsync(gameId, ct);
            if (ct.IsCancellationRequested) return false;
            _dispatch(() =>
            {
                if (ct.IsCancellationRequested) return;
                Games = Games.Select(g => g.GameId == gameId ? GameRows.WithDetails(g, details) : g).ToList();
            });
            return details.Flow != null;
        }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>Puts the current live scores on the day's cards; the page calls this when they change.</summary>
    public void ShowLive()
    {
        if (_live is null) return;
        var next = GameRows.WithLive(Games, _live.Games);
        if (!ReferenceEquals(next, Games)) Games = next;
    }

    private void Reload()
    {
        lock (_gate)
        {
            _cts.Cancel();
            _cts = new CancellationTokenSource();
        }
        var date = Date;
        using var db = _openDb();
        var nowUtc = _time.GetUtcNow();
        var items = db.GetGamesOn(date).Select(g => GameRows.Build(db, g, _zone, _culture, nowUtc)).ToList();
        var hasPrevious = db.AdjacentGameDate(date, -1) != null;
        var hasNext = db.AdjacentGameDate(date, 1) != null;
        var monday = Monday(date);
        var counts = db.CountGamesByDay(monday, monday.AddDays(6));
        var today = _today();
        var synced = items.Count > 0 || hasPrevious || hasNext;
        var hasPreviousWeek = db.AdjacentGameDate(monday, -1) != null;
        var hasNextWeek = db.AdjacentGameDate(monday.AddDays(6), 1) != null;
        Week = !synced ? [] : Enumerable.Range(0, 7).Select(i => monday.AddDays(i))
            .Select(d => new WeekDay(d, counts.GetValueOrDefault(d), d == today, d == date)).ToList();
        HasPreviousWeek = hasPreviousWeek;
        HasNextWeek = hasNextWeek;
        Games = _live is null ? items : GameRows.WithLive(items, _live.Games);
        HasPrevious = hasPrevious;
        HasNext = hasNext;
        Message = items.Count > 0 ? null : hasPrevious || hasNext ? "No games on this day" : "No games synced yet";
    }
}
