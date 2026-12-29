using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Injuries;
using Pivot.Core.Live;
using Pivot.Core.Scores;
using Pivot.Core.Shots;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>One player (or the totals) in a box score. Min reads like "34" and is empty for the totals, Fg like "9-17", PlusMinus like "+7" or "−3".</summary>
/// <param name="OnCourt">Playing right now, in a game that is on.</param>
public record BoxRow(int PlayerId, string Name, string Position, string Min, int Pts, int? Reb, int? Ast, int? Stl, int? Blk,
    int? Tov, int? Pf, string Fg, string Fg3, string Ft, string PlusMinus, double? Score = null, PlayerGameLine? Line = null, double? Ts = null, bool OnCourt = false);

/// <summary>One team's box score. Without known starters everyone is in <see cref="Starters"/>, by minutes.</summary>
public record BoxTeam(int TeamId, string Abbr, string Name, bool IsHome, IReadOnlyList<BoxRow> Starters,
    IReadOnlyList<BoxRow> Bench, bool StartersKnown, BoxRow Totals);

/// <summary>
/// A game's page: box score from SQLite, then starters and game flow fetched (or cached) in the background. A game
/// without both scores (scheduled, live, or final but not synced yet) fetches nothing from NBA.com, so the play-by-play cache
/// is never marked unavailable before the game is played. While it is on, <see cref="FollowAsync"/> shows ESPN's box score.
/// </summary>
public partial class GameViewModel : ObservableObject
{
    public const string BeforePlayByPlay = "Play-by-play starts with the 1996-97 season, so this game has no game flow";
    public const string OfflineMessage = "Game flow needs a connection the first time you open a game";
    public const string UnavailableMessage = "Play-by-play isn't available for this game";
    public const string NoBoxScoreMessage = "The box score and game flow appear once the game is final and synced";
    public const string NoAnswer = "Couldn't get the box score from ESPN. Pivot keeps trying while this page is open.";
    public const string BeforeTipOff = "The box score and game flow appear when the game starts";

    public const string PlaysOffline = "The plays need a connection the first time you open a game";
    public const string PlaysFailed = "Couldn't get the plays from NBA.com. Open the game again to retry.";

    private const int TopCount = 3;

    private readonly Func<PivotDb> _openDb;
    private readonly GameDetailsService _details;
    private readonly Action<Action> _dispatch;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private IReadOnlyList<BoxLine> _box = [];
    private readonly HashSet<int> _onCourt = [];
    private IReadOnlyDictionary<int, TeamGameLine> _teamLines = new Dictionary<int, TeamGameLine>();
    private readonly LiveScores? _live;
    private readonly LiveBoxFeed? _feed;
    private readonly InjuryService? _injuries;
    private readonly TvListings? _tv;
    private readonly WinChanceService? _chances;
    private readonly RotationService? _rotations;
    private Dictionary<string, List<(int PlayerId, string Name, int TeamId)>>? _names;
    private int _loadVersion;

    [ObservableProperty]
    public partial GameSummary? Game { get; set; }

    /// <summary>The live score of a game without a result; null otherwise. Set before <see cref="SubText"/>.</summary>
    [ObservableProperty]
    public partial LiveGame? Live { get; set; }

    /// <summary>Where a live box score comes from and how old it is; empty without one.</summary>
    [ObservableProperty]
    public partial string LiveNote { get; set; } = "";

    /// <summary>The shots so far of a game that is on, or of one whose result isn't in yet; null otherwise. Set before <see cref="Teams"/>.</summary>
    public ShotChart? LiveShots { get; private set; }

    /// <summary>The live box score stopped being updated.</summary>
    [ObservableProperty]
    public partial bool LiveIsStale { get; set; }

    [ObservableProperty]
    public partial bool NotFound { get; set; }

    [ObservableProperty]
    public partial string HeaderText { get; set; } = "";

    [ObservableProperty]
    public partial string SubText { get; set; } = "";

