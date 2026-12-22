using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.ViewModels;

/// <summary>A stat the Players page can rank by.</summary>
public sealed record PlayerRanking(string Stat, string Label);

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
    ];

    public static IReadOnlyList<string> GameTypes { get; } = [AllGames, SeasonTypes.Playoffs];

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly AppSettings _settings;
    private int _version;

    public PlayersViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action> dispatch, AppSettings settings)
    {
        (_openDb, _dispatch, _settings) = (openDb, dispatch, settings);
        SeasonOptions = Seasons.All(today());
        _season = Seasons.Current(today());
    }

    public IReadOnlyList<string> SeasonOptions { get; }

    [ObservableProperty] private string _season;
    [ObservableProperty] private string _gameType = AllGames;
    [ObservableProperty] private PlayerRanking _ranking = Rankings[0];
    [ObservableProperty] private bool _totals;
    [ObservableProperty] private int _count = FirstCount;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string? _error;
    /// <summary>"Top 20 of 312 players with at least 14 games".</summary>
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private StatQuery? _query;
    [ObservableProperty] private StatResult? _result;

    /// <summary>Hides players who have missed more than 30% of their team's games. Remembered between visits.</summary>
    public bool RegularsOnly { get => _settings.PlayersRegularsOnly; set => _settings.PlayersRegularsOnly = value; }

    /// <summary>A rate can't be added up, so it has no totals.</summary>
    public bool CanTotal => !StatNames.IsRate(Shown.Stat);

    /// <summary>What the season is ranked by: <see cref="Ranking"/>, or points when nobody kept that stat yet.</summary>
    public PlayerRanking Shown => In(Ranking, Season);

    internal static PlayerRanking In(PlayerRanking ranking, string season) =>
        season.Length > 0 && StatNames.FirstYear(ranking.Stat) > Seasons.StartYear(season) ? Rankings.First(r => r.Stat == "PTS") : ranking;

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
        (Totals, Count) = (false, FirstCount);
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
            TeamGamesShare = RegularsOnly ? RegularShare : null,
        });
        return Task.Run(() =>
        {
            StatResult? result = null;
            string? error = null;
            try
            {
                using var db = _openDb();
                result = StatQueryRunner.Run(db, query);
            }
            catch (Exception ex) { error = ex.Message; }
            _dispatch(() =>
            {
                if (version != Volatile.Read(ref _version)) return;
                if (result is not null)
                {
                    Query = query;
                    Note = Describe(query, result);
                    Result = result; // after the query: the page draws the table on this
                }
                Error = error;
                Loading = false;
            });
        });
    }

    private static string Describe(StatQuery query, StatResult result)
    {
        if (result.Rows.Count == 0) return "";
        var top = result.Rows.Count < result.Total ? $"Top {result.Rows.Count} of {result.Total} players" : result.Total == 1 ? "1 player" : $"{result.Total} players";
        var limits = query.Conditions.Select(c => $"{StatNames.Number(c.Stat, c.Value)} {StatNames.Plural(c.Stat)} a game").ToList();
        if (query.TeamGamesShare is { } share) limits.Insert(0, $"{share * 100:0}% of their team's games");
        else if (result.MinGames > 1) limits.Insert(0, $"{result.MinGames} games");
        return limits.Count == 0 ? top : $"{top} with at least {string.Join(" and ", limits)}";
    }
}
