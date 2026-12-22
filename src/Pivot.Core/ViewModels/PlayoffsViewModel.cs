using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Playoffs;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>A player's averages over one series, by performance score.</summary>
public sealed record SeriesPerformer(int PlayerId, string Name, int TeamId, string TeamAbbr, int Games, double Score, double Pts, double Reb, double Ast);

/// <summary>A finished season's champion, who it beat, and the player with the best scores in the Finals.</summary>
/// <param name="Title">Which title this is for the franchise since 1996-97, counting from 1.</param>
public sealed record ChampionRow(string Season, PlayoffTeam Winner, PlayoffTeam Loser, string Score, int Title, SeriesPerformer? Best)
{
    /// <summary>"2012-13", or "2013-14 · 4th title since 1996-97" when it isn't the franchise's first of those.</summary>
    public string SeasonText => Title == 1 ? Season : $"{Season} \u00b7 {Teams.TeamStatText.Ordinal(Title)} title since 1996-97";
}

/// <summary>An NBA Cup final. The Cup is played during the regular season, so it is only a footnote to the champions.</summary>
public sealed record CupRow(string GameId, string Season, int WinnerId, string WinnerAbbr, string WinnerName, string LoserName, string Score)
{
    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() => $"{Season}: {WinnerName} beat the {LoserName} {Score}";
}

/// <summary>The Playoffs screen: a season's bracket with one series opened, the playoff leaders and every champion.</summary>
public partial class PlayoffsViewModel : ObservableObject
{
    public const int LeaderCount = 20;

    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private int _leadersVersion;

