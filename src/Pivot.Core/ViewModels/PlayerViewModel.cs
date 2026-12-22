using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.Scores;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>One Regular Season row of the career table. Per-game values; percentages are fractions. Teams reads like "BKN/PHI".</summary>
public record CareerSeasonRow(string Season, string Teams, int Games, double? Pts, double? Reb, double? Ast,
    double? FgPct, double? Fg3Pct, double? FtPct, double? TsPct, double? RtsPct, double? Score = null);

/// <summary>One game of the game log. Matchup reads like "vs BOS" (home) or "@ BOS" (away); Result is "W" or "L".</summary>
public record GameLogRow(DateOnly Date, string Matchup, string Result, double Min, int Pts, int Reb, int Ast, int PlusMinus, string GameId, double? Score = null);

/// <summary>A season's average performance score over the games that have one, with the best of them.</summary>
public sealed record SeasonScore(string Season, double Average, int Games, double Best);

/// <summary>A player's page: header, current season, career by season and a game log. Reads SQLite; only the bio is fetched.</summary>
public partial class PlayerViewModel : ObservableObject
{
    private const string RegularSeason = "Regular Season";

    private readonly Func<PivotDb> _openDb;
    private readonly PlayerBioService _bios;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private IReadOnlyList<PlayerGameRow> _games = [];
    private Dictionary<(int, string), TeamSeason?> _teams = new();
    private readonly LeagueAveragesCache _leagues;
    private LeagueAverages _league = LeagueAverages.Empty;
    private int _loadVersion;
    private bool _suppress;
    private bool _playsThisSeason;

