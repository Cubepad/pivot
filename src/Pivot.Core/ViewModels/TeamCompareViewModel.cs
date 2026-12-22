using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Stats;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <param name="Better">−1 when A is better, +1 when B is, 0 for a tie or a missing value.</param>
public record TeamCompareRow(string Label, string ValueA, string RankA, string ValueB, string RankB, int Better, string Group = "");

/// <param name="WinnerId">The winning team; 0 before there is a result.</param>
public record HeadToHeadItem(string GameId, DateOnly Date, string SeasonType, string Matchup, string Score, int WinnerId = 0);

/// <summary>Two teams side by side for one season, with their games against each other.</summary>
public partial class TeamCompareViewModel : ObservableObject
{
    public const string FailedMessage = "Couldn't load this comparison";
    private const string Regular = "Regular Season";

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private int _loadVersion;

    [ObservableProperty] public partial bool Loading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial string TitleA { get; set; } = "";
    [ObservableProperty] public partial string TitleB { get; set; } = "";
    /// <summary>"19-10 · 3rd in East"; empty for a season the team didn't play.</summary>
    [ObservableProperty] public partial string RecordA { get; set; } = "";
    [ObservableProperty] public partial string RecordB { get; set; } = "";
    /// <summary>Wins against each other, NBA Cup final left out; null before they have met.</summary>
    [ObservableProperty] public partial (int A, int B)? Series { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TeamCompareRow> Rows { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<Series> Trend { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<HeadToHeadItem> Games { get; set; } = [];
    [ObservableProperty] public partial string HeadToHeadText { get; set; } = "";

    /// <summary>The most recent load's background work; lets tests wait for it. Never faults.</summary>
    public Task? LastLoad { get; private set; }

    public TeamCompareViewModel(Func<PivotDb> openDb, Action<Action>? dispatch = null)
    {
        _openDb = openDb;
        _dispatch = dispatch ?? (a => a());
    }

    public void Load(TeamPair pair)
    {
        var version = ++_loadVersion;
        Message = null;
        Loading = true;
        LastLoad = Task.Run(() =>
        {
            Data? data = null;
            try
            {
                using var db = _openDb();
                data = Build(db, pair);
            }
            catch (Exception) { /* shown as a message below */ }
            try
            {
                _dispatch(() =>
                {
                    if (version != _loadVersion) return;
                    Loading = false;
                    if (data == null)
                    {
                        TitleA = ""; TitleB = ""; RecordA = ""; RecordB = ""; Series = null; Rows = []; Trend = []; Games = []; HeadToHeadText = "";
                        Message = FailedMessage;
                        return;
                    }
                    Message = null;
                    TitleA = data.TitleA;
                    TitleB = data.TitleB;
                    RecordA = data.RecordA;
                    RecordB = data.RecordB;
                    Series = data.Series;
                    Rows = data.Rows;
                    Trend = data.Trend;
                    Games = data.Games;
                    HeadToHeadText = data.Text;
                });
            }
            catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
        });
    }

    private sealed record Data(string TitleA, string TitleB, IReadOnlyList<TeamCompareRow> Rows, IReadOnlyList<Series> Trend,
        IReadOnlyList<HeadToHeadItem> Games, string Text, string RecordA, string RecordB, (int, int)? Series);

    private static Data Build(PivotDb db, TeamPair pair)
    {
        var a = db.GetTeamSeason(pair.TeamA, pair.Season);
        var b = db.GetTeamSeason(pair.TeamB, pair.Season);
        var abbrA = a?.Abbreviation ?? pair.TeamA.ToString();
        var abbrB = b?.Abbreviation ?? pair.TeamB.ToString();

        var gamesA = db.GetTeamGames(pair.TeamA, pair.Season);
        var gamesB = db.GetTeamGames(pair.TeamB, pair.Season);
        var table = TeamStats.SeasonTable(db.GetSeasonTeamGames(pair.Season, Regular));
        table.TryGetValue(pair.TeamA, out var va);
        table.TryGetValue(pair.TeamB, out var vb);

        var rows = new List<TeamCompareRow>();
        foreach (var (key, label, lower) in TeamStatText.Rows)
        {
            var sa = va?.FirstOrDefault(x => x.Key == key);
            var sb = vb?.FirstOrDefault(x => x.Key == key);
            var better = sa?.Value is { } x0 && sb?.Value is { } y0
                && TeamStatText.Display(key, x0) is var x && TeamStatText.Display(key, y0) is var y && x != y ? ((lower ? x < y : x > y) ? -1 : 1) : 0;
            rows.Add(new TeamCompareRow(label, TeamStatText.Format(key, sa?.Value), Rank(sa), TeamStatText.Format(key, sb?.Value), Rank(sb), better, TeamStatGroups.TitleOf(key)));
        }

        Series[] trend =
        [
            new Series(pair.TeamA, abbrA, TeamStats.WinPctTrend(gamesA)),
            new Series(pair.TeamB, abbrB, TeamStats.WinPctTrend(gamesB)),
        ];

        var h2h = gamesA.Where(g => g.OppTeamId == pair.TeamB).OrderBy(g => g.Date).ThenBy(g => g.GameId, StringComparer.Ordinal).ToList();
        var items = h2h.Select(g => new HeadToHeadItem(g.GameId, g.Date, g.SeasonType,
            g.IsHome ? $"{abbrA} vs {abbrB}" : $"{abbrA} @ {abbrB}",
            g.Pts is not null && g.OppPts is not null ? $"{g.Pts}-{g.OppPts}" : "Not final",
            g.Pts is not null && g.OppPts is not null ? g.Pts > g.OppPts ? pair.TeamA : pair.TeamB : 0)).ToList();

        var finals = h2h.Where(g => g.SeasonType != SeasonTypes.Cup && g.Pts is not null && g.OppPts is not null).ToList();
        var winsA = finals.Count(g => g.Pts > g.OppPts);
        var winsB = finals.Count - winsA;
        var text = finals.Count == 0 ? "No games this season"
            : winsA == winsB ? $"Series tied {winsA}-{winsB}"
            : winsA > winsB ? $"Series {winsA}-{winsB} {abbrA}"
            : $"Series {winsB}-{winsA} {abbrB}";

        return new Data(TeamStatText.Title(a, pair.TeamA), TeamStatText.Title(b, pair.TeamB), rows, trend, items, text,
            Record(gamesA, pair.TeamA), Record(gamesB, pair.TeamB), finals.Count == 0 ? null : (winsA, winsB));

        string Record(IReadOnlyList<TeamGameRow> games, int id) => games.Count == 0 ? "" : TeamViewModel.RecordLine(db, TeamStats.Record(games), id, pair.Season);
    }

    private static string Rank(StatValue? v) => v == null ? StatFormat.Missing : TeamStats.RankText(v.Rank, v.Tied, v.Of);
}