    /// <summary>Only where the game stands, the last part of <see cref="SubText"/>: "Final/OT", "Q3 4:21" or the tip-off time. Set before it.</summary>
    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>What makes the game special ("First Round · Game 3 · BOS leads 2–1"); empty for an ordinary game.</summary>
    [ObservableProperty]
    public partial string LabelText { get; set; } = "";

    /// <summary>Where it is played ("TD Garden, Boston"); empty when unknown.</summary>
    [ObservableProperty]
    public partial string Arena { get; set; } = "";

    /// <summary>Both teams before a game that hasn't started; null once it has, and until the preview is worked out.</summary>
    [ObservableProperty]
    public partial MatchupPreview? Preview { get; set; }

    /// <summary>Who shows a game that hasn't started ("NBA TV · MNMT (WAS)"); empty when unknown.</summary>
    [ObservableProperty]
    public partial string Tv { get; set; } = "";

    /// <summary>Away first, then home.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<BoxTeam> Teams { get; set; } = [];

    /// <summary>How the teams compare in shooting, rebounds and so on; empty until there is something to compare.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameTeamStat> TeamStats { get; set; } = [];

    /// <summary>Each team's top three scorers, away first; empty until the game is played.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<IReadOnlyList<TopPlayer>> TopPlayers { get; set; } = [];

    [ObservableProperty]
    public partial GameFlow? Flow { get; set; }

    [ObservableProperty]
    public partial FlowSummary? Summary { get; set; }

    /// <summary>The chance of winning through the game, so far in one that is on; null while it isn't known.</summary>
    [ObservableProperty]
    public partial WinChances? Chances { get; set; }

    /// <summary>How exciting a finished game was, from 1 to 99 (<see cref="Games.Excitement"/>); null when that isn't known.</summary>
    public int? Excitement => Game is { } game && IsFinal(game) && Chances is { } c ? Games.Excitement.Score(c.Swing) : null;

    /// <summary>Who was on the court when, in a finished game; null until NBA.com has answered, empty when it has nothing.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Stint>? Stints { get; set; }

    [ObservableProperty]
    public partial bool StintsLoading { get; set; }

    [ObservableProperty]
    public partial bool FlowLoading { get; set; }

