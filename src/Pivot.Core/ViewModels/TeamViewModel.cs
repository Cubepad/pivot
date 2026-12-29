using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Injuries;
using Pivot.Core.Scores;
using Pivot.Core.Stats;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <param name="Rank">"T-29th of 30"; <paramref name="Place"/> is the number, null without a value.</param>
public record TeamStatRow(string Key, string Label, string Value, string Rank, int? Place = null, int Of = 0)
{
    /// <summary>"T-29th", for a list that says once how many teams there are.</summary>
    public string PlaceText => Rank.Split(" of ")[0];

    /// <summary>1 for the best team down to nearly 0 for the last; 0 without a value.</summary>
    public double Standing => Place is { } p && Of > 0 ? (Of - p + 1) / (double)Of : 0;
}

public record ScheduleItem(string GameId, DateOnly Date, string SeasonType, bool IsHome, int OppTeamId, string OppAbbr,
    string Result, string Score, IReadOnlyList<SparkPoint>? Sparkline, int HomeTeamId, int AwayTeamId);

/// <summary>A game the team has yet to play (or has no score for): <see cref="StatusText"/> is the tip-off time or its status.</summary>
public record UpcomingItem(string GameId, DateOnly Date, bool IsHome, int OppTeamId, string OppAbbr, string StatusText,
    int HomeTeamId, int AwayTeamId);

public record RosterRow(int PlayerId, string Name, int Games, string Min, string Pts, string Reb, string Ast,
    string FgPct, string Fg3Pct, string PlusMinus, double? Score = null, RosterLine? Line = null);

/// <summary>A team's page for one season. Everything is read and calculated on the thread pool, then applied in one dispatch.</summary>
public partial class TeamViewModel : ObservableObject
{
    public const string FailedMessage = "Couldn't load this team";
    private const string Regular = "Regular Season";

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private readonly GameDetailsService? _details;
    private readonly InjuryService? _injuries;
    private int _loadVersion;
    private int _requestedTeamId;

