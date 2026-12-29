using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Awards;
using Pivot.Core.Data;
using Pivot.Core.Injuries;
using Pivot.Core.Live;
using Pivot.Core.Players;
using Pivot.Core.Scores;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>Opens a player's page at one of their seasons.</summary>
public sealed record PlayerSeason(int PlayerId, string Season);

/// <summary>A team a player had games for in a season.</summary>
public sealed record CareerTeam(int TeamId, string Abbr);

/// <summary>One row of the career table. Per-game values; percentages are fractions.</summary>
/// <param name="Season">"2025-26"; <see cref="PlayerViewModel.WholeCareer"/> for the last row.</param>
/// <param name="Teams">The season's teams, the one with most games first. Empty for the whole career.</param>
public record CareerSeasonRow(string Season, IReadOnlyList<CareerTeam> Teams, int Games, double? Pts, double? Reb, double? Ast,
    double? FgPct, double? Fg3Pct, double? FtPct, double? TsPct, double? RtsPct, double? Score = null)
{
    /// <summary>After a trade, a row for each team in the order of <see cref="Teams"/>; empty when there was only one.</summary>
    public IReadOnlyList<CareerSeasonRow> ByTeam { get; init; } = [];
}

/// <summary>One game of the game log. Matchup reads like "vs BOS" (home) or "@ BOS" (away); Result is "W" or "L".</summary>
public record GameLogRow(DateOnly Date, string Matchup, string Result, double? Min, int Pts, int? Reb, int? Ast, int? PlusMinus, string GameId, double? Score = null);

/// <summary>The game a player's team plays next, or is playing: "Next game: vs HOU · Tomorrow, 7:30 PM".</summary>
public sealed record UpcomingGame(string GameId, string Text, bool IsOn);

/// <summary>A season's average performance score over the games that have one, with the best of them.</summary>
public sealed record SeasonScore(string Season, double Average, int Games, double Best);

/// <summary>A player's page: header, current season, career by season and a game log. Reads SQLite; only the bio is fetched.</summary>
public partial class PlayerViewModel : ObservableObject
{
    private const string RegularSeason = SeasonTypes.Regular;
    public const string WholeCareer = "Career";
    public const string PartialCareerText = "Earlier seasons aren't downloaded yet";

    private readonly Func<PivotDb> _openDb;
    private readonly PlayerBioService _bios;
    private readonly AwardsService? _awards;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private IReadOnlyList<PlayerGameRow> _games = [];
    private IReadOnlyList<SeasonGap> _gaps = [];
    private Dictionary<(int, string), TeamSeason?> _teams = new();
    private readonly LeagueAveragesCache _leagues;
    private LeagueAverages _league = LeagueAverages.Empty;
    private int _loadVersion;
    private bool _suppress;
    private bool _playsThisSeason;
    private readonly LiveScores? _live;
    private readonly InjuryService? _injuries;
    private readonly SeasonFeedService? _feeds;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private GameSummary? _next;
    private static readonly TimeSpan LongestGame = TimeSpan.FromHours(4);
    private const int DaysAhead = 21; // past the All-Star break