    public PlayoffsViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action>? dispatch = null)
    {
        _openDb = openDb;
        _today = today;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Seasons with playoff games, newest first, and this season as a projection once it has standings.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> SeasonOptions { get; set; } = [];
    [ObservableProperty] public partial string Season { get; set; } = "";
    [ObservableProperty] public partial PlayoffBracket? Bracket { get; set; }
    /// <summary>The series whose games and best players are shown; null when none has two teams.</summary>
    [ObservableProperty] public partial PlayoffSeries? Selected { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SeriesPerformer> Performers { get; set; } = [];

    [ObservableProperty] public partial PlayerRanking LeaderRanking { get; set; } = PlayersViewModel.Rankings[0];
    [ObservableProperty] public partial StatQuery? LeadersQuery { get; set; }
    [ObservableProperty] public partial StatResult? Leaders { get; set; }
    [ObservableProperty] public partial bool LeadersLoading { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChampionRow> Champions { get; set; } = [];
    /// <summary>Every NBA Cup final, newest first; read with <see cref="Champions"/>.</summary>
    [ObservableProperty] public partial IReadOnlyList<CupRow> CupWinners { get; set; } = [];
    [ObservableProperty] public partial string? Error { get; set; }

    /// <summary>
    /// Reads the seasons and one bracket on the calling thread (a few milliseconds). Without a season, the newest one with
    /// playoff games. The same series stays open when the season doesn't change.
    /// </summary>
    public void Load(string? season = null)
    {
        Error = null;
        using var db = _openDb();
        var played = db.GetPlayoffSeasons();
        var current = Seasons.Current(_today());
        var options = played.ToList();
        if (!options.Contains(current) && db.GetStandings(current).Count > 0) options.Insert(0, current);
        if (!options.SequenceEqual(SeasonOptions)) SeasonOptions = options;

        var open = season is null || season == Season ? Selected : null;
        Season = season is not null && options.Contains(season) ? season : Season.Length > 0 && options.Contains(Season) && season is null ? Season
            : played.FirstOrDefault() ?? options.FirstOrDefault() ?? "";
        Bracket = Season.Length == 0 ? null : PlayoffBracket.Read(db, Season);
        Select(db, open is null ? Latest(Bracket) : Bracket?.At(open.Round, open.Conference, open.Slot) ?? Latest(Bracket));
    }

    /// <summary>Opens a series: its games and best players.</summary>
    public void Select(int round, string conference, int slot)
    {
        if (Bracket?.At(round, conference, slot) is not { Top: not null, Bottom: not null } series) return;
        using var db = _openDb();
        Select(db, series);
    }

    private void Select(PivotDb db, PlayoffSeries? series)
    {
        Performers = series is null ? [] : Best(db, [.. series.Games.Select(g => g.GameId)], 5);
        Selected = series;
    }

    /// <summary>The series to open first: the Finals, or else the one played most recently.</summary>
    private static PlayoffSeries? Latest(PlayoffBracket? bracket) => bracket?.Series.Where(s => s.Top is not null && s.Bottom is not null)
        .OrderByDescending(s => s.Round).ThenByDescending(s => s.Games.Where(g => g.HomePts is not null).Select(g => g.Date).DefaultIfEmpty().Max()).FirstOrDefault();

    /// <summary>
    /// The best average performance scores over some games, from players who had one in at least half of them, so that one
    /// hot night in a long series doesn't lead.
    /// </summary>
    private static IReadOnlyList<SeriesPerformer> Best(PivotDb db, IReadOnlyList<string> gameIds, int count)
    {
        if (gameIds.Count == 0) return [];
        var names = gameIds.Select((_, i) => "$g" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var score = StatNames.AverageSql(StatNames.Score);
        var rows = db.Query(
            $"SELECT l.player_id, p.name, l.team_id, COALESCE(MAX(t.abbreviation), ''), COUNT(*), {score}, AVG(l.pts), AVG(l.reb), AVG(l.ast) " +
            "FROM player_game_lines l JOIN games g ON g.game_id = l.game_id JOIN players p ON p.player_id = l.player_id " +
            "JOIN score_seasons ss ON ss.season = g.season LEFT JOIN team_seasons t ON t.team_id = l.team_id AND t.season = g.season " +
            $"WHERE l.min > 0 AND l.game_id IN ({string.Join(", ", names)}) GROUP BY l.player_id HAVING {score} IS NOT NULL ORDER BY 6 DESC, 7 DESC, 1",
            names.Zip(gameIds, (n, id) => (n, (object)id)),
            r => new SeriesPerformer(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetInt32(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetDouble(8)));
        var most = rows.Count == 0 ? 0 : rows.Max(r => r.Games);
        return rows.Where(r => 2 * r.Games >= most).Take(count).ToList();
    }

    /// <summary>The season's playoff leaders, off the calling thread; the newest request wins. Never faults.</summary>
    public Task LoadLeaders()
    {
        var version = Interlocked.Increment(ref _leadersVersion);
        LeadersLoading = true;
        var query = StatQueryParser.WithVolume(new StatQuery
        {
            Show = StatShow.Averages, Period = StatPeriod.Season(Season), SeasonType = SeasonTypes.Playoffs, Sort = LeaderRanking.Stat,
            Limit = LeaderCount, MinGamesShare = 0.15, // four games when the champions played 24: a first round is enough
        });
        return Work(db => StatQueryRunner.Run(db, query), result =>
        {
            if (version != Volatile.Read(ref _leadersVersion)) return;
            LeadersQuery = query;
            Leaders = result ?? Leaders; // after the query: the page draws the table on this
            LeadersLoading = false;
        });
    }

    /// <summary>Every finished season's champion and the NBA Cup winners, newest first, off the calling thread. Never faults.</summary>
    public Task LoadChampions() => Work(db => new Winners(ReadChampions(db), ReadCupWinners(db)), rows =>
    {
        CupWinners = rows?.Cup ?? CupWinners;
        Champions = rows?.Champions ?? Champions;
    });

    private sealed record Winners(IReadOnlyList<ChampionRow> Champions, IReadOnlyList<CupRow> Cup);

    private static List<CupRow> ReadCupWinners(PivotDb db) => db.GetCupFinals().Select(g =>
    {
        var home = g.HomePts > g.AwayPts;
        string Name(int id, string name) => db.GetTeamSeason(id, g.Season) is { } t ? TeamNames.Display(t) : name;
        var (homeName, awayName) = (Name(g.HomeTeamId, g.HomeName), Name(g.AwayTeamId, g.AwayName));
        return new CupRow(g.GameId, g.Season, home ? g.HomeTeamId : g.AwayTeamId, home ? g.HomeAbbr : g.AwayAbbr, home ? homeName : awayName,
            home ? awayName : homeName, home ? $"{g.HomePts}\u2013{g.AwayPts}" : $"{g.AwayPts}\u2013{g.HomePts}");
    }).ToList();

    private static IReadOnlyList<ChampionRow> ReadChampions(PivotDb db)
    {
        var titles = new Dictionary<int, int>();
        var rows = new List<ChampionRow>();
        foreach (var season in db.GetPlayoffSeasons().Reverse())
        {
            if (PlayoffBracket.Read(db, season)?.Final is not { Winner: { } winner, Loser: { } loser } final) continue;
            titles[winner.TeamId] = titles.GetValueOrDefault(winner.TeamId) + 1;
            rows.Add(new ChampionRow(season, winner, loser, $"{Math.Max(final.TopWins, final.BottomWins)}\u2013{Math.Min(final.TopWins, final.BottomWins)}",
                titles[winner.TeamId], Best(db, [.. final.Games.Select(g => g.GameId)], 1).FirstOrDefault()));
        }
        rows.Reverse();
        return rows;
    }

    private Task Work<T>(Func<PivotDb, T> read, Action<T?> show) where T : class => Task.Run(() =>
    {
        T? result = null;
        string? error = null;
        try
        {
            using var db = _openDb();
            result = read(db);
        }
        catch (Exception ex) { error = ex.Message; }
        _dispatch(() =>
        {
            if (error is not null) Error = error;
            show(result);
        });
    });
}