    [ObservableProperty] public partial bool Loading { get; set; }
    [ObservableProperty] public partial bool NotFound { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial int TeamId { get; set; }
    [ObservableProperty] public partial string Season { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<string> SeasonOptions { get; set; } = [];
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Abbr { get; set; } = "";
    [ObservableProperty] public partial bool IsFavourite { get; set; }
    [ObservableProperty] public partial string RecordText { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<FranchiseSpan> History { get; set; } = [];
    [ObservableProperty] public partial TeamRecord? Record { get; set; }
    [ObservableProperty] public partial IReadOnlyList<(double X, double Y)> Trend { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<TeamStatRow> Stats { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ScheduleItem> Schedule { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<UpcomingItem> Upcoming { get; set; } = [];
    /// <summary>Every game of the season, played or not, oldest first.</summary>
    [ObservableProperty] public partial IReadOnlyList<CalendarGame> Calendar { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SplitRow> Splits { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<RosterRow> Roster { get; set; } = [];
    /// <summary>The roster's players as one performance score; null for a season without scores.</summary>
    [ObservableProperty] public partial TeamScore? Score { get; set; }
    /// <summary>The players of the season's playoffs, and their score; empty and null for a team that wasn't in them.</summary>
    [ObservableProperty] public partial IReadOnlyList<RosterRow> PlayoffRoster { get; set; } = [];
    [ObservableProperty] public partial TeamScore? PlayoffScore { get; set; }
    /// <summary>Who is hurt or away, those who play most first; empty for an earlier season.</summary>
    [ObservableProperty] public partial IReadOnlyList<InjuryItem> Injuries { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<TeamSeason> OtherTeams { get; set; } = [];

    /// <summary>The most recent load's background work; lets tests wait for it. Never faults.</summary>
    public Task? LastLoad { get; private set; }

    /// <param name="details">Fetches flows on demand for <see cref="RequestFlow"/>; without it that always returns false.</param>
    public TeamViewModel(Func<PivotDb> openDb, Action<Action>? dispatch = null, TimeZoneInfo? zone = null, CultureInfo? culture = null,
        GameDetailsService? details = null, InjuryService? injuries = null)
    {
        _injuries = injuries;
        _details = details;
        _openDb = openDb;
        _dispatch = dispatch ?? (a => a());
        _zone = zone ?? TimeZoneInfo.Local;
        _culture = culture ?? CultureInfo.CurrentCulture;
    }

    public void SelectSeason(string season) => Load(new TeamRef(_requestedTeamId, season));

    public void Load(TeamRef team)
    {
        var version = ++_loadVersion;
        _requestedTeamId = team.TeamId;
        Message = null;
        Loading = true;
        LastLoad = Task.Run(() =>
        {
            TeamData? data = null;
            try
            {
                using var db = _openDb();
                data = Build(db, team, _zone, _culture);
                data = data with { Injuries = ReadInjuries(db, team.TeamId, data.Season) };
            }
            catch (Exception) { /* shown as a message below */ }
            try
            {
                _dispatch(() =>
                {
                    if (version != _loadVersion) return;
                    Apply(team, data);
                });
            }
            catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
        });
    }

    private sealed record TeamData(bool NotFound, string? Message, string Season, IReadOnlyList<string> SeasonOptions,
        string Title, string Abbr, string RecordText, IReadOnlyList<FranchiseSpan> History, TeamRecord? Record,
        IReadOnlyList<(double X, double Y)> Trend, IReadOnlyList<TeamStatRow> Stats, IReadOnlyList<ScheduleItem> Schedule,
        IReadOnlyList<SplitRow> Splits, IReadOnlyList<RosterRow> Roster, IReadOnlyList<TeamSeason> OtherTeams,
        IReadOnlyList<UpcomingItem> Upcoming, IReadOnlyList<CalendarGame> Calendar, bool IsFavourite = false, TeamScore? Score = null,
        IReadOnlyList<RosterRow>? PlayoffRoster = null, TeamScore? PlayoffScore = null, IReadOnlyList<InjuryItem>? Injuries = null);

    private void Apply(TeamRef team, TeamData? d)
    {
        Loading = false;
        if (d == null)
        {
            NotFound = false;
            // Season, SeasonOptions and the header (title, abbreviation, accent team) stay so the page keeps its
            // identity and the season picker remains usable. A different team's header would be wrong, so clear it.
            if (TeamId != team.TeamId)
            {
                TeamId = team.TeamId;
                Title = "";
                Abbr = "";
                IsFavourite = false;
            }
            RecordText = "";
            History = [];
            Record = null;
            Trend = [];
            Stats = [];
            Schedule = [];
            Upcoming = [];
            Calendar = [];
            Splits = [];
            (Score, PlayoffScore) = (null, null);
            (Roster, PlayoffRoster) = ([], []);
            OtherTeams = [];
            Injuries = [];
            Message = FailedMessage;
            return;
        }
        TeamId = team.TeamId;
        NotFound = d.NotFound;
        Message = d.Message;
        Season = d.Season;
        SeasonOptions = d.SeasonOptions;
        Title = d.Title;
        Abbr = d.Abbr;
        IsFavourite = d.IsFavourite;
        RecordText = d.RecordText;
        History = d.History;
        Record = d.Record;
        Trend = d.Trend;
        Stats = d.Stats;
        Schedule = d.Schedule;
        Upcoming = d.Upcoming;
        Calendar = d.Calendar;
        Splits = d.Splits;
        (Score, PlayoffScore) = (d.Score, d.PlayoffScore);
        Injuries = d.Injuries ?? [];
        (Roster, PlayoffRoster) = (d.Roster, d.PlayoffRoster ?? []);
        OtherTeams = d.OtherTeams;
    }

    private IReadOnlyList<InjuryItem> ReadInjuries(PivotDb db, int teamId, string season) =>
        _injuries is null || season != _injuries.Season ? [] : _injuries.Read(db).Of(db, teamId, season).Select(i => i.Item(_injuries.Today, season, culture: _culture)).ToList();

    /// <summary>Reads the injuries again; the page calls this when a new list has come.</summary>
    public void RefreshInjuries()
    {
        if (TeamId == 0 || NotFound) return;
        using var db = _openDb();
        if (ReadInjuries(db, TeamId, Season) is var injuries && !injuries.SequenceEqual(Injuries)) Injuries = injuries;
    }

    /// <summary>Flips whether this team is a favourite. A single settings row, so it runs on the calling thread; database errors propagate.</summary>
    public void ToggleFavourite()
    {
        if (TeamId == 0) return;
        using var db = _openDb();
        IsFavourite = FavouriteTeams.Set(db, TeamId, !IsFavourite).Contains(TeamId);
    }

    /// <summary>
    /// Fetches the flow of a played game that has none yet (for the calendar's hover preview) and fills it in on
    /// <see cref="Calendar"/>. True when the game now has one; a result for a team or season left meanwhile is dropped.
    /// </summary>
    public async Task<bool> RequestFlow(string gameId)
    {
        var item = Calendar.FirstOrDefault(g => g.Game.GameId == gameId)?.Game;
        if (_details == null || item == null || !GameRows.CanPreview(item)) return false;
        if (item.Sparkline != null) return true;
        var version = _loadVersion;
        var details = await _details.GetAsync(gameId, CancellationToken.None);
        if (version != _loadVersion) return false;
        _dispatch(() =>
        {
            if (version != _loadVersion) return;
            Calendar = Calendar.Select(g => g.Game.GameId == gameId ? g with { Game = GameRows.WithDetails(g.Game, details) } : g).ToList();
        });
        return details.Flow != null;
    }

    private static TeamData Build(PivotDb db, TeamRef team, TimeZoneInfo zone, CultureInfo culture) =>
        BuildPage(db, team, zone, culture) with { IsFavourite = FavouriteTeams.Load(db).Contains(team.TeamId) };

    private static TeamData BuildPage(PivotDb db, TeamRef team, TimeZoneInfo zone, CultureInfo culture)
    {
        var seasons = db.GetTeamSeasons(team.TeamId);
        if (seasons.Count == 0)
            return new TeamData(true, null, team.Season ?? "", [], "", "", "", [], null, [], [], [], [], [], [], [], []);

        var season = team.Season ?? seasons[0];
        var history = db.GetFranchiseHistory(team.TeamId);
        var hasGames = seasons.Contains(season);
        var headerSeason = hasGames ? season : seasons[0];
        var ts = db.GetTeamSeason(team.TeamId, season) ?? db.GetTeamSeason(team.TeamId, headerSeason);
        var title = TeamStatText.Title(ts, team.TeamId);
        var abbr = ts?.Abbreviation ?? "";

        if (!hasGames)
            return new TeamData(false, $"No games for this team in {season}", season, seasons, title, abbr, WinLoss.Text(0, 0), history,
                null, [], [], [], [], [], [], [], []);

        var games = db.GetTeamGames(team.TeamId, season);
        var seasonGames = db.GetSeasonTeamGames(season, Regular);
        var record = TeamStats.Record(games);
        var recordText = RecordLine(db, record, team.TeamId, season) + $" · {record.Streak}";

        var table = TeamStats.SeasonTable(seasonGames);
        var stats = StatRows(table.TryGetValue(team.TeamId, out var values) ? values : []);

        var flows = db.GetFlowJsons(games.Select(g => g.GameId).ToList());
        var schedule = games.Select(g => Item(g, team.TeamId, flows)).ToList();

        var upcoming = db.GetUpcomingTeamGames(team.TeamId, season).Select(g => UpcomingOf(g, team.TeamId, zone, culture)).ToList();
        var now = DateTimeOffset.UtcNow;
        var calendar = db.GetTeamSeasonGames(team.TeamId, season)
            .Select(g => new CalendarGame(team.TeamId, GameRows.Build(db, g, zone, culture, now))).ToList();
        var roster = db.GetRoster(team.TeamId, season).Select(RosterOf).ToList();
        TeamScore? ScoreIn(string type, IReadOnlyList<TeamGameRow> played) => TeamScore.Table(db.GetTeamScoreLines(season, type),
            played.GroupBy(g => g.TeamId).ToDictionary(g => g.Key, g => g.Count())).GetValueOrDefault(team.TeamId);
        var score = ScoreIn(Regular, seasonGames);
        var playoffRoster = db.GetRoster(team.TeamId, season, SeasonTypes.Playoffs).Select(RosterOf).ToList();
        var playoffScore = playoffRoster.Count == 0 ? null : ScoreIn(SeasonTypes.Playoffs, db.GetSeasonTeamGames(season, SeasonTypes.Playoffs));
        var others = db.GetTeamsInSeason(season).Where(t => t.TeamId != team.TeamId).ToList();

        return new TeamData(false, null, season, seasons, title, abbr, recordText, history, record,
            TeamStats.WinPctTrend(games), stats, schedule, TeamSplits.Compute(games, seasonGames), roster, others, upcoming, calendar, Score: score, PlayoffRoster: playoffRoster, PlayoffScore: playoffScore);
    }

    /// <summary>"19–10 · 3rd in the East"; the record alone without standings.</summary>
    internal static string RecordLine(PivotDb db, TeamRecord record, int teamId, string season)
    {
        var text = WinLoss.Text(record.Wins, record.Losses);
        return db.GetStandings(season).FirstOrDefault(s => s.TeamId == teamId) is { } standing && TeamStatText.Conference(standing.Conference) is { } conf
            ? $"{text} · {TeamStatText.Ordinal(standing.ConfRank)} in the {conf}" : text;
    }

    internal static IReadOnlyList<TeamStatRow> StatRows(IReadOnlyList<StatValue> values)
    {
        var rows = new List<TeamStatRow>();
        foreach (var (key, label, _) in TeamStatText.Rows)
        {
            var v = values.FirstOrDefault(x => x.Key == key);
            rows.Add(new TeamStatRow(key, label, TeamStatText.Format(key, v?.Value),
                v == null ? StatFormat.Missing : TeamStats.RankText(v.Rank, v.Tied, v.Of), v?.Rank, v?.Of ?? 0));
        }
        return rows;
    }

    private static ScheduleItem Item(TeamGameRow g, int teamId, IReadOnlyDictionary<string, string> flows)
    {
        var final = g.Pts is not null && g.OppPts is not null;
        IReadOnlyList<SparkPoint>? spark = null;
        if (flows.TryGetValue(g.GameId, out var json) && GameFlowJson.Deserialize(json) is { } flow)
            spark = GameAnalysis.Sparkline(flow, 24);
        return new ScheduleItem(g.GameId, g.Date, g.SeasonType, g.IsHome, g.OppTeamId, g.OppAbbr,
            final ? (g.Pts > g.OppPts ? "W" : "L") : "Not final",
            final ? $"{g.Pts}–{g.OppPts}" : "",
            spark,
            g.IsHome ? teamId : g.OppTeamId, g.IsHome ? g.OppTeamId : teamId);
    }

    private static UpcomingItem UpcomingOf(GameSummary g, int teamId, TimeZoneInfo zone, CultureInfo culture)
    {
        var home = g.HomeTeamId == teamId;
        return new UpcomingItem(g.GameId, g.Date, home, home ? g.AwayTeamId : g.HomeTeamId, home ? g.AwayAbbr : g.HomeAbbr,
            GameStatusText.Unplayed(g, zone, culture), g.HomeTeamId, g.AwayTeamId);
    }

    internal static RosterRow RosterOf(RosterLine r)
    {
        var n = Math.Max(1, r.Games);
        string Avg(double? total) => total is { } t ? (t / n).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : StatFormat.Missing;
        string Pct(double? made, double? att) => made is { } m && att is { } a and not 0 ? TeamStatText.Percent(m / a) : StatFormat.Missing;
        return new RosterRow(r.PlayerId, r.Name, r.Games, Avg(r.Min), Avg(r.Pts), Avg(r.Reb), Avg(r.Ast),
            Pct(r.Fgm, r.Fga), Pct(r.Fg3m, r.Fg3a), r.PlusMinus is { } pm ? TeamStatText.Signed(pm / n) : StatFormat.Missing, r.Score, r);
    }
}