    [ObservableProperty]
    public partial string? FlowMessage { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> RunLabels { get; set; } = [];

    /// <summary>Every play in game order; empty while loading and for a game without any.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GamePlay> Plays { get; set; } = [];

    [ObservableProperty]
    public partial bool PlaysLoading { get; set; }

    /// <summary>Why there are no plays, where there should be; null otherwise.</summary>
    [ObservableProperty]
    public partial string? PlaysMessage { get; set; }

    /// <summary>The most recent <see cref="Load"/>'s background work; lets tests (and callers) wait for it. Never faults.</summary>
    public Task? LastLoad { get; private set; }

    public GameViewModel(Func<PivotDb> openDb, GameDetailsService details, Action<Action>? dispatch = null,
        TimeZoneInfo? zone = null, CultureInfo? culture = null, LiveScores? live = null, LiveBoxFeed? feed = null,
        InjuryService? injuries = null, TvListings? tv = null, WinChanceService? chances = null, RotationService? rotations = null)
    {
        _chances = chances;
        _rotations = rotations;
        _injuries = injuries;
        _tv = tv;
        _feed = feed;
        _live = live;
        _openDb = openDb;
        _details = details;
        _dispatch = dispatch ?? (a => a());
        _zone = zone ?? TimeZoneInfo.Local;
        _culture = culture ?? CultureInfo.CurrentCulture;
    }

    /// <summary>Builds the box score from SQLite now, then loads starters and flow. An unknown id sets <see cref="NotFound"/> and fetches nothing.</summary>
    public void Load(string gameId)
    {
        var version = ++_loadVersion;
        if (gameId != Game?.GameId) _feed?.Clear();
        _shown = null;
        _onCourt.Clear();
        LiveShots = null;
        Flow = null;
        Summary = null;
        FlowMessage = null;
        RunLabels = [];
        Plays = [];
        PlaysMessage = null;
        PlaysLoading = false;
        (Chances, Stints, StintsLoading) = (null, null, false);
        if (gameId != Game?.GameId) (Preview, Tv) = (null, "");

        GameSummary? game;
        List<BoxLine> box = [];
        Dictionary<int, TeamGameLine> teamLines = new();
        GameLabel? label = null;
        using (var db = _openDb())
        {
            game = db.GetGame(gameId);
            if (game != null)
            {
                box = db.GetBoxScore(gameId).ToList();
                label = GameLabels.For(db, game);
                foreach (var id in new[] { game.AwayTeamId, game.HomeTeamId })
                    if (db.GetTeamLine(gameId, id) is { } line) teamLines[id] = line;
            }
        }

        LabelText = label?.Text ?? "";
        Arena = ArenaText.For(game?.Arena, game?.ArenaCity);
        Live = FindLive(game);
        Game = game;
        TopPlayers = game == null || !IsFinal(game) ? []
            : [GameLeaders.Top(box, game.AwayTeamId, TopCount), GameLeaders.Top(box, game.HomeTeamId, TopCount)];
        NotFound = game == null;
        if (game == null)
        {
            _box = [];
            _teamLines = teamLines;
            Teams = [];
            TeamStats = [];
            HeaderText = "";
            (Status, SubText) = ("", "");
            FlowLoading = false;
            LastLoad = Task.CompletedTask;
            return;
        }

        _box = box;
        _teamLines = teamLines;
        HeaderText = Header(game);
        ShowStatus(game, null);
        if (!IsFinal(game))
        {
            // Nothing to fetch yet: a box score or play-by-play request now would only find nothing.
            ShowBox(game);
            LastLoad = CanPreview(game) ? LoadPreviewAsync(game, version) : Task.CompletedTask;
            return;
        }
        (Preview, Tv) = (null, "");
        (LiveNote, LiveIsStale) = ("", false);
        Teams = BuildTeams(game, []);
        TeamStats = CompareTeams(game);
        FlowLoading = true;
        PlaysLoading = Seasons.HasPlayByPlay(game.Season);
        StintsLoading = _rotations is not null && Seasons.HasPlayByPlay(game.Season);
        LastLoad = Task.WhenAll(LoadDetailsAsync(game, version), LoadChancesAsync(game, version));
    }

    private async Task LoadChancesAsync(GameSummary game, int version)
    {
        if (_chances is null) return;
        try
        {
            if (await _chances.GetAsync(game.GameId).ConfigureAwait(false) is not { } chances) return;
            _dispatch(() => { if (version == _loadVersion) Chances = chances; });
        }
        catch (Exception) { /* a dispatcher that is shutting down */ }
    }

    private async Task LoadStintsAsync(GameSummary game, int version, bool reachable)
    {
        if (_rotations is null || !Seasons.HasPlayByPlay(game.Season)) return;
        var stints = reachable ? await _rotations.GetAsync(game.GameId).ConfigureAwait(false) : null;
        _dispatch(() =>
        {
            if (version != _loadVersion) return;
            Stints = stints;
            StintsLoading = false;
        });
    }

    private bool CanPreview(GameSummary game) => Live is null && !IsFinal(game) && game.Status is not (GameStatus.Final or GameStatus.Postponed) && game.AwayTeamId > 0 && game.HomeTeamId > 0;

    private async Task LoadPreviewAsync(GameSummary game, int version)
    {
        void Post(Action change) => _dispatch(() =>
        {
            if (version == _loadVersion && CanPreview(game)) change();
        });
        try
        {
            var preview = await Task.Run(() =>
            {
                using var db = _openDb();
                return MatchupPreviews.Build(db, game, _injuries, _culture);
            }).ConfigureAwait(false);
            Post(() => Preview = preview);
            if (_tv is null) return;
            var text = TvListings.Text(await _tv.ForAsync(game.Date, game.AwayTeamId, game.HomeTeamId).ConfigureAwait(false), id => id == game.HomeTeamId ? game.HomeAbbr : game.AwayAbbr);
            Post(() => Tv = text);
        }
        catch (Exception) { /* the page then says when the box score comes, as it does for a postponed game */ }
    }

    /// <summary>Works the preview out again; the page calls this when a new list of injuries has come.</summary>
    public void RefreshPreview()
    {
        if (Game is { } game && CanPreview(game)) LastLoad = LoadPreviewAsync(game, _loadVersion);
    }

    /// <summary>The scoreboard's score, or the box score's, which is asked for more often.</summary>
    private LiveGame? FindLive(GameSummary? game)
    {
        if (game == null || IsFinal(game)) return null;
        var live = _live?.Games.GetValueOrDefault(game.GameId);
        if (_live is { IsOn: false } || _feed?.Box is not { Score: var s } || live is not null && _feed.IsStale) return live;
        var swapped = s.HomeTeamId != game.HomeTeamId; // the two sources can disagree on who is at home on a neutral court
        return new LiveGame(game.GameId, s.IsFinal, swapped ? s.HomePts : s.AwayPts, swapped ? s.AwayPts : s.HomePts, s.Text, s.EventId);
    }

    /// <summary>Asks for the box score of a game that is on, if it is time to. The page calls this every <see cref="LiveBoxFeed.Interval"/>
    /// while it is on screen.</summary>
    public async Task FollowAsync()
    {
        if (_feed == null || Game is not { } game || IsFinal(game) || _live is not { IsOn: true } || Live is not { } live) return;
        await _feed.TickAsync(live.EventId);
        if (Game?.GameId == game.GameId) ShowLive(); // also without an answer: the note says how old the last one is
    }

    /// <summary>The live box score, or that there is none yet.</summary>
    private void ShowBox(GameSummary game)
    {
        if (_live is { IsOn: false }) _feed?.Clear();
        if (_feed?.Box is not { } box)
        {
            _box = [];
            LiveShots = null;
            Teams = [];
            TeamStats = [];
            TopPlayers = [];
            Summary = null;
            Flow = null;
            RunLabels = [];
            Plays = [];
            Chances = null;
            (LiveNote, LiveIsStale) = ("", false);
            var follows = _feed != null && _live is { IsOn: true };
            // A game that is on: its first box score is on the way.
            var waiting = follows && Live != null && !_feed!.HasAsked;
            FlowMessage = waiting ? null : !follows ? NoBoxScoreMessage : Live != null && _feed!.HasFailed ? NoAnswer : BeforeTipOff;
            FlowLoading = waiting;
            PlaysLoading = waiting;
            return;
        }
        FlowLoading = false;
        PlaysLoading = false;
        LiveIsStale = _feed.IsStale;
        var at = TimeZoneInfo.ConvertTime(_feed.AnsweredAt, _zone).ToString("T", _culture);
        LiveNote = LiveIsStale ? $"Out of date: ESPN hasn't answered since {at}"
            : box.Score.IsFinal ? "Final box score from ESPN. NBA.com's follows in a few minutes and settles the performance scores."
            : $"Live from ESPN, updated {at}";
        if (ReferenceEquals(box, _shown) && Teams.Count > 0) return;
        _shown = box;
        _onCourt.Clear();

        var stranger = 0;
        var lines = new List<BoxLine>();
        var starters = new List<StarterInfo>();
        var ids = new Dictionary<string, int>();
        foreach (var p in box.Players)
        {
            // Someone Pivot doesn't know yet is listed under an id of their own, below zero.
            var (id, name) = Who(game, p) ?? (--stranger, p.Name);
            lines.Add(new BoxLine(p.Line with { GameId = game.GameId, PlayerId = id }, name));
            ids[p.Id] = id;
            if (p.OnCourt) _onCourt.Add(id);
            starters.Add(new StarterInfo(id, p.Line.TeamId, p.Starter, p.Position));
        }
        // Their performance scores so far; the stored ones, worked out from NBA.com's box score, replace them after the game.
        var minutes = box.Score.IsFinal ? 48 : (box.Flow?.Until ?? 0) / 60.0;
        var scores = PerformanceScore.SoFar(lines.Select(l => l.Line).ToList(), minutes);
        lines = lines.Select(l => scores.TryGetValue(l.Line.PlayerId, out var score) ? l with { Score = score } : l).ToList();
        _box = lines;
        // Someone who has only just come on is in the plays before the box score: their shot waits for it.
        var shots = box.Shots.Where(s => ids.ContainsKey(s.PlayerId)).Select(s => s.Shot with { PlayerId = ids[s.PlayerId] }).ToList();
        if (LiveShots is null || !LiveShots.Shots.SequenceEqual(shots)) LiveShots = new ShotChart(shots, new Dictionary<ShotZone, ZoneCount>());
        if (CompareTeams(game) is var stats && !stats.SequenceEqual(TeamStats)) TeamStats = stats;
        TopPlayers = [GameLeaders.Top(lines, game.AwayTeamId, TopCount), GameLeaders.Top(lines, game.HomeTeamId, TopCount)];
        var flow = box.Flow;
        var swapped = box.Score.HomeTeamId != game.HomeTeamId;
        var plays = box.Plays.Select(p => p.Play with
        {
            Players = p.PlayerIds.Where(ids.ContainsKey).Select(id => ids[id]).ToArray(),
            Home = swapped ? p.Play.Away : p.Play.Home, Away = swapped ? p.Play.Home : p.Play.Away,
        }).ToList();
        if (!plays.SequenceEqual(Plays)) Plays = plays;
        if (flow != null && swapped)
            flow = flow with { Points = flow.Points.Select(p => p with { Home = p.Away, Away = p.Home }).ToList() };
        Flow = flow;
        Chances = swapped ? box.Chances?.Swapped() : box.Chances;
        Summary = flow == null ? null : GameAnalysis.Summarize(flow);
        FlowMessage = flow == null ? "The game flow starts with the first basket" : null;
        RunLabels = flow == null ? [] : Summary!.Runs.Select(r => RunLabel(game, flow, r)).ToList();
        // Last, as in LoadDetailsAsync: the page takes it as the sign that all of it is there, and goes back to where it was scrolled.
        Teams = BuildTeams(game, starters);
    }

    private LiveBox? _shown;

    /// <summary>Pivot's player for ESPN's, by name; the team decides between two of the same name.</summary>
    private (int Id, string Name)? Who(GameSummary game, LivePlayer player)
    {
        if (_names == null)
        {
            using var db = _openDb();
            _names = db.GetCurrentPlayers(Seasons.StartYear(game.Season)).GroupBy(p => EspnSummary.NameKey(p.Name)).ToDictionary(g => g.Key, g => g.ToList());
        }
        if (!_names.TryGetValue(EspnSummary.NameKey(player.Name), out var same)) return null;
        var mine = same.Count == 1 ? same : same.Where(p => p.TeamId == player.Line.TeamId).ToList();
        return mine.Count == 1 ? (mine[0].PlayerId, mine[0].Name) : null;
    }

    /// <summary>Takes over the current live score; the page calls this when they change.</summary>
    public void ShowLive()
    {
        if (Game is not { } game || IsFinal(game)) return;
        Live = FindLive(game);
        if (Live is not null) (Preview, Tv) = (null, ""); // it has started
        HeaderText = Header(game);
        ShowStatus(game, null);
        ShowBox(game);
    }

    /// <summary>After a sync: loads the game again if it had no result, so a finished one gets its box score.</summary>
    public void Refresh()
    {
        if (Game is { } game && !IsFinal(game)) Load(game.GameId);
    }

    private async Task LoadDetailsAsync(GameSummary game, int version)
    {
        GameDetails? details = null;
        try { details = await _details.GetAsync(game.GameId, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception) { /* the service doesn't throw for us; stay safe anyway */ }
        try
        {
            _dispatch(() =>
            {
                if (version != _loadVersion) return;
                Apply(game, details);
                if (details is not { Flow: not null }) PlaysLoading = false; // the game flow's message says why
            });
            if (details is not { Flow: not null } || !Seasons.HasPlayByPlay(game.Season))
            {
                await LoadStintsAsync(game, version, details is { FlowUnavailable: true }).ConfigureAwait(false);
                return;
            }
            var plays = await _details.GetPlaysAsync(game.GameId).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (version != _loadVersion) return;
                PlaysMessage = plays.Plays is not null ? null : plays.Offline ? PlaysOffline : PlaysFailed;
                Plays = plays.Plays ?? [];
                PlaysLoading = false;
            });
            await LoadStintsAsync(game, version, !plays.Offline).ConfigureAwait(false);
        }
        catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
    }