    /// <summary>The loaded player's id; observable so the header headshot follows it.</summary>
    [ObservableProperty]
    public partial int PlayerId { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>Like "2009–2020" or "2018–present", as on Compare's player chips.</summary>
    [ObservableProperty]
    public partial string Years { get; set; } = "";

    /// <summary>The team of the player's most recent game, like "Brooklyn Nets"; empty without games.</summary>
    [ObservableProperty]
    public partial string Team { get; set; } = "";

    /// <summary>Null for a player without a game this season, and when their team has none coming up.</summary>
    [ObservableProperty]
    public partial UpcomingGame? Next { get; set; }

    /// <summary>What keeps the player out, or may; null for a healthy one.</summary>
    [ObservableProperty]
    public partial InjuryItem? Injury { get; set; }

    /// <summary>That team and season, for the tile behind the photo.</summary>
    public (int TeamId, string Season)? LastTeam { get; private set; }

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

    /// <summary>Seasons with regular season games, newest first: the ones the Overview can show.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> SeasonOptions { get; set; } = [];

    /// <summary>The Overview's season: this one, or the player's last. Empty without regular season games.</summary>
    [ObservableProperty]
    public partial string Season { get; set; } = "";

    /// <summary>Regular season totals of <see cref="Season"/>; null without games.</summary>
    [ObservableProperty]
    public partial StatTotals? SeasonTotals { get; set; }

    /// <summary>The season's rTS% (a fraction): TS% minus the league's; null without games or a league figure.</summary>
    [ObservableProperty]
    public partial double? SeasonRts { get; set; }

    /// <summary>Where <see cref="Season"/>'s averages rank in the league; none until <see cref="LoadRanksAsync"/> has read them.</summary>
    [ObservableProperty]
    public partial SeasonRanks Ranks { get; set; } = SeasonRanks.None;

    /// <summary>The season's usage, ratings and clutch stats; none until <see cref="LoadFiguresAsync"/> has them.</summary>
    [ObservableProperty]
    public partial SeasonFigures Figures { get; set; } = SeasonFigures.None;

    /// <summary>NBA.com is being asked for <see cref="Figures"/>, and nothing is stored yet.</summary>
    [ObservableProperty]
    public partial bool FiguresLoading { get; set; }

    /// <summary>Whether NBA.com has such figures for <see cref="Season"/>.</summary>
    public bool HasFigures => Season.Length > 0 && SeasonFeedService.Has(SeasonFeed.Ratings, Season);

    /// <summary>The seasons of other players most like the one shown; none until <see cref="LoadSimilarAsync"/> has them.</summary>
    [ObservableProperty]
    public partial SimilarSeasonList Similar { get; set; } = SimilarSeasonList.None;

    /// <summary>The season's regular season games, oldest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameLogRow> SeasonGames { get; set; } = [];

    /// <summary>The season's averages at home, away, in wins, in losses and by month.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PlayerSplit> Splits { get; set; } = [];

    /// <summary>The best game in each stat, playoffs included.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CareerHigh> Highs { get; set; } = [];

    /// <summary>
    /// The regular season score shown at the top of the page: this season's, or the last season with one for a player who isn't
    /// playing. Null when no game has a score.
    /// </summary>
    [ObservableProperty]
    public partial SeasonScore? Score { get; set; }

    /// <summary>The awards, best first; null until NBA.com has been asked about them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Honour>? Honours { get; set; }

    /// <summary>NBA.com couldn't be reached and nothing is stored.</summary>
    [ObservableProperty]
    public partial bool HonoursFailed { get; set; }

    /// <summary>The pick that brought the player into the league; null for undrafted players and until the draft is stored.</summary>
    [ObservableProperty]
    public partial DraftPick? Drafted { get; set; }

    /// <summary>"Forward": the main one of those NBA.com lists; "" when it isn't known.</summary>
    public string Position { get; private set; } = "";

    /// <summary>The newest ten games of any season and type, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameLogRow> RecentGames { get; set; } = [];

    /// <summary>Newest season first, then the whole career when it has more than one season.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CareerSeasonRow> Career { get; set; } = [];

    /// <summary>The career table shows playoff games rather than the regular season's.</summary>
    [ObservableProperty]
    public partial bool CareerPlayoffs { get; set; }

    /// <summary>Seasons the player has games in, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> LogSeasons { get; set; } = [];

    [ObservableProperty]
    public partial string LogSeason { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<GameLogRow> GameLog { get; set; } = [];

    /// <summary>The career's first seasons aren't downloaded yet, so the table doesn't cover all of it.</summary>
    [ObservableProperty]
    public partial bool PartialCareer { get; set; }

    [ObservableProperty]
    public partial bool NotFound { get; set; }

    [ObservableProperty]
    public partial bool IsFavourite { get; set; }

    /// <summary>The seasons and season types with games.</summary>
    public IEnumerable<(string Season, string Type)> Played => _games.Select(g => (g.Season, g.SeasonType)).Distinct();

    private readonly SimilarSeasons? _similar;

    public string CurrentSeasonId => Seasons.Current(_today());

    public PlayerViewModel(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null,
        LeagueAveragesCache? leagues = null, AwardsService? awards = null, LiveScores? live = null, TimeProvider? time = null, TimeZoneInfo? zone = null, CultureInfo? culture = null,
        InjuryService? injuries = null, SeasonFeedService? feeds = null, SimilarSeasons? similar = null)
    {
        _similar = similar;
        _feeds = feeds;
        _injuries = injuries;
        _live = live;
        _time = time ?? TimeProvider.System;
        _zone = zone ?? TimeZoneInfo.Local;
        _culture = culture ?? CultureInfo.CurrentCulture;
        _openDb = openDb;
        _leagues = leagues ?? new LeagueAveragesCache();
        _bios = bios;
        _awards = awards;
        _today = today;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Loads everything from SQLite and starts the bio fetch. An unknown id leaves an empty page with <see cref="NotFound"/>.</summary>
    public void Load(int playerId)
    {
        Begin(playerId);
        Apply(Read(playerId));
    }

    /// <summary>
    /// The same, with the reading off the calling thread. False when another load or <see cref="CancelLoad"/> came first; nothing
    /// is shown then. Database errors propagate, unless the load was left.
    /// </summary>
    public async Task<bool> LoadAsync(int playerId)
    {
        var version = Begin(playerId);
        PlayerData data;
        try { data = await Task.Run(() => Read(playerId)); }
        catch (Exception) when (version != _loadVersion) { return false; }
        if (version != _loadVersion) return false;
        Apply(data);
        return true;
    }

    /// <summary>The page was left: what is still being read or fetched for it is dropped.</summary>
    public void CancelLoad() => _loadVersion++;

    private int Begin(int playerId)
    {
        PlayerId = playerId;
        _playsThisSeason = false;
        Bio = null;
        Age = null;
        return ++_loadVersion;
    }

    private sealed record PlayerData(Player? Player, IReadOnlyList<PlayerGameRow> Games, IReadOnlyList<SeasonGap> Gaps, Dictionary<(int, string), TeamSeason?> Teams,
        bool Partial, IReadOnlyList<Honour>? Honours, DraftPick? Drafted, bool IsFavourite, GameSummary? Next = null, string Position = "", InjuryItem? Injury = null);

    /// <summary>Touches nothing of the view model, so it can run on any thread.</summary>
    private PlayerData Read(int playerId)
    {
        using var db = _openDb();
        if (db.GetPlayer(playerId) is not { } player) return new PlayerData(null, [], [], new(), false, null, null, false);
        var games = db.GetPlayerGames(playerId);
        Dictionary<(int, string), TeamSeason?> teams = new();
        foreach (var g in games)
        {
            Lookup(db, teams, g.Line.TeamId, g.Season);
            Lookup(db, teams, g.OpponentTeamId, g.Season);
        }
        return new PlayerData(player, games, db.GetSeasonGaps(playerId), teams, !db.HasWholeCareer(player),
            db.AwardsCheckedAt(playerId) is not null ? Honour.From(db.GetAwards(playerId)) : null,
            db.GetDraftPick(playerId), FavouritePlayers.Load(db).Contains(playerId),
            games.Count > 0 && games[^1].Season == CurrentSeasonId ? NextGame(db, games[^1].Line.TeamId) : null, Positions.Name(db.GetMainPosition(playerId)), ReadInjury(db, playerId));
    }

    private InjuryItem? ReadInjury(PivotDb db, int playerId) => _injuries?.Read(db)[playerId]?.Item(_injuries.Today, _injuries.Season, culture: _culture);

    /// <summary>Reads <see cref="Injury"/> again; the page calls this when a new list has come.</summary>
    public void RefreshInjury()
    {
        using var db = _openDb();
        Injury = ReadInjury(db, PlayerId);
    }

    /// <summary>The team's game that is on, else the next one. One without a start time counts from its day.</summary>
    private GameSummary? NextGame(PivotDb db, int teamId)
    {
        var (today, since) = (_today(), _time.GetUtcNow() - LongestGame);
        return db.GetUnscoredTeamGames(teamId, today.AddDays(-1), today.AddDays(DaysAhead)).FirstOrDefault(g =>
            g.Status is not (GameStatus.Final or GameStatus.Postponed) && (g.StartUtc is { } start ? start >= since : g.Date >= today));
    }

    /// <summary>Reads <see cref="Next"/> again, for when a sync has stored results or moved games.</summary>
    public void RefreshNext()
    {
        if (!_playsThisSeason || LastTeam is not { } team) return;
        using (var db = _openDb()) _next = NextGame(db, team.TeamId);
        ShowLive();
    }

    /// <summary>Puts the current live score in <see cref="Next"/>; the page calls this when they change.</summary>
    public void ShowLive()
    {
        if (_next is not { } g || LastTeam is not { } team)
        {
            Next = null;
            return;
        }
        var isHome = g.HomeTeamId == team.TeamId;
        var matchup = isHome ? $"vs {g.AwayAbbr}" : $"@ {g.HomeAbbr}";
        if (_live?.Games.GetValueOrDefault(g.GameId) is { } live)
            Next = new(g.GameId, $"{(live.IsFinal ? "Just played" : "Playing now")}: {g.AwayAbbr} {live.AwayPts}–{live.HomePts} {g.HomeAbbr}" + (live.IsFinal ? "" : $" · {live.Text}"), !live.IsFinal);
        else if (g.Status == GameStatus.Live || g.StartUtc <= _time.GetUtcNow())
            Next = new(g.GameId, $"Playing now: {matchup}", true);
        else
        {
            var at = g.StartUtc is { } start ? TimeZoneInfo.ConvertTime(start, _zone) : (DateTimeOffset?)null;
            var day = at is { } local ? DateOnly.FromDateTime(local.DateTime) : g.Date;
            var when = (day.DayNumber - _today().DayNumber) switch { 0 => "Today", 1 => "Tomorrow", _ => day.ToString("ddd d MMM", _culture) };
            Next = new(g.GameId, $"Next game: {matchup} · {when}" + (at is { } t ? $", {t.ToString("t", _culture)}" : ""), false);
        }
    }

    private void Apply(PlayerData data)
    {
        var player = data.Player;
        (_games, _gaps, _teams) = (data.Games, data.Gaps, data.Teams);
        HonoursFailed = false;
        Honours = data.Honours;
        Drafted = data.Drafted;
        Position = data.Position;
        IsFavourite = data.IsFavourite;
        // Read once: a warm-up finishing later is picked up by LoadLeagueAsync, never missed.
        _league = LeagueAverages.Empty;
        var haveLeague = player != null && _leagues.TryGet(out _league!);
        if (!haveLeague) _league = LeagueAverages.Empty;

        NotFound = player == null;
        Name = player?.Name ?? "";
        Years = player == null ? "" : Seasons.Career(player.FromYear, player.ToYear, _today());
        PartialCareer = data.Partial;

        var last = _games.Count == 0 ? null : _games[^1];
        Team = last == null ? "" : TeamName(last.Line.TeamId, last.Season);
        LastTeam = last == null ? null : (last.Line.TeamId, last.Season);
        _next = data.Next;
        Injury = data.Injury;
        ShowLive();

        _playsThisSeason = _games.Any(g => g.Season == CurrentSeasonId);
        Score = _games.Where(g => g.SeasonType == RegularSeason && g.Score is not null).GroupBy(g => g.Season)
            .OrderByDescending(s => s.Key, StringComparer.Ordinal)
            .Select(s => new SeasonScore(s.Key, PerformanceScore.Average(s.Select(g => g.Score))!.Value, s.Count(), s.Max(g => g.Score!.Value))).FirstOrDefault();
        Highs = PlayerBreakdown.Highs(_games, Matchup);

        _suppress = true;
        try
        {
            SeasonOptions = _games.Where(g => g.SeasonType == RegularSeason).Select(g => g.Season).Distinct().OrderByDescending(s => s, StringComparer.Ordinal).ToList();
            Season = SeasonOptions.FirstOrDefault() ?? "";
            LogSeasons = _games.Select(g => g.Season).Distinct().OrderByDescending(s => s, StringComparer.Ordinal).ToList();
            LogSeason = LogSeasons.FirstOrDefault() ?? "";
        }
        finally { _suppress = false; }
        BuildSeason();
        ApplyLeague();
        BuildGameLog();
        RecentGames = LogRows(_games).Take(10).ToList();

        if (player != null) _ = LoadBioQuietlyAsync();
        if (player != null) _ = LoadHonoursAsync();
        if (player != null && !haveLeague) _ = LoadLeagueAsync(_loadVersion);
    }

    /// <summary>Stars or unstars the player.</summary>
    public void ToggleFavourite()
    {
        if (NotFound || PlayerId == 0) return;
        using var db = _openDb();
        IsFavourite = FavouritePlayers.Set(db, PlayerId, !IsFavourite).Contains(PlayerId);
    }

    private string Matchup(PlayerGameRow g) => (g.IsHome ? "vs " : "@ ") + Abbreviation(g.OpponentTeamId, g.Season);

    private List<PlayerGameRow> GamesOf(string season) => _games.Where(g => g.SeasonType == RegularSeason && g.Season == season).ToList();

    private string CareerType => CareerPlayoffs ? SeasonTypes.Playoffs : RegularSeason;

    /// <summary>What the official totals add to a season's games, or to every season's.</summary>
    private List<SeasonGap> GapsOf(string type, string? season) => _gaps.Where(g => g.SeasonType == type && (season is null || g.Season == season)).ToList();

    /// <summary>Everything the Overview shows of <see cref="Season"/>.</summary>
    private void BuildSeason()
    {
        Ranks = SeasonRanks.None; // the last season's or player's
        (Figures, FiguresLoading) = (SeasonFigures.None, false);
        Similar = SimilarSeasonList.None;
        var games = GamesOf(Season);
        var gaps = GapsOf(RegularSeason, Season);
        var totals = StatTotals.From(games, gaps);
        SeasonTotals = totals.Games == 0 ? null : totals;
        SeasonRts = totals.Games == 0 ? null : _league.RelativeTs(games, gaps);
        Splits = PlayerBreakdown.Splits(games);
        SeasonGames = LogRows(games).AsEnumerable().Reverse().ToList();
    }

    /// <summary>The rTS% figures, which depend on <see cref="_league"/>: the shown season's and the career rows'.</summary>
    private void ApplyLeague()
    {
        var season = GamesOf(Season);
        SeasonRts = StatTotals.From(season).Games == 0 ? null : _league.RelativeTs(season, GapsOf(RegularSeason, Season));
        BuildCareer();
    }

    private void BuildCareer()
    {
        var games = _games.Where(g => g.SeasonType == CareerType).ToList();
        var rows = games.GroupBy(g => g.Season).OrderByDescending(s => s.Key, StringComparer.Ordinal).Select(CareerRow).ToList();
        if (rows.Count > 1) rows.Add(CareerRow(WholeCareer, [], games, GapsOf(CareerType, null)));
        Career = rows;
    }

    partial void OnCareerPlayoffsChanged(bool value) => BuildCareer();

    partial void OnSeasonChanged(string value)
    {
        if (!_suppress) BuildSeason();
    }

    /// <summary>Works out <see cref="Ranks"/> for the season shown, off the UI thread. Never faults; without them the page shows none.</summary>
    public async Task LoadRanksAsync()
    {
        var (version, playerId, season) = (_loadVersion, PlayerId, Season);
        if (season.Length == 0) return;
        try
        {
            var ranks = await Task.Run(() =>
            {
                using var db = _openDb();
                return SeasonRanks.Read(db, playerId, season);
            }).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (version == _loadVersion && season == Season) Ranks = ranks;
            });
        }
        catch (Exception) { /* the averages stand without their ranks */ }
    }

    /// <summary>Reads <see cref="Figures"/>, asks NBA.com for newer ones and reads them again. Never faults; offline, what is stored stays.</summary>
    public async Task LoadFiguresAsync()
    {
        var (version, playerId, season) = (_loadVersion, PlayerId, Season);
        if (!HasFigures) return;
        SeasonFigures Read()
        {
            using var db = _openDb();
            return SeasonFigures.Read(db, playerId, season);
        }
        void Show(SeasonFigures figures, bool loading) => _dispatch(() =>
        {
            if (version != _loadVersion || season != Season) return;
            FiguresLoading = loading;
            Figures = figures;
        });
        try
        {
            var stored = await Task.Run(Read).ConfigureAwait(false);
            Show(stored, _feeds is not null && !stored.Stored);
            if (_feeds is null) return;
            await Task.WhenAll(_feeds.EnsureAsync(SeasonFeed.Ratings, season, RegularSeason), _feeds.EnsureAsync(SeasonFeed.Clutch, season, RegularSeason)).ConfigureAwait(false);
            Show(await Task.Run(Read).ConfigureAwait(false), false);
        }
        catch (Exception) { Show(SeasonFigures.None, false); }
    }

    /// <summary>Works out <see cref="Similar"/>. Never faults; without it the page has no such card.</summary>
    public async Task LoadSimilarAsync()
    {
        var (version, playerId, season) = (_loadVersion, PlayerId, Season);
        if (_similar is null || season.Length == 0) return;
        try
        {
            var found = await _similar.FindAsync(playerId, season).ConfigureAwait(false);
            _dispatch(() => { if (version == _loadVersion && season == Season) Similar = found; });
        }
        catch (Exception) { /* an extra: the page does without */ }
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
        var stays = PlayerBreakdown.ByTeam(season).Select(s => (Team: new CareerTeam(s.Key, Abbreviation(s.Key, season.Key)), Games: s.ToList())).ToList();
        return CareerRow(season.Key, stays.Select(s => s.Team).ToList(), season.ToList(), GapsOf(CareerType, season.Key)) with
        {
            ByTeam = stays.Count < 2 ? [] : stays.Select(s => CareerRow(season.Key, [s.Team], s.Games)).ToList(),
        };
    }

    private CareerSeasonRow CareerRow(string season, IReadOnlyList<CareerTeam> teams, IReadOnlyList<PlayerGameRow> games, IReadOnlyList<SeasonGap>? gaps = null)
    {
        var t = StatTotals.From(games, gaps);
        return new CareerSeasonRow(season, teams, t.Games,
            t.Value("PTS", StatView.PerGame), t.Value("REB", StatView.PerGame), t.Value("AST", StatView.PerGame),
            t.FgPct, t.Fg3Pct, t.FtPct, t.TsPct, _league.RelativeTs(games, gaps), PerformanceScore.Average(games.Select(g => g.Score)));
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
                Matchup(g),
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

    /// <summary>Asks NBA.com about the awards when nothing recent is stored. Never faults.</summary>
    public async Task LoadHonoursAsync()
    {
        if (_awards is null) return;
        var (version, playerId) = (_loadVersion, PlayerId);
        try
        {
            var known = await _awards.EnsureAsync(playerId, CancellationToken.None).ConfigureAwait(false);
            IReadOnlyList<Honour>? honours = null;
            if (known)
            {
                using var db = _openDb();
                honours = Honour.From(db.GetAwards(playerId));
            }
            _dispatch(() =>
            {
                if (version != _loadVersion) return;
                HonoursFailed = !known;
                // Nothing new is nothing to draw again.
                if (known && (Honours is null || !Honours.Select(h => (h.Text, h.Seasons.Count)).SequenceEqual(honours!.Select(h => (h.Text, h.Seasons.Count))))) Honours = honours;
            });
        }
        catch (Exception) { /* the stored awards still stand */ }
    }

    private async Task LoadBioQuietlyAsync()
    {
        try { await LoadBioAsync().ConfigureAwait(false); }
        catch (Exception) { /* fire-and-forget must never leave an unobserved exception */ }
    }
}
