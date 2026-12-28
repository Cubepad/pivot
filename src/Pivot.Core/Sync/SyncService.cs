using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Players;

namespace Pivot.Core.Sync;

/// <summary>Fills the local database from NBA.com, newest season first. Throws only on cancellation.</summary>
public sealed class SyncService
{
    private static readonly string[] LogTypes = [SeasonTypes.Regular, SeasonTypes.Playoffs];
    // sync_state season type for a season's standings, fetched after its Regular Season logs.
    private const string StandingsType = "Standings";
    // sync_state season type for a season's league schedule: the current season's games, or a past season's labels and arenas.
    private const string ScheduleType = "Schedule";
    // leaguegamelog's season type for the NBA Cup. It lists the regular season Cup games too, not just the final.
    private const string CupLogType = "IST";
    private const string CupFinalPrefix = "006";
    // sync_state season type for a season's official totals, regular season and playoffs, which fill gaps in the old logs.
    private const string TotalsType = "Totals";
    // sync_state season type for a season's exact minutes, which the logs round.
    private const string MinutesType = "Minutes";
    // The exact minutes of a game can come after its box score, so the days before the last look are looked at again.
    private const int LateDays = 3;
    // sync_state season type for the players' positions: one request for every player there has been, at most daily.
    private const string PositionsType = "Positions";
    private static readonly TimeSpan PositionsAge = TimeSpan.FromDays(1);
    private const int MaxTransportFailures = 3;
    private const string Unreachable = "NBA.com unreachable — will retry next launch";

    private readonly INbaStatsClient _client;
    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly Func<CancellationToken, Task<IReadOnlyDictionary<string, string>>>? _espnPositions;