    private void Apply(GameSummary game, GameDetails? details)
    {
        FlowLoading = false;
        if (details == null)
        {
            FlowMessage = OfflineMessage;
            return;
        }
        Flow = details.Flow;
        Summary = details.Flow == null ? null : GameAnalysis.Summarize(details.Flow);
        FlowMessage = details.Flow != null ? null
            : !Seasons.HasPlayByPlay(game.Season) ? BeforePlayByPlay
            : details.FlowUnavailable ? UnavailableMessage
            : OfflineMessage;
        RunLabels = details.Flow == null || Summary == null ? [] : Summary.Runs.Select(r => RunLabel(game, details.Flow, r)).ToList();
        Teams = BuildTeams(game, details.Starters);
        ShowStatus(game, details.Flow);
    }

    private static string RunLabel(GameSummary game, GameFlow flow, Run run)
    {
        var abbr = run.Home ? game.HomeAbbr : game.AwayAbbr;
        var index = Math.Clamp(run.StartIndex, 0, flow.Points.Count - 1);
        // StartIndex is the point before the run's first score; the first scoring point is the next one.
        var first = flow.Points[Math.Min(index + 1, flow.Points.Count - 1)];
        return $"{abbr} {run.Points}\u20130 run \u00b7 {Clock.PeriodLabel(first.Period)}";
    }

