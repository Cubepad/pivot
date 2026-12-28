using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Shots;

/// <param name="League">The league's shooting from each zone that season; empty for a game.</param>
/// <param name="Missing">Shots in the box scores that the chart doesn't have, because NBA.com couldn't be reached or hasn't listed them.</param>
public sealed record ShotChart(IReadOnlyList<Shot> Shots, IReadOnlyDictionary<ShotZone, ZoneCount> League, int Missing = 0);

/// <param name="Shots">Every season's together. The league's percentages are weighted by how often the player shot from each zone in each season.</param>
/// <param name="Lacking">Seasons NBA.com couldn't be asked about.</param>
public sealed record CareerShots(ShotChart Shots, IReadOnlyList<string> Lacking);

/// <summary>
/// Shots from NBA.com, fetched when a chart is opened and kept. A chart with fewer shots than the box scores count is asked for
/// again. Never throws except when the caller's own token is cancelled; null when there is nothing to show and nothing could be fetched.
/// </summary>
public sealed class ShotChartService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today, TimeProvider? time = null)
{
    /// <summary>NBA.com has where shots were taken from this season on.</summary>
    public const string FirstSeason = "1996-97";

    private static readonly IReadOnlyDictionary<ShotZone, ZoneCount> NoLeague = new Dictionary<ShotZone, ZoneCount>();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<ShotChart?>>> _inFlight = new();
    private DateTimeOffset _failedAt;

    public static bool Has(string season) => string.CompareOrdinal(season, FirstSeason) >= 0;

    public Task<ShotChart?> GetPlayerAsync(int playerId, string season, string seasonType, CancellationToken ct) => !Has(season) ? Task.FromResult<ShotChart?>(null)
        : Share($"{playerId} {season} {seasonType}", () => SeasonAsync(false, playerId, season, seasonType)).WaitAsync(ct);

    public Task<ShotChart?> GetTeamAsync(int teamId, string season, string seasonType, CancellationToken ct) => !Has(season) ? Task.FromResult<ShotChart?>(null)
        : Share($"team {teamId} {season} {seasonType}", () => SeasonAsync(true, teamId, season, seasonType)).WaitAsync(ct);

    /// <summary>
    /// Several seasons as one chart. NBA.com is asked season by season, so the first time takes a second or two for each.
    /// </summary>
    /// <param name="progress">Told how many seasons are done.</param>
    public async Task<CareerShots?> GetCareerAsync(int playerId, IReadOnlyCollection<string> seasons, string seasonType, IProgress<int>? progress, CancellationToken ct)
    {
        var (charts, lacking) = (new List<ShotChart>(), new List<string>());
        foreach (var season in seasons.Where(Has))
        {
            // Once NBA.com can't be reached, the rest shows what is kept rather than waiting for every season to fail.
            var chart = lacking.Count < 2 ? await GetPlayerAsync(playerId, season, seasonType, ct).ConfigureAwait(false) : Kept(playerId, season, seasonType);
            if (chart is null) lacking.Add(season);
            else charts.Add(chart);
            progress?.Report(charts.Count + lacking.Count);
        }
        return charts.Count == 0 ? null : new CareerShots(Together(charts), lacking);
    }

    private ShotChart? Kept(int playerId, string season, string seasonType)
    {
        using var db = openDb();
        return db.GetPlayerShots(playerId, season, seasonType) is not { } stored ? null
            : new ShotChart(stored.Shots, db.GetZoneAverages(season, seasonType), Math.Max(0, db.CountPlayerShots(playerId, season, seasonType) - stored.Shots.Count));
    }

    internal static ShotChart Together(IReadOnlyList<ShotChart> charts)
    {
        const int scale = 1000; // makes are whole numbers: keeps the league's percentage to a hundredth of a point
        var league = charts.SelectMany(c => c.Shots.GroupBy(s => s.Zone).Select(z => (Zone: z.Key, Tries: z.Count(), Pct: c.League.GetValueOrDefault(z.Key).Pct)))
            .Where(z => z.Pct is not null).GroupBy(z => z.Zone)
            .ToDictionary(g => g.Key, g => new ZoneCount((int)Math.Round(g.Sum(z => z.Tries * z.Pct!.Value * scale)), g.Sum(z => z.Tries) * scale));
        return new ShotChart(charts.SelectMany(c => c.Shots).ToList(), league, charts.Sum(c => c.Missing));
    }

    public Task<ShotChart?> GetGameAsync(string gameId, CancellationToken ct) => Share(gameId, () => GameAsync(gameId)).WaitAsync(ct);