    /// <param name="espnPositions">The current players' positions from ESPN; null to go without.</param>
    public SyncService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today, TimeProvider? time = null,
        Action<string>? log = null, Func<CancellationToken, Task<IReadOnlyDictionary<string, string>>>? espnPositions = null)
    {
        _espnPositions = espnPositions;
        _log = log ?? (m => System.Diagnostics.Debug.WriteLine(m));
        _client = client;
        _openDb = openDb;
        _today = today;
        _time = time ?? TimeProvider.System;
    }

    public async Task RunAsync(IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        var done = 0;
        var total = 0;
        try
        {
            var today = _today();
            var current = Seasons.Current(today);
            var seasons = Seasons.All(today);
            total = seasons.Count * LogTypes.Length;

            using var db = _openDb();
            var streak = new Streak();

            progress?.Report(new SyncProgress("players", "", 0, total, null));
            await SyncPlayersAsync(db, streak, progress, total, ct);

            // Before the logs, so the current season's log has the last word on games finished today.
            try
            {
                await SyncScheduleAsync(db, streak, current, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (Fail(current, ScheduleType, ex)) return;
            }

            foreach (var season in seasons)
            {
                foreach (var type in LogTypes)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (!IsFinal(db.GetSyncState(season, type), current))
                        {
                            progress?.Report(new SyncProgress(season, type, done, total, null));
                            await SyncLogsAsync(db, streak, season, type, ct);
                        }
                        done++;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        done++;
                        if (Fail(season, type, ex)) return;
                    }

                    if (type != "Regular Season") continue;
                    try
                    {
                        if (!IsFinal(db.GetSyncState(season, StandingsType), current))
                            await SyncStandingsAsync(db, streak, season, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (Fail(season, StandingsType, ex)) return;
                    }
                }

                DateOnly? newMinutes = null;
                // After the season's logs, so the games to label are stored. Uncounted units, like standings.
                foreach (var (type, sync) in new (string, Func<Task>)[]
                {
                    (TotalsType, () => SyncTotalsAsync(db, streak, season, ct)),
                    (ScheduleType, () => SyncScheduleDetailsAsync(db, streak, season, ct)),
                    (SeasonTypes.Cup, () => SyncCupFinalAsync(db, streak, season, ct)),
                    (MinutesType, () => SyncMinutesAsync(db, streak, season, season == current ? newMinutes : null, ct)),
                })
                {
                    ct.ThrowIfCancellationRequested();
                    if (type == SeasonTypes.Cup && !Seasons.HasCup(season)) continue;
                    if (type == TotalsType && !SeasonGaps.Has(season)) continue;
                    if (type is ScheduleType or MinutesType && !Seasons.HasPlayByPlay(season)) continue; // old games have no labels, or whole minutes only
                    if (type == MinutesType && season == current)
                        newMinutes = db.FirstGameWithoutExactMinutes(season, db.GetSyncState(season, type)?.CompletedAt is { } at
                            ? DateOnly.FromDateTime(at.UtcDateTime).AddDays(-LateDays) : DateOnly.MinValue);
                    var due = season != current ? !IsFinal(db.GetSyncState(season, type), current)
                        : type == MinutesType ? newMinutes is not null
                        : type == SeasonTypes.Cup && db.HasUnscoredCupFinal(season, today);
                    if (!due) continue;
                    try
                    {
                        await sync();
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (Fail(season, type, ex)) return;
                    }
                }
            }

            progress?.Report(new SyncProgress("", "", total, total, null));

            // Records and reports a failed unit. True when NBA.com looks unreachable and the run should stop.
            bool Fail(string season, string type, Exception ex)
            {
                var message = Describe(ex);
                RecordFailure(db, season, type, message);
                progress?.Report(new SyncProgress(season, type, done, total, message));
                if (!GiveUp(streak, ex)) return false;
                progress?.Report(new SyncProgress("", "", done, total, Unreachable));
                return true;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Database could not be opened, or something outside a single pair failed.
            try { progress?.Report(new SyncProgress("", "", done, total, Describe(ex))); } catch { }
        }
    }

    private async Task SyncPlayersAsync(PivotDb db, Streak streak, IProgress<SyncProgress>? progress, int total, CancellationToken ct)
    {
        try
        {
            var tables = await FetchAsync(streak, "commonallplayers", new Dictionary<string, string>
            {
                ["IsOnlyCurrentSeason"] = "0",
                ["LeagueID"] = "00",
                ["Season"] = Seasons.Current(_today()),
            }, ct);
            var table = Pick(tables, "CommonAllPlayers");
            var players = table == null ? [] : Mappers.FromCommonAllPlayers(table);
            db.InTransaction(d => { d.UpsertPlayers(players); return 0; });
            await SyncPositionsAsync(db, streak, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            progress?.Report(new SyncProgress("players", "", 0, total, Describe(ex)));
            GiveUp(streak, ex); // the first unit can't reach the limit alone; it only starts the count
        }
    }

    // After the players, so the rows to fill in are stored.
    private async Task SyncPositionsAsync(PivotDb db, Streak streak, CancellationToken ct)
    {
        var season = Seasons.Current(_today());
        var now = _time.GetUtcNow();
        if (db.GetSyncState(season, PositionsType)?.CompletedAt is { } at && now - at < PositionsAge) return;
        var tables = await FetchAsync(streak, "playerindex", new Dictionary<string, string>
        {
            ["Historical"] = "1",
            ["LeagueID"] = "00",
            ["Season"] = season,
            ["TeamID"] = "0",
        }, ct);
        var positions = Pick(tables, "PlayerIndex") is { } table ? Mappers.FromPlayerIndex(table) : [];
        if (positions.Count == 0) return;
        IReadOnlyDictionary<string, string> espn = new Dictionary<string, string>();
        try
        {
            if (_espnPositions is not null) espn = await _espnPositions(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { _log("ESPN's positions couldn't be fetched: " + ex.Message); } // tomorrow, then: the careers settle most of them
        db.InTransaction(d => { d.SetPlayerPositions(positions); return 0; });
        var main = MainPositions.Changes(db, espn, Seasons.StartYear(season));
        db.InTransaction(d =>
        {
            d.SetMainPositions(main);
            d.SetSyncState(new SeasonSyncState(season, PositionsType, now, null));
            return 0;
        });
    }

    private async Task SyncLogsAsync(PivotDb db, Streak streak, string season, string type, CancellationToken ct)
    {
        var teamTables = await FetchAsync(streak, "leaguegamelog", LogParams(season, type, "T"), ct);
        var playerTables = await FetchAsync(streak, "leaguegamelog", LogParams(season, type, "P"), ct);

        var teamLog = Pick(teamTables, "LeagueGameLog");
        var playerLog = Pick(playerTables, "LeagueGameLog");

        IReadOnlyList<Game> games = [];
        IReadOnlyList<TeamGameLine> teamLines = [];
        IReadOnlyList<TeamSeason> teams = [];
        if (teamLog != null)
            (games, teamLines, teams) = Mappers.FromTeamGameLog(teamLog, season, type, await HomeTeamsAsync(db, streak, season, teamLog, ct));
        var playerLines = playerLog == null ? [] : Mappers.FromPlayerGameLog(playerLog, season);

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            d.UpsertTeamSeasons(teams);
            d.UpsertGames(games);
            d.UpsertTeamGameLines(teamLines);
            d.UpsertPlayerGameLines(playerLines);
            d.SetSyncState(new SeasonSyncState(season, type, now, null));
            return 0;
        });
    }

    // The home teams of the log's neutral-court games: from the stored games, else from the season's schedule.
    private async Task<IReadOnlyDictionary<string, int>> HomeTeamsAsync(PivotDb db, Streak streak, string season, StatsTable log, CancellationToken ct)
    {
        var homes = new Dictionary<string, int>();
        var unknown = new HashSet<string>();
        foreach (var id in Mappers.NeutralGames(log))
        {
            if (db.GetGame(id) is { } stored) homes[id] = stored.HomeTeamId;
            else unknown.Add(id);
        }
        if (unknown.Count == 0) return homes;
        foreach (var g in Mappers.FromSchedule(await FetchScheduleAsync(streak, season, ct), season))
            if (unknown.Contains(g.GameId)) homes[g.GameId] = g.HomeTeamId;
        return homes;
    }

    private async Task<System.Text.Json.JsonElement> FetchScheduleAsync(Streak streak, string season, CancellationToken ct)
    {
        var json = await _client.GetJsonAsync("scheduleleaguev2", new Dictionary<string, string>
        {
            ["LeagueID"] = "00",
            ["Season"] = season,
        }, ct);
        streak.TransportFailures = 0;
        return json;
    }

    // A past season's schedule, for its game labels and arenas only: its games and scores come from the logs.
    private async Task SyncScheduleDetailsAsync(PivotDb db, Streak streak, string season, CancellationToken ct)
    {
        var json = await FetchScheduleAsync(streak, season, ct);
        var games = Mappers.FromSchedule(json, season);

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            d.SetScheduleDetails(games);
            d.SetSyncState(new SeasonSyncState(season, ScheduleType, now, null));
            return 0;
        });
    }

    // Old game logs lack stats that the season's official totals have.
    private async Task SyncTotalsAsync(PivotDb db, Streak streak, string season, CancellationToken ct)
    {
        var totals = new List<(string Type, IReadOnlyList<OfficialTotals> Players)>();
        foreach (var type in LogTypes)
        {
            var tables = await FetchAsync(streak, "leagueleaders", new Dictionary<string, string>
            {
                ["ActiveFlag"] = "",
                ["LeagueID"] = "00",
                ["PerMode"] = "Totals",
                ["Scope"] = "S",
                ["Season"] = season,
                ["SeasonType"] = type,
                ["StatCategory"] = "PTS",
            }, ct);
            totals.Add((type, Pick(tables, "LeagueLeaders") is { } table ? Mappers.FromLeagueLeaders(table) : []));
        }

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            foreach (var (type, players) in totals) d.ReplaceSeasonGaps(season, type, players);
            d.SetSyncState(new SeasonSyncState(season, TotalsType, now, null));
            return 0;
        });
    }

    // The Cup final's score and box score. The other games in the Cup log are regular season games already stored.
    private async Task SyncCupFinalAsync(PivotDb db, Streak streak, string season, CancellationToken ct)
    {
        var teamTables = await FetchAsync(streak, "leaguegamelog", LogParams(season, CupLogType, "T"), ct);
        var playerTables = await FetchAsync(streak, "leaguegamelog", LogParams(season, CupLogType, "P"), ct);

        IReadOnlyList<Game> games = [];
        IReadOnlyList<TeamGameLine> teamLines = [];
        if (Pick(teamTables, "LeagueGameLog") is { } teamLog)
            (games, teamLines, _) = Mappers.FromTeamGameLog(teamLog, season, SeasonTypes.Cup, await HomeTeamsAsync(db, streak, season, teamLog, ct));
        var playerLines = Pick(playerTables, "LeagueGameLog") is { } playerLog ? Mappers.FromPlayerGameLog(playerLog, season) : [];

        static bool IsFinalGame(string id) => id.StartsWith(CupFinalPrefix, StringComparison.Ordinal);
        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            d.UpsertGames(games.Where(g => IsFinalGame(g.GameId)));
            d.UpsertTeamGameLines(teamLines.Where(l => IsFinalGame(l.GameId)));
            d.UpsertPlayerGameLines(playerLines.Where(l => IsFinalGame(l.GameId)));
            d.SetSyncState(new SeasonSyncState(season, SeasonTypes.Cup, now, null));
            return 0;
        });
    }

    // How long everyone played to the second, for the performance score: one answer has every kind of game in the season.
    private async Task SyncMinutesAsync(PivotDb db, Streak streak, string season, DateOnly? from, CancellationToken ct)
    {
        var tables = await FetchAsync(streak, "playergamelogs", new Dictionary<string, string>
        {
            ["DateFrom"] = from?.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture) ?? "",
            ["DateTo"] = "", ["GameSegment"] = "", ["LastNGames"] = "0", ["LeagueID"] = "00", ["Location"] = "", ["MeasureType"] = "Base", ["Month"] = "0",
            ["OpponentTeamID"] = "0", ["Outcome"] = "", ["PORound"] = "0", ["PaceAdjust"] = "N", ["PerMode"] = "Totals", ["Period"] = "0", ["PlusMinus"] = "N",
            ["Rank"] = "N", ["Season"] = season, ["SeasonSegment"] = "", ["SeasonType"] = "", ["ShotClockRange"] = "", ["VsConference"] = "", ["VsDivision"] = "",
        }, ct);
        var lines = Pick(tables, "PlayerGameLogs") is { } table ? Mappers.FromPlayerGameLogs(table, season) : [];
        if (lines.Count == 0) return; // not out yet, or an answer gone wrong: asked again next time

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            d.SetExactMinutes(season, lines.Where(l => l.Min > 0).Select(l => (l.GameId, l.PlayerId, (int)Math.Round(l.Min!.Value * 60))));
            d.SetSyncState(new SeasonSyncState(season, MinutesType, now, null));
            return 0;
        });
    }

    // The schedule is its own uncounted unit, like standings: it adds unplayed games and never touches scores.
    private async Task SyncScheduleAsync(PivotDb db, Streak streak, string season, CancellationToken ct)
    {
        var json = await FetchScheduleAsync(streak, season, ct);
        var games = Mappers.FromSchedule(json, season);
        var teams = Mappers.ScheduleTeams(json, season);

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            var known = d.CountScheduledGames(season);
            d.UpsertSchedule(games);
            // Only after a fetch that looks complete: an empty, odd or truncated response (fewer than half the games we hold
            // from the schedule) must never wipe the season's rows.
            if (games.Count > 0 && games.Count * 2 >= known)
                d.DeleteStaleSchedule(season, games.Select(g => g.GameId).ToHashSet());
            else if (games.Count > 0)
                _log($"Schedule {season}: fetch listed {games.Count} games against {known} stored; stale-row clean-up skipped");
            d.InsertMissingTeamSeasons(teams);
            d.SetSyncState(new SeasonSyncState(season, ScheduleType, now, null));
            return 0;
        });
    }

    // Standings are their own unit so a standings failure never rolls back a season's game logs.
    private async Task SyncStandingsAsync(PivotDb db, Streak streak, string season, CancellationToken ct)
    {
        var tables = await FetchAsync(streak, "leaguestandingsv3", new Dictionary<string, string>
        {
            ["LeagueID"] = "00",
            ["Season"] = season,
            ["SeasonType"] = "Regular Season",
        }, ct);
        var table = Pick(tables, "Standings");
        var standings = table == null ? [] : Mappers.FromStandings(table, season);

        var now = _time.GetUtcNow();
        db.InTransaction(d =>
        {
            d.ReplaceStandings(season, standings);
            d.SetSyncState(new SeasonSyncState(season, StandingsType, now, null));
            return 0;
        });
    }

    // Current-season data always refreshes; a past season is final once fetched after its offseason began.
    private static bool IsFinal(SeasonSyncState? state, string current) =>
        state is { CompletedAt: { } at } && state.Season != current && at >= Seasons.FinalAfter(state.Season);

    private static Dictionary<string, string> LogParams(string season, string type, string playerOrTeam) => new()
    {
        ["Counter"] = "0",
        ["Direction"] = "ASC",
        ["LeagueID"] = "00",
        ["PlayerOrTeam"] = playerOrTeam,
        ["Season"] = season,
        ["SeasonType"] = type,
        ["Sorter"] = "DATE",
    };

    private static StatsTable? Pick(IReadOnlyList<StatsTable> tables, string name) =>
        tables.FirstOrDefault(t => t.Name == name) ?? tables.FirstOrDefault();

    /// <summary>Consecutive unit failures that suggest NBA.com can't be reached at all.</summary>
    private sealed class Streak
    {
        public int TransportFailures;
    }

    private async Task<IReadOnlyList<StatsTable>> FetchAsync(Streak streak, string endpoint,
        IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        var tables = await _client.GetAsync(endpoint, parameters, ct);
        streak.TransportFailures = 0;
        return tables;
    }

    // Counts a failed unit. True once enough transport failures came in a row that the run should stop.
    private static bool GiveUp(Streak streak, Exception ex) =>
        IsTransport(ex) && ++streak.TransportFailures >= MaxTransportFailures;

    /// <summary>
    /// True for failures to reach NBA.com (network errors, timeouts, 403, 429, 5xx) as opposed to bad data
    /// or database errors. The client wraps network errors and timeouts in an NbaApiException with no status.
    /// </summary>
    internal static bool IsTransport(Exception ex) => ex switch
    {
        HttpRequestException or OperationCanceledException => true,
        NbaApiException { StatusCode: { } code } => code is 403 or 429 or >= 500,
        NbaApiException { InnerException: HttpRequestException or OperationCanceledException } => true,
        _ => false,
    };

    private static string Describe(Exception ex) =>
        ex is NbaApiException { StatusCode: { } code } ? $"HTTP {code}" : ex.Message;

    // Keeps any earlier CompletedAt so previously good data stays "complete". Never throws.
    private static void RecordFailure(PivotDb db, string season, string type, string message)
    {
        try
        {
            var existing = db.GetSyncState(season, type);
            db.SetSyncState(new SeasonSyncState(season, type, existing?.CompletedAt, message));
        }
        catch
        {
            // The failure is still reported through progress.
        }
    }
}