    private static bool IsFinal(GameSummary g) => GameStatusText.Played(g);

    private string Header(GameSummary g) =>
        IsFinal(g) ? $"{g.AwayAbbr} {g.AwayPts} \u2013 {g.HomeAbbr} {g.HomePts}"
        : Live is { } live ? $"{g.AwayAbbr} {live.AwayPts} \u2013 {g.HomeAbbr} {live.HomePts}" : $"{g.AwayAbbr} \u2013 {g.HomeAbbr}";

    private void ShowStatus(GameSummary g, GameFlow? flow)
    {
        Status = !IsFinal(g) ? Live?.Text ?? GameStatusText.Unplayed(g, _zone, _culture)
            : flow is not { Periods: > 4 } ? "Final" : flow.Periods == 5 ? "Final/OT" : $"Final/{flow.Periods - 4}OT";
        var text = $"{g.Date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture)}";
        if (g.SeasonType != SeasonTypes.Cup) text += $" \u00b7 {g.SeasonType}"; // the label above already names the Cup
        SubText = $"{text} \u00b7 {Status}";
    }

    private IReadOnlyList<GameTeamStat> CompareTeams(GameSummary game)
    {
        TeamGameLine Of(int teamId, bool isHome) => _teamLines.GetValueOrDefault(teamId)
            ?? GameTeamStats.Sum(game.GameId, teamId, isHome, _box.Where(b => b.Line.TeamId == teamId).Select(b => b.Line).ToList());
        return GameTeamStats.Compare(Of(game.AwayTeamId, false), Of(game.HomeTeamId, true));
    }

