using System.Collections.Concurrent;
using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.SeasonFeeds;

/// <summary>
/// Fetches <see cref="SeasonFeed"/>s from NBA.com when somebody first looks at them, and keeps them: a past season for good, this
/// one until there are new results. One request each. Never throws except when the caller's own token is cancelled.
/// </summary>
public sealed class SeasonFeedService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    /// <summary>NBA.com counts a night's games within the hour, so the first answer after them may still lack some.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(SeasonFeed, string, string, int), Lazy<Task<bool>>> _inFlight = new();

    /// <summary>Whether NBA.com has the feed for the season.</summary>
    public static bool Has(SeasonFeed feed, string season) => Seasons.StartYear(season) >= (feed is SeasonFeed.Lineups or SeasonFeed.OnOff ? 2007 : Seasons.PlayByPlayStartYear);

    /// <summary>Whether the feed is of one team rather than the league.</summary>
    public static bool IsTeams(SeasonFeed feed) => feed is SeasonFeed.Lineups or SeasonFeed.OnOff;

    /// <summary>Sees to it that the feed is stored and up to date. True when there is something to read, even if it couldn't be renewed.</summary>
    /// <param name="teamId">For a team's feed; the league's take none.</param>
    public Task<bool> EnsureAsync(SeasonFeed feed, string season, string seasonType, int teamId = 0, CancellationToken ct = default)
    {
        if (season.Length == 0 || !Has(feed, season) || IsTeams(feed) != teamId > 0 || seasonType is not (SeasonTypes.Regular or SeasonTypes.Playoffs)) return Task.FromResult(false);
        var key = (feed, season, seasonType, teamId);
        Lazy<Task<bool>>? mine = null;
        // The shared request ignores the callers' tokens; each caller just stops waiting.
        mine = new Lazy<Task<bool>>(() => Task.Run(async () =>
        {
            try { return await RunAsync(feed, season, seasonType, teamId).ConfigureAwait(false); }
            catch (Exception) { return false; }
            finally { _inFlight.TryRemove(KeyValuePair.Create(key, mine!)); }
        }));
        return _inFlight.GetOrAdd(key, mine).Value.WaitAsync(ct);
    }

    /// <summary>Those of the seasons whose league feed isn't stored yet, or has new results to come.</summary>
    public IReadOnlyList<string> Lacking(PivotDb db, SeasonFeed feed, IEnumerable<string> seasons, string seasonType) =>
        seasons.Where(s => Has(feed, s) && db.CountFinishedGames(s, seasonType) is > 0 and var finished && !IsCurrent(db.GetFeedState(feed, s, seasonType), s, finished)).ToList();

    /// <summary>Whether what is stored will do. A season's last answers come once nothing about it changes any more.</summary>
    private bool IsCurrent((DateTimeOffset FetchedAt, int Games)? state, string season, int finished)
    {
        var now = _time.GetUtcNow();
        return state is { } l && (l.Games == finished || now - l.FetchedAt < Fresh) && (now < Seasons.FinalAfter(season) || l.FetchedAt >= Seasons.FinalAfter(season));
    }

    private async Task<bool> RunAsync(SeasonFeed feed, string season, string seasonType, int teamId)
    {
        int finished;
        bool stored;
        var now = _time.GetUtcNow();
        using (var db = openDb())
        {
            finished = db.CountFinishedGames(season, seasonType, teamId);
            var last = db.GetFeedState(feed, season, seasonType, teamId);
            stored = last is not null;
            if (finished == 0) return false; // no such games, or none yet
            if (IsCurrent(last, season, finished)) return true;
        }
        try
        {
            var tables = await client.GetAsync(Endpoint(feed), Parameters(feed, season, seasonType, teamId), CancellationToken.None, RequestOptions.OnDemand).ConfigureAwait(false);
            using var db = openDb();
            var rows = db.InTransaction(d =>
            {
                var n = feed switch
                {
                    SeasonFeed.Ratings => d.ReplaceRatings(season, seasonType, SeasonFeedMapper.Ratings(Table(tables, "LeagueDashPlayerStats"))),
                    SeasonFeed.Clutch => d.ReplaceClutch(season, seasonType, SeasonFeedMapper.Clutch(Table(tables, "LeagueDashPlayerClutch"))),
                    SeasonFeed.Lineups => d.ReplaceLineups(season, seasonType, teamId, SeasonFeedMapper.Lineups(Table(tables, "Lineups"))),
                    _ => d.ReplaceOnOff(season, seasonType, teamId, SeasonFeedMapper.OnOff(Table(tables, "PlayersOnCourtTeamPlayerOnOffSummary"), Table(tables, "PlayersOffCourtTeamPlayerOnOffSummary"))),
                };
                if (n > 0) d.SetFeedState(feed, season, seasonType, teamId, now, finished);
                return n;
            });
            return rows > 0 || stored;
        }
        catch (Exception) { return stored; } // offline: what is stored still counts
    }

    private static StatsTable Table(IReadOnlyList<StatsTable> tables, string name) =>
        tables.FirstOrDefault(t => t.Name == name) ?? throw new NbaApiException($"NBA.com's answer has no {name}");

    private static string Endpoint(SeasonFeed feed) => feed switch
    {
        SeasonFeed.Ratings => "leaguedashplayerstats", SeasonFeed.Clutch => "leaguedashplayerclutch", SeasonFeed.Lineups => "leaguedashlineups", _ => "teamplayeronoffsummary",
    };

    private static Dictionary<string, string> Parameters(SeasonFeed feed, string season, string seasonType, int teamId)
    {
        var query = new Dictionary<string, string>();
        // NBA.com refuses a request that leaves any of these out.
        var empty = "DateFrom DateTo GameSegment Location Outcome SeasonSegment VsConference VsDivision";
        if (feed != SeasonFeed.OnOff) empty += " Conference Division GameScope ShotClockRange PlayerExperience PlayerPosition StarterBench College Country DraftPick DraftYear Height Weight";
        foreach (var name in empty.Split(' ')) query[name] = "";
        foreach (var name in "LastNGames Month OpponentTeamID Period".Split(' ')) query[name] = "0";
        foreach (var name in "PaceAdjust PlusMinus Rank".Split(' ')) query[name] = "N";
        (query["LeagueID"], query["PerMode"], query["Season"], query["SeasonType"]) = ("00", "Totals", season, seasonType);
        (query["TeamID"], query["MeasureType"]) = (teamId.ToString(CultureInfo.InvariantCulture), feed is SeasonFeed.Ratings or SeasonFeed.Lineups ? "Advanced" : "Base");
        if (feed != SeasonFeed.OnOff) (query["PORound"], query["TwoWay"]) = ("0", "0");
        if (feed == SeasonFeed.Lineups) query["GroupQuantity"] = "5";
        if (feed == SeasonFeed.Clutch) (query["AheadBehind"], query["ClutchTime"], query["PointDiff"]) = ("Ahead or Behind", "Last 5 Minutes", "5");
        return query;
    }
}
