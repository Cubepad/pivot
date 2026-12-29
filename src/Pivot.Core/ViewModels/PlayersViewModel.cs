using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>A stat the Players page can rank by.</summary>
public sealed record PlayerRanking(string Stat, string Label);

/// <summary>A position the Players page can be narrowed to.</summary>
/// <param name="Letter">"G", "F" or "C"; null for all of them.</param>
public sealed record PositionChoice(string? Letter, string Label)
{
    public override string ToString() => Label; // what a drop-down shows
}

/// <summary>A team the Players page can be narrowed to; <see cref="PlayersViewModel.AllTeams"/> for all of them.</summary>
public sealed record TeamChoice(int TeamId, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Opens the Players page at one stat of a season, with the player it is about marked: what a stat card on a player's page leads to.</summary>
/// <param name="Rank">The player's place, so that the list is long enough to have them; 0 when they have none.</param>
public sealed record RankingLink(string Stat, string Season, int PlayerId, int Rank = 0, bool Clutch = false)
{
    /// <summary>Null for a stat the Players page doesn't rank by.</summary>
    public static RankingLink? To(string stat, string season, int playerId, int rank = 0, bool clutch = false) =>
        PlayersViewModel.Rankings.Any(r => r.Stat == stat) ? new(stat, season, playerId, rank, clutch) : null;
}

/// <summary>The league's leaders in one season, by any stat. Starts at the top 20 and grows on request.</summary>
public partial class PlayersViewModel : ObservableObject
{
    public const int FirstCount = 20;
    /// <summary>The share of their team's games a regular has played.</summary>
    public const double RegularShare = 0.7;
    private const string AllGames = "Regular season";

    public static IReadOnlyList<PlayerRanking> Rankings { get; } =
    [
        new(StatNames.Score, "Performance score"), new("PTS", "Points"), new("REB", "Rebounds"), new("AST", "Assists"), new("STL", "Steals"),
        new("BLK", "Blocks"), new("FG3M", "Threes made"), new("TS%", "True shooting"), new("FG%", "Field goal %"), new("3P%", "Three-point %"),
        new("FT%", "Free throw %"), new("PLUS_MINUS", "Plus-minus"), new("MIN", "Minutes"),
        new(StatNames.Usage, "Usage"), new(StatNames.OffRating, "Offensive rating"), new(StatNames.DefRating, "Defensive rating"), new(StatNames.NetRating, "Net rating"),
    ];

    public static IReadOnlyList<string> GameTypes { get; } = [AllGames, SeasonTypes.Playoffs];

    /// <summary>Whole games, or only the last five minutes of close ones.</summary>
    public static IReadOnlyList<string> Parts { get; } = ["Whole games", "In the clutch"];

    public static IReadOnlyList<PositionChoice> Positions { get; } = [new(null, "All positions"), new("G", "Guards"), new("F", "Forwards"), new("C", "Centers")];

    public static TeamChoice AllTeams { get; } = new(0, "All teams");

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly AppSettings _settings;
    private readonly SeasonFeedService? _feeds;
    private int _version;

    public PlayersViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action> dispatch, AppSettings settings, SeasonFeedService? feeds = null)
    {
        _feeds = feeds;
        (_openDb, _dispatch, _settings) = (openDb, dispatch, settings);
        SeasonOptions = Seasons.All(today());
        _season = Seasons.Current(today());
    }

    public IReadOnlyList<string> SeasonOptions { get; }

    [ObservableProperty] private string _season;
    [ObservableProperty] private string _gameType = AllGames;
    [ObservableProperty] private bool _clutch;
    [ObservableProperty] private PlayerRanking _ranking = Rankings[0];
    [ObservableProperty] private PositionChoice _position = Positions[0];
    [ObservableProperty] private TeamChoice _team = AllTeams;
    /// <summary>The teams of the season last read, by name, after <see cref="AllTeams"/>.</summary>
    [ObservableProperty] private IReadOnlyList<TeamChoice> _teams = [AllTeams];
    [ObservableProperty] private bool _totals;
    [ObservableProperty] private int _count = FirstCount;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string? _error;
    /// <summary>"Top 20 of 312 players with at least 14 games".</summary>
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private StatQuery? _query;
    [ObservableProperty] private StatResult? _result;

    /// <summary>Hides players who have missed more than 30% of their team's games. Remembered between visits, and left aside for a
    /// <see cref="RankingLink"/>: the places on a player's page count everyone.</summary>
    public bool RegularsOnly
    {
        get => _settings.PlayersRegularsOnly && !_everyone;
        set => (_everyone, _settings.PlayersRegularsOnly) = (false, value);
    }

    private bool _everyone;

    /// <summary>The player to mark in the list; 0 for none.</summary>
    public int Marked { get; private set; }

    /// <summary>A rate can't be added up, so it has no totals.</summary>
    public bool CanTotal => !StatNames.IsRate(Shown.Stat);

    /// <summary>What the season is ranked by: <see cref="Ranking"/>, or points when nobody kept that stat yet.</summary>
    public PlayerRanking Shown => In(Ranking, Season, InClutch);

    /// <summary>NBA.com has clutch stats from 1996-97 on.</summary>
    public bool CanClutch => Season.Length > 0 && SeasonFeedService.Has(SeasonFeed.Clutch, Season);

    public bool InClutch => Clutch && CanClutch;

    internal static PlayerRanking In(PlayerRanking ranking, string season, bool clutch = false) =>
        season.Length > 0 && StatNames.FirstYear(ranking.Stat) > Seasons.StartYear(season) || clutch && (ranking.Stat == StatNames.Score || StatNames.IsRating(ranking.Stat))
            ? Rankings.First(r => r.Stat == "PTS") : ranking;

    public bool CanShowMore => Result is { } r && r.Rows.Count < Math.Min(r.Total, StatQuery.DefaultLimit);

    public bool CanShowFewer => Count > FirstCount && Result is { Rows.Count: > FirstCount };

    /// <summary>Ranks by a column of the table; a column that isn't a ranking does nothing.</summary>
    public Task RankBy(string stat)
    {
        if (Rankings.FirstOrDefault(r => r.Stat == stat) is not { } ranking || ranking == Ranking) return Task.CompletedTask;
        Ranking = ranking;
        return Load();
    }

    /// <summary>20, 50, 100, then as many as a list holds.</summary>
    public Task ShowMore()
    {
        Count = Count < 50 ? 50 : Count < 100 ? 100 : StatQuery.DefaultLimit;
        return Load();
    }

    public Task ShowFewer()
    {
        Count = FirstCount;
        return Load();
    }

    /// <summary>Back to how the page opens; the caller loads. For a page kept between visits.</summary>
    public void Reset()
    {
        (Season, GameType, Ranking) = (SeasonOptions[0], AllGames, Rankings[0]);
        (Totals, Count, Clutch) = (false, FirstCount, false);
        (Position, Team) = (Positions[0], AllTeams);
        (Marked, _everyone) = (0, false);
    }

    /// <summary>The page as a player's stat card opens it; the caller loads.</summary>
    public void Open(RankingLink link)
    {
        Reset();
        Ranking = Rankings.FirstOrDefault(r => r.Stat == link.Stat) ?? Rankings[0];
        if (SeasonOptions.Contains(link.Season)) Season = link.Season;
        Clutch = link.Clutch;
        Count = link.Rank <= FirstCount ? FirstCount : link.Rank <= 50 ? 50 : link.Rank <= 100 ? 100 : StatQuery.DefaultLimit;
        (Marked, _everyone) = (link.PlayerId, true);
    }

    /// <summary>Runs the ranking off the calling thread; the newest request wins. Never faults: failures land in <see cref="Error"/>.</summary>
    public Task Load()
    {
        var version = Interlocked.Increment(ref _version);
        Loading = true;
        Error = null;
        var query = StatQueryParser.WithVolume(new StatQuery
        {
            Show = Totals && CanTotal ? StatShow.Totals : StatShow.Averages, Period = StatPeriod.Season(Season),
            SeasonType = GameType == AllGames ? SeasonTypes.Regular : SeasonTypes.Playoffs, Sort = Shown.Stat, Limit = Count, MinGamesShare = 0.5,
            TeamGamesShare = RegularsOnly ? RegularShare : null, Position = Position.Letter, Clutch = InClutch, Descending = Shown.Stat != StatNames.DefRating,
        });
        var wanted = Team;
        var players = Position.Letter is null ? null : Position.Label.ToLowerInvariant();
        return Task.Run(async () =>
        {
            if (StatFeeds.Of(query) is { } feed && _feeds is not null)
            {
                // What is stored shows while NBA.com is asked for newer figures.
                var due = false;
                try { using var db = _openDb(); due = _feeds.Lacking(db, feed, [query.Period.FirstSeason!], query.SeasonType!).Count > 0; }
                catch (Exception) { /* the reading below says what is wrong */ }
                if (due)
                {
                    var what = feed == SeasonFeed.Clutch ? "clutch stats" : "ratings";
                    _dispatch(() => { if (version == Volatile.Read(ref _version)) Note = $"Getting the {what} of {query.Period.FirstSeason} from NBA.com\u2026"; });
                    Read(final: false);
                    var got = await _feeds.EnsureAsync(feed, query.Period.FirstSeason!, query.SeasonType!).ConfigureAwait(false);
                    Read(final: true, failed: !got);
                    return;
                }
            }
            Read(final: true);
        });

        void Read(bool final, bool failed = false)
        {
            if (version != Volatile.Read(ref _version)) return;
            StatResult? result = null;
            string? error = failed ? "NBA.com didn't answer. Pick the ranking again to retry." : null;
            IReadOnlyList<TeamChoice> teams = [AllTeams];
            var team = AllTeams;
            try
            {
                using var db = _openDb();
                teams = [AllTeams, .. db.GetTeamsInSeason(query.Period.FirstSeason!).Select(t => new TeamChoice(t.TeamId, TeamNames.Display(t))).OrderBy(t => t.Name, StringComparer.Ordinal)];
                // A team keeps its id under another name; one that wasn't there that season gives way to all of them.
                team = teams.FirstOrDefault(t => t.TeamId == wanted.TeamId) ?? AllTeams;
                if (team.TeamId != 0) query = query with { Team = new NamedId(team.TeamId, team.Name) };
                result = StatQueryRunner.Run(db, query);
            }
            catch (Exception ex) { error = ex.Message; }
            _dispatch(() =>
            {
                if (version != Volatile.Read(ref _version)) return;
                if (result is not null && (final || result.Rows.Count > 0))
                {
                    if (!teams.SequenceEqual(Teams)) Teams = teams;
                    Team = team;
                    Query = query;
                    Note = Describe(query, result, players ?? "players");
                    Result = result; // after the query: the page draws the table on this
                }
                if (!final) return;
                Error = error;
                Loading = false;
            });
        }
    }

    private static string Describe(StatQuery query, StatResult result, string players)
    {
        if (result.Rows.Count == 0) return "";
        var top = result.Rows.Count < result.Total ? $"Top {result.Rows.Count} of {result.Total} {players}" : result.Total == 1 ? $"1 {players[..^1]}" : $"{result.Total} {players}";
        var limits = query.Conditions.Select(c => $"{StatNames.Number(c.Stat, c.Value)} {StatNames.Plural(c.Stat)} a game").ToList();
        if (query.TeamGamesShare is { } share) limits.Insert(0, $"{share * 100:0}% of their team's games");
        if (result.MinGames > 1 && (query.Clutch || query.TeamGamesShare is null)) limits.Insert(0, $"{result.MinGames} {(query.Clutch ? "clutch games" : "games")}");
        return limits.Count == 0 ? top : $"{top} with at least {string.Join(" and ", limits)}";
    }
}