    /// <summary>The loaded player's id; observable so the header headshot follows it.</summary>
    [ObservableProperty]
    public partial int PlayerId { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>Like "2009–2027", as on Compare's player chips.</summary>
    [ObservableProperty]
    public partial string Years { get; set; } = "";

    /// <summary>The team of the player's most recent game, like "Brooklyn Nets"; empty without games.</summary>
    [ObservableProperty]
    public partial string Team { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgeText))]
    public partial PlayerBio? Bio { get; set; }

    /// <summary>Age today, from the bio's birth date; null without one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgeText))]
    public partial int? Age { get; set; }

    /// <summary>
    /// Ruling R17: "Age 41" only for a player with games this season; otherwise "Born 1978", so retired players
    /// don't show an age they never reached on court. Empty without a birth date.
    /// </summary>
    public string AgeText =>
        Bio?.BirthDate is not { } born ? ""
        : _playsThisSeason && Age is { } age ? $"Age {age}"
        : $"Born {born.Year}";

    /// <summary>Regular Season totals for the current season; null when the player hasn't played in it.</summary>
    [ObservableProperty]
    public partial StatTotals? CurrentSeason { get; set; }

    /// <summary>Current season rTS% (a fraction): TS% minus the league's; null without a current season or league figure.</summary>
    [ObservableProperty]
    public partial double? CurrentRts { get; set; }

    /// <summary>
    /// The regular season score shown at the top of the page: this season's, or the last season with one for a player who isn't
    /// playing. Null when no game has a score.
    /// </summary>
    [ObservableProperty]
    public partial SeasonScore? Score { get; set; }

    /// <summary>The newest ten games of any season and type, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameLogRow> RecentGames { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CareerSeasonRow> Career { get; set; } = [];

    /// <summary>Seasons the player has games in, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> LogSeasons { get; set; } = [];

    [ObservableProperty]
    public partial string LogSeason { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<GameLogRow> GameLog { get; set; } = [];

    /// <summary>The career started before 1996-97, so the table doesn't cover all of it.</summary>
    [ObservableProperty]
    public partial bool PartialCareer { get; set; }

    [ObservableProperty]
    public partial bool NotFound { get; set; }

    [ObservableProperty]
    public partial bool IsFavourite { get; set; }

    public string CurrentSeasonId => Seasons.Current(_today());

    public PlayerViewModel(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null,
        LeagueAveragesCache? leagues = null)
    {
        _openDb = openDb;
        _leagues = leagues ?? new LeagueAveragesCache();
        _bios = bios;
        _today = today;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Loads everything from SQLite and starts the bio fetch. An unknown id leaves an empty page with <see cref="NotFound"/>.</summary>
    public void Load(int playerId)
    {
        _loadVersion++;
        PlayerId = playerId;
        _playsThisSeason = false;
        Bio = null;
        Age = null;

        Player? player;
        var haveLeague = false; // read once: a warm-up finishing later is picked up by LoadLeagueAsync, never missed
        Dictionary<(int, string), TeamSeason?> teams = new();
        using (var db = _openDb())
        {
            player = db.GetPlayer(playerId);
            _games = player == null ? [] : db.GetPlayerGames(playerId);
            IsFavourite = player != null && FavouritePlayers.Load(db).Contains(playerId);
            _league = LeagueAverages.Empty;
            if (player != null && _leagues.TryGet(out var known))
            {
                _league = known;
                haveLeague = true;
            }
            foreach (var g in _games)
            {
                Lookup(db, teams, g.Line.TeamId, g.Season);
                Lookup(db, teams, g.OpponentTeamId, g.Season);
            }
        }
        _teams = teams;

        NotFound = player == null;
        Name = player?.Name ?? "";
        Years = player == null ? "" : $"{player.FromYear}–{player.ToYear + 1}";
        PartialCareer = player != null && player.FromYear < Seasons.FirstStartYear;

        var last = _games.Count == 0 ? null : _games[^1];
        Team = last == null ? "" : TeamName(last.Line.TeamId, last.Season);

        _playsThisSeason = _games.Any(g => g.Season == CurrentSeasonId);
        var current = _games.Where(g => g.SeasonType == RegularSeason && g.Season == CurrentSeasonId).ToList();
        var totals = StatTotals.From(current);
        CurrentSeason = totals.Games == 0 ? null : totals;
        Score = _games.Where(g => g.SeasonType == RegularSeason && g.Score is not null).GroupBy(g => g.Season)
            .OrderByDescending(s => s.Key, StringComparer.Ordinal)
            .Select(s => new SeasonScore(s.Key, PerformanceScore.Average(s.Select(g => g.Score))!.Value, s.Count(), s.Max(g => g.Score!.Value))).FirstOrDefault();
        ApplyLeague();

        _suppress = true;
        try
        {
            LogSeasons = _games.Select(g => g.Season).Distinct().OrderByDescending(s => s, StringComparer.Ordinal).ToList();
            LogSeason = LogSeasons.FirstOrDefault() ?? "";
        }
        finally { _suppress = false; }
        BuildGameLog();
        RecentGames = LogRows(_games).Take(10).ToList();

        if (player != null) _ = LoadBioQuietlyAsync();
        if (player != null && !haveLeague) _ = LoadLeagueAsync(_loadVersion);
    }

    /// <summary>Stars or unstars the player.</summary>
    public void ToggleFavourite()
    {
        if (NotFound || PlayerId == 0) return;
        using var db = _openDb();
        IsFavourite = FavouritePlayers.Set(db, PlayerId, !IsFavourite).Contains(PlayerId);
    }

    /// <summary>The rTS% figures, which depend on <see cref="_league"/>: the current season's and the career rows'.</summary>
    private void ApplyLeague()
    {
        var current = _games.Where(g => g.SeasonType == RegularSeason && g.Season == CurrentSeasonId).ToList();
        CurrentRts = StatTotals.From(current).Games == 0 ? null : _league.RelativeTs(current);
        Career = _games
            .Where(g => g.SeasonType == RegularSeason)
            .GroupBy(g => g.Season)
            .OrderByDescending(s => s.Key, StringComparer.Ordinal)
            .Select(CareerRow)
            .ToList();
    }

    /// <summary>Cold cache: the page showed without rTS%; compute the averages off the UI thread and fill them in.</summary>
    private async Task LoadLeagueAsync(int version)
    {
        try
        {
            var league = await _leagues.GetAsync(_openDb).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (version != _loadVersion) return;
                _league = league;
                ApplyLeague();
            });
        }
        catch (Exception) { /* rTS% stays blank; the next load tries again */ }
    }

    private static void Lookup(PivotDb db, Dictionary<(int, string), TeamSeason?> teams, int teamId, string season)
    {
        if (!teams.ContainsKey((teamId, season))) teams[(teamId, season)] = db.GetTeamSeason(teamId, season);
    }

    private string Abbreviation(int teamId, string season) =>
        _teams.GetValueOrDefault((teamId, season)) is { Abbreviation: { Length: > 0 } abbr }
            ? abbr
            : teamId.ToString(CultureInfo.InvariantCulture);

    private string TeamName(int teamId, string season) =>
        _teams.GetValueOrDefault((teamId, season)) is { } t
            ? $"{t.City} {t.Name}".Trim() is { Length: > 0 } full ? full : t.Abbreviation
            : "";

    private CareerSeasonRow CareerRow(IGrouping<string, PlayerGameRow> season)
    {
        var t = StatTotals.From(season);
        // Games are in date order, so Distinct keeps the order the player first appeared for each team.
        var teams = string.Join("/", season.Select(g => g.Line.TeamId).Distinct().Select(id => Abbreviation(id, season.Key)));
        return new CareerSeasonRow(season.Key, teams, t.Games,
            t.Value("PTS", StatView.PerGame), t.Value("REB", StatView.PerGame), t.Value("AST", StatView.PerGame),
            t.FgPct, t.Fg3Pct, t.FtPct, t.TsPct, _league.RelativeTs(season), PerformanceScore.Average(season.Select(g => g.Score)));
    }

    partial void OnLogSeasonChanged(string value)
    {
        if (!_suppress) BuildGameLog();
    }

    private void BuildGameLog() => GameLog = LogRows(_games.Where(g => g.Season == LogSeason));

    /// <summary>Newest first.</summary>
    private List<GameLogRow> LogRows(IEnumerable<PlayerGameRow> games) =>
        games
            .OrderByDescending(g => g.Date)
            .ThenByDescending(g => g.Line.GameId, StringComparer.Ordinal)
            .Select(g => new GameLogRow(g.Date,
                (g.IsHome ? "vs " : "@ ") + Abbreviation(g.OpponentTeamId, g.Season),
                g.Won ? "W" : "L",
                g.Line.Min, g.Line.Pts, g.Line.Reb, g.Line.Ast, g.Line.PlusMinus, g.Line.GameId, g.Score))
            .ToList();

    /// <summary>
    /// Fetches the bio (cached for 30 days) and sets it through the dispatcher. Never throws; offline leaves it empty.
    /// A bio that arrives after another player was loaded is dropped.
    /// </summary>
    public async Task LoadBioAsync()
    {
        var version = _loadVersion;
        var playerId = PlayerId;
        PlayerBio? bio = null;
        try { bio = await _bios.GetAsync(playerId, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception) { /* the service never throws for us; stay safe anyway */ }
        if (bio == null || bio.PlayerId != playerId) return;
        _dispatch(() =>
        {
            if (version != _loadVersion) return;
            Bio = bio;
            Age = Ages.AgeOn(bio.BirthDate, _today());
        });
    }

    private async Task LoadBioQuietlyAsync()
    {
        try { await LoadBioAsync().ConfigureAwait(false); }
        catch (Exception) { /* fire-and-forget must never leave an unobserved exception */ }
    }
}
