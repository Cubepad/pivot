using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Playoffs;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>A player's averages over one series, by performance score, or by points before 1983-84 when there is none.</summary>
/// <param name="Reb">Null when most of the games lack it, like <paramref name="Ast"/>.</param>
public sealed record SeriesPerformer(int PlayerId, string Name, int TeamId, string TeamAbbr, int Games, double? Score, double Pts, double? Reb, double? Ast);

/// <summary>A finished season's champion, who it beat, and the player with the best scores in the Finals.</summary>
/// <param name="Title">Which title this is for the franchise, counting from 1.</param>
/// <param name="Since">The first season counted from, while the ones before it aren't downloaded yet; else empty.</param>
public sealed record ChampionRow(string Season, PlayoffTeam Winner, PlayoffTeam Loser, string Score, int Title, SeriesPerformer? Best, string Since = "")
{
    /// <summary>"2012-13", or "2013-14 · 5th title" when it isn't the franchise's first.</summary>
    public string SeasonText => Title == 1 ? Season : $"{Season} \u00b7 {Teams.TeamStatText.Ordinal(Title)} title{(Since.Length > 0 ? " since " + Since : "")}";
}

/// <summary>A team in the ranking by championships.</summary>
/// <param name="Rank">Teams with as many titles share a place.</param>
/// <param name="Season">The season whose name and logo it goes by: the newest it played.</param>
/// <param name="Finals">Times it reached the NBA Finals.</param>
/// <param name="Years">"1949, 1950, 1952–1954": the years the titles were won in.</param>
/// <param name="Detail">"5 as the Minneapolis Lakers", or that the team is gone; else empty.</param>
public sealed record TitleRow(int Rank, int TeamId, string Season, string Abbr, string Name, int Titles, int Finals, string Years, string Detail)
{
    public string RankText => Titles == 0 ? "\u2013" : Rank.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public bool HasYears => Years.Length > 0;
    /// <summary>"1947, 1956 · 2 as the Philadelphia Warriors".</summary>
    public string YearsLine => Detail.Length > 0 ? $"{Years} \u00b7 {Detail}" : Years;
    public string FinalsText => Finals == 0 ? "Never in the Finals" : $"{Finals} Finals";

    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() => $"{Name}: {(Titles == 0 ? "no championships" : Titles == 1 ? "1 championship" : $"{Titles} championships")}, "
        + (Finals == 0 ? "never in the Finals" : $"{Finals} Finals") + (Years.Length > 0 ? $", won in {Years}" : "") + (Detail.Length > 0 ? $", {Detail}" : "");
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
    /// <summary><see cref="LeaderRanking"/>, or points in a season without that stat.</summary>
    public PlayerRanking ShownRanking => PlayersViewModel.In(LeaderRanking, Season);
    [ObservableProperty] public partial StatQuery? LeadersQuery { get; set; }
    [ObservableProperty] public partial StatResult? Leaders { get; set; }
    [ObservableProperty] public partial bool LeadersLoading { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChampionRow> Champions { get; set; } = [];
    /// <summary>Every team by championships, those without one too, and the champions that are gone; read with <see cref="Champions"/>.</summary>
    [ObservableProperty] public partial IReadOnlyList<TitleRow> Titles { get; set; } = [];
    /// <summary>The first season the titles count from, while older ones aren't downloaded yet; else empty.</summary>
    [ObservableProperty] public partial string TitlesSince { get; set; } = "";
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
    /// hot night in a long series doesn't lead. Without scores (before 1983-84) the best averages of points.
    /// </summary>
    private static IReadOnlyList<SeriesPerformer> Best(PivotDb db, IReadOnlyList<string> gameIds, int count)
    {
        if (gameIds.Count == 0) return [];
        var names = gameIds.Select((_, i) => "$g" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var score = StatNames.AverageSql(StatNames.Score);
        var rows = db.Query(
            $"SELECT l.player_id, p.name, l.team_id, COALESCE(MAX(t.abbreviation), ''), COUNT(*), {score}, AVG(l.pts), " +
            "CASE WHEN COUNT(l.reb) * 2 >= COUNT(*) THEN AVG(l.reb) END, CASE WHEN COUNT(l.ast) * 2 >= COUNT(*) THEN AVG(l.ast) END " +
            "FROM player_game_lines l JOIN games g ON g.game_id = l.game_id JOIN players p ON p.player_id = l.player_id " +
            "LEFT JOIN team_seasons t ON t.team_id = l.team_id AND t.season = g.season " +
            $"WHERE l.min IS NOT 0 AND l.game_id IN ({string.Join(", ", names)}) GROUP BY l.player_id HAVING {score} IS NOT NULL OR MAX(g.season) < '{Seasons.First(SeasonEra.BoxScores)}' ORDER BY 6 DESC, 7 DESC, 1",
            names.Zip(gameIds, (n, id) => (n, (object)id)),
            r => new SeriesPerformer(r.GetInt32(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetInt32(4), r.IsDBNull(5) ? null : r.GetDouble(5), r.GetDouble(6), r.IsDBNull(7) ? null : r.GetDouble(7), r.IsDBNull(8) ? null : r.GetDouble(8)));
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
            Show = StatShow.Averages, Period = StatPeriod.Season(Season), SeasonType = SeasonTypes.Playoffs, Sort = ShownRanking.Stat,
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
    public Task LoadChampions() => Work(db =>
    {
        var champions = ReadChampions(db);
        return new Winners(champions, ReadTitles(db, champions), ReadCupWinners(db));
    }, rows =>
    {
        Titles = rows?.Titles ?? Titles;
        TitlesSince = rows?.Champions.FirstOrDefault()?.Since ?? TitlesSince;
        CupWinners = rows?.Cup ?? CupWinners;
        Champions = rows?.Champions ?? Champions;
    });

    private sealed record Winners(IReadOnlyList<ChampionRow> Champions, IReadOnlyList<TitleRow> Titles, IReadOnlyList<CupRow> Cup);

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
        var seasons = db.GetPlayoffSeasons().Reverse().ToList();
        var since = seasons.Count == 0 || Seasons.StartYear(seasons[0]) == Seasons.FirstStartYear ? "" : seasons[0];
        foreach (var season in seasons)
        {
            if (PlayoffBracket.Read(db, season)?.Final is not { Winner: { } winner, Loser: { } loser } final) continue;
            titles[winner.TeamId] = titles.GetValueOrDefault(winner.TeamId) + 1;
            rows.Add(new ChampionRow(season, winner, loser, $"{Math.Max(final.TopWins, final.BottomWins)}\u2013{Math.Min(final.TopWins, final.BottomWins)}",
                titles[winner.TeamId], Best(db, [.. final.Games.Select(g => g.GameId)], 1).FirstOrDefault(), since));
        }
        rows.Reverse();
        return rows;
    }

    /// <summary>
    /// Titles belong to the franchise, as the NBA counts them: the Lakers have those won in Minneapolis. The teams of the
    /// newest season are all listed, and so is a champion that no longer plays.
    /// </summary>
    internal static IReadOnlyList<TitleRow> ReadTitles(PivotDb db, IReadOnlyList<ChampionRow> champions)
    {
        if (champions.Count == 0) return [];
        var newest = db.LatestStandingsSeason() ?? champions[0].Season;
        var won = champions.ToLookup(c => c.Winner.TeamId);
        var finals = champions.SelectMany(c => new[] { c.Winner.TeamId, c.Loser.TeamId }).CountBy(id => id).ToDictionary();
        var teams = db.GetTeamsInSeason(newest).Select(t => (Id: t.TeamId, Season: newest, Abbr: t.Abbreviation, Name: TeamNames.Display(t), Gone: false)).ToList();
        foreach (var gone in won.Where(w => teams.All(t => t.Id != w.Key)))
        {
            var last = gone.First();
            teams.Add((gone.Key, last.Season, last.Winner.Abbr, last.Winner.Name, true));
        }
        return teams.Select(t =>
        {
            var titles = won[t.Id].ToList(); // newest first
            var names = titles.Where(c => c.Winner.Name != t.Name).GroupBy(c => c.Winner.Name).Reverse().Select(n => $"{n.Count()} as the {n.Key}").ToList();
            return new TitleRow(1 + teams.Count(o => won[o.Id].Count() > titles.Count), t.Id, t.Season, t.Abbr, t.Name, titles.Count, finals.GetValueOrDefault(t.Id),
                YearsText(titles.Select(c => Seasons.StartYear(c.Season) + 1).Reverse().ToList()), t.Gone ? "No longer in the NBA" : string.Join(", ", names));
        }).OrderByDescending(t => t.Titles).ThenByDescending(t => t.Finals).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>"1949, 1950, 1952–1954": three years or more in a row are joined.</summary>
    internal static string YearsText(IReadOnlyList<int> years)
    {
        var parts = new List<string>();
        for (var i = 0; i < years.Count;)
        {
            var end = i;
            while (end + 1 < years.Count && years[end + 1] == years[end] + 1) end++;
            if (end - i >= 2) parts.Add($"{years[i]}\u2013{years[end]}");
            else for (var n = i; n <= end; n++) parts.Add($"{years[n]}");
            i = end + 1;
        }
        return string.Join(", ", parts);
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