    private IReadOnlyList<BoxTeam> BuildTeams(GameSummary game, IReadOnlyList<StarterInfo> starters)
    {
        return
        [
            BuildTeam(game.AwayTeamId, game.AwayAbbr, game.AwayName, false, starters),
            BuildTeam(game.HomeTeamId, game.HomeAbbr, game.HomeName, true, starters),
        ];
    }

    private BoxTeam BuildTeam(int teamId, string abbr, string name, bool isHome, IReadOnlyList<StarterInfo> starters)
    {
        var lines = _box.Where(b => b.Line.TeamId == teamId).ToList();
        var mine = starters.Where(s => s.TeamId == teamId).ToList();
        var startersKnown = mine.Any(s => s.Starter);
        var position = mine.GroupBy(s => s.PlayerId).ToDictionary(g => g.Key, g => g.First().Position);
        var starterIds = mine.Where(s => s.Starter).Select(s => s.PlayerId).ToHashSet();

        BoxRow Row(BoxLine b) => ToRow(b, position.GetValueOrDefault(b.Line.PlayerId) ?? "");

        IReadOnlyList<BoxRow> first, bench;
        if (startersKnown)
        {
            first = lines.Where(b => starterIds.Contains(b.Line.PlayerId))
                .OrderBy(b => PositionRank(position.GetValueOrDefault(b.Line.PlayerId)))
                .ThenByDescending(b => b.Line.Min)
                .Select(Row).ToList();
            bench = lines.Where(b => !starterIds.Contains(b.Line.PlayerId))
                .OrderByDescending(b => b.Line.Min)
                .Select(Row).ToList();
        }
        else
        {
            first = lines.OrderByDescending(b => b.Line.Min).ThenByDescending(b => b.Line.Pts).Select(Row).ToList();
            bench = [];
        }
        return new BoxTeam(teamId, abbr, name, isHome, first, bench, startersKnown, Totals(teamId, lines));
    }

