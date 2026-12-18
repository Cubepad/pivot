using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Sync;

/// <summary>Fills the local database from NBA.com, newest season first. Throws only on cancellation.</summary>
public sealed class SyncService
{
    private static readonly string[] SeasonTypes = ["Regular Season", "Playoffs"];
    // sync_state season type for a season's standings, fetched after its Regular Season logs.
    private const string StandingsType = "Standings";

    private readonly INbaStatsClient _client;
    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly TimeProvider _time;

    public SyncService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today, TimeProvider? time = null)
    {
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
            total = seasons.Count * SeasonTypes.Length;

            using var db = _openDb();

            await SyncPlayersAsync(db, progress, total, ct);

            foreach (var season in seasons)
            {
                foreach (var type in SeasonTypes)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (!IsFinal(db.GetSyncState(season, type), current))
                        {
                            progress?.Report(new SyncProgress(season, type, done, total, null));
                            await SyncLogsAsync(db, season, type, ct);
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
                        var message = Describe(ex);
                        RecordFailure(db, season, type, message);
                        progress?.Report(new SyncProgress(season, type, done, total, message));
                    }

                    if (type != "Regular Season") continue;
                    try
                    {
                        if (!IsFinal(db.GetSyncState(season, StandingsType), current))
                            await SyncStandingsAsync(db, season, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        var message = Describe(ex);
                        RecordFailure(db, season, StandingsType, message);
                        progress?.Report(new SyncProgress(season, StandingsType, done, total, message));
                    }
                }
            }

            progress?.Report(new SyncProgress("", "", total, total, null));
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

    private async Task SyncPlayersAsync(PivotDb db, IProgress<SyncProgress>? progress, int total, CancellationToken ct)
    {
        try
        {
            var tables = await _client.GetAsync("commonallplayers", new Dictionary<string, string>
            {
                ["IsOnlyCurrentSeason"] = "0",
                ["LeagueID"] = "00",
                ["Season"] = Seasons.Current(_today()),
            }, ct);
            var table = Pick(tables, "CommonAllPlayers");
            var players = table == null ? [] : Mappers.FromCommonAllPlayers(table);
            db.InTransaction(d => { d.UpsertPlayers(players); return 0; });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            progress?.Report(new SyncProgress("players", "", 0, total, Describe(ex)));
        }
    }

    private async Task SyncLogsAsync(PivotDb db, string season, string type, CancellationToken ct)
    {
        var teamTables = await _client.GetAsync("leaguegamelog", LogParams(season, type, "T"), ct);
        var playerTables = await _client.GetAsync("leaguegamelog", LogParams(season, type, "P"), ct);

        var teamLog = Pick(teamTables, "LeagueGameLog");
        var playerLog = Pick(playerTables, "LeagueGameLog");

        IReadOnlyList<Game> games = [];
        IReadOnlyList<TeamGameLine> teamLines = [];
        IReadOnlyList<TeamSeason> teams = [];
        if (teamLog != null) (games, teamLines, teams) = Mappers.FromTeamGameLog(teamLog, season, type);
        var playerLines = playerLog == null ? [] : Mappers.FromPlayerGameLog(playerLog);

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

    // Standings are their own unit so a standings failure never rolls back a season's game logs.
    private async Task SyncStandingsAsync(PivotDb db, string season, CancellationToken ct)
    {
        var tables = await _client.GetAsync("leaguestandingsv3", new Dictionary<string, string>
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