    private async Task<ShotChart?> SeasonAsync(bool team, int id, string season, string seasonType)
    {
        StoredShots? stored;
        IReadOnlyDictionary<ShotZone, ZoneCount> league;
        int expected;
        using (var db = openDb())
        {
            stored = team ? db.GetTeamShots(id, season, seasonType) : db.GetPlayerShots(id, season, seasonType);
            league = db.GetZoneAverages(season, seasonType);
            expected = team ? db.CountTeamShots(id, season, seasonType) : db.CountPlayerShots(id, season, seasonType);
        }
        ShotChart? Kept() => stored is null ? null : new ShotChart(stored.Shots, league, Math.Max(0, expected - stored.Shots.Count));
        // Shots kept before their games were are fetched once more, unless NBA.com has only just been out of reach: a career has many seasons.
        var whole = stored is not null && !Due(stored, expected, season);
        if (whole && (stored!.Shots.All(s => s.Game != 0) || _time.GetUtcNow() - _failedAt < TimeSpan.FromMinutes(1))) return Kept();
        if (await Fetch(team ? 0 : id, team ? id : 0, "", season, seasonType).ConfigureAwait(false) is not { } tables)
        {
            _failedAt = _time.GetUtcNow();
            return Kept();
        }
        var (shots, averages) = tables;
        // An answer with fewer shots than are stored is a hiccup.
        if (shots.Count < (stored?.Shots.Count ?? 0)) return Kept();
        try
        {
            using var db = openDb();
            if (team) db.SaveTeamShots(id, season, seasonType, shots, averages, _time.GetUtcNow());
            else db.SavePlayerShots(id, season, seasonType, shots, averages, _time.GetUtcNow());
        }
        catch (Exception) { /* couldn't keep it; what was fetched is still good */ }
        return new ShotChart(shots, averages.Count > 0 ? averages : league, Math.Max(0, expected - shots.Count));
    }

    private async Task<ShotChart?> GameAsync(string gameId)
    {
        StoredShots? stored;
        Game? game;
        int expected;
        using (var db = openDb())
        {
            var summary = db.GetGame(gameId);
            if (summary is null || !Has(summary.Season)) return null;
            stored = db.GetGameShots(gameId);
            expected = db.CountGameShots(gameId);
            game = new Game(gameId, summary.Season, summary.SeasonType, summary.Date, summary.HomeTeamId, summary.AwayTeamId, summary.HomePts, summary.AwayPts);
        }
        ShotChart? Kept() => stored is null ? null : new ShotChart(stored.Shots, NoLeague, Math.Max(0, expected - stored.Shots.Count));
        if (stored is not null && !Due(stored, expected, game.Season)) return Kept();
        if (await Fetch(0, 0, gameId, game.Season, game.SeasonType).ConfigureAwait(false) is not { } tables) return Kept();
        if (tables.Shots.Count < (stored?.Shots.Count ?? 0)) return Kept();
        if (tables.Shots.Count > 0)
            try { using var db = openDb(); db.SaveGameShots(gameId, tables.Shots, _time.GetUtcNow()); }
            catch (Exception) { /* couldn't keep it; what was fetched is still good */ }
        return new ShotChart(tables.Shots, NoLeague, Math.Max(0, expected - tables.Shots.Count));
    }

    /// <summary>Shots are missing, and it has been long enough to ask again.</summary>
    private bool Due(StoredShots stored, int expected, string season) => stored.Shots.Count < expected
        && _time.GetUtcNow() - stored.FetchedAt > (season == Seasons.Current(today()) ? TimeSpan.FromMinutes(10) : TimeSpan.FromDays(30));

    private async Task<(IReadOnlyList<Shot> Shots, IReadOnlyDictionary<ShotZone, ZoneCount> League)?> Fetch(int playerId, int teamId, string gameId, string season, string seasonType)
    {
        var query = new Dictionary<string, string>();
        // NBA.com refuses a request that leaves any of these out.
        foreach (var name in "AheadBehind ClutchTime ContextFilter DateFrom DateTo EndPeriod EndRange GameSegment Location Outcome PlayerPosition PointDiff Position RangeType RookieYear SeasonSegment StartPeriod StartRange VsConference VsDivision".Split(' '))
            query[name] = "";
        foreach (var name in "LastNGames Month OpponentTeamID Period".Split(' ')) query[name] = "0";
        (query["ContextMeasure"], query["LeagueID"], query["PlayerID"], query["GameID"], query["Season"]) = ("FGA", "00", playerId.ToString(), gameId, season);
        query["TeamID"] = teamId.ToString();
        query["SeasonType"] = seasonType == SeasonTypes.Cup ? "IST" : seasonType;
        try
        {
            var tables = await client.GetAsync("shotchartdetail", query, CancellationToken.None, RequestOptions.OnDemand).ConfigureAwait(false);
            if (tables.FirstOrDefault(t => t.Name == "Shot_Chart_Detail") is not { } shots) return null;
            return (Mappers.FromShots(shots), tables.FirstOrDefault(t => t.Name == "LeagueAverages") is { } averages ? Mappers.FromZoneAverages(averages) : NoLeague);
        }
        catch (Exception) { return null; }
    }

    // The shared request ignores the callers' tokens; each caller just stops waiting.
    private Task<ShotChart?> Share(string key, Func<Task<ShotChart?>> work)
    {
        Lazy<Task<ShotChart?>>? mine = null;
        mine = new Lazy<Task<ShotChart?>>(() => Task.Run(async () =>
        {
            try { return await work().ConfigureAwait(false); }
            catch (Exception) { return null; }
            finally { _inFlight.TryRemove(KeyValuePair.Create(key, mine!)); }
        }));
        return _inFlight.GetOrAdd(key, mine).Value;
    }
}