    private static int PositionRank(string? position) => position is { Length: > 0 } ? char.ToUpperInvariant(position[0]) switch
    {
        'G' => 0,
        'F' => 1,
        'C' => 2,
        _ => 3,
    } : 3;

    private BoxRow Totals(int teamId, List<BoxLine> lines)
    {
        // No minutes: both teams play the same, and rounded ones don't add up to them.
        const string minutes = "";
        var live = Game is { } game && !IsFinal(game);
        if (_teamLines.TryGetValue(teamId, out var t))
            return new BoxRow(0, "Totals", "", minutes, t.Pts, t.Reb, t.Ast, t.Stl, t.Blk, t.Tov, t.Pf,
                Shots(t.Fgm, t.Fga), Shots(t.Fg3m, t.Fg3a), Shots(t.Ftm, t.Fta), PlusMinus(t.PlusMinus),
                Ts: StatTotals.Ts(t.Pts, t.Fga, t.Fta));
        // A total needs the number from every player.
        double? Sum(Func<PlayerGameLine, double?> stat) => lines.All(b => stat(b.Line) is not null) ? lines.Sum(b => stat(b.Line)) : null;
        int? Total(Func<PlayerGameLine, int?> stat) => (int?)Sum(l => stat(l));
        return new BoxRow(0, "Totals", "", minutes, lines.Sum(b => b.Line.Pts), Total(l => l.Reb), Total(l => l.Ast),
            Total(l => l.Stl), Total(l => l.Blk), Total(l => l.Tov), Total(l => l.Pf),
            Shots(Total(l => l.Fgm), Total(l => l.Fga)), Shots(Total(l => l.Fg3m), Total(l => l.Fg3a)),
            Shots(Total(l => l.Ftm), Total(l => l.Fta)), live ? StatFormat.Missing : PlusMinus(Total(l => l.PlusMinus)),
            Ts: StatTotals.Ts(lines.Sum(b => b.Line.Pts), Total(l => l.Fga), Total(l => l.Fta)));
    }

    private BoxRow ToRow(BoxLine b, string position)
    {
        var l = b.Line;
        return new BoxRow(l.PlayerId, b.Name, position, StatFormat.Minutes(l.Min), l.Pts, l.Reb, l.Ast, l.Stl, l.Blk, l.Tov, l.Pf,
            Shots(l.Fgm, l.Fga), Shots(l.Fg3m, l.Fg3a), Shots(l.Ftm, l.Fta), PlusMinus(l.PlusMinus), b.Score, l,
            StatTotals.Ts(l.Pts, l.Fga, l.Fta), _onCourt.Contains(l.PlayerId));
    }

    /// <summary>"8-15", or only "8" when the tries weren't recorded.</summary>
    private static string Shots(int? made, int? attempted) => made is null ? StatFormat.Missing : attempted is null ? $"{made}" : $"{made}-{attempted}";

    private static string PlusMinus(int? value) =>
        value is null ? StatFormat.Missing : value > 0 ? $"+{value}" : value < 0 ? $"\u2212{-value}" : "0";
}
