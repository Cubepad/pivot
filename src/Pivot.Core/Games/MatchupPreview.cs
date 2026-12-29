using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Injuries;
using Pivot.Core.Players;
using Pivot.Core.Stats;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Games;

/// <summary>A player to watch, with the season's averages.</summary>
/// <param name="Injury">For somebody who may not play; one who is out isn't listed.</param>
public sealed record WatchedPlayer(int PlayerId, string Name, string Position, string Pts, string Reb, string Ast, double? Score, InjuryItem? Injury)
{
    public double ScoreValue => Score ?? double.NaN;

    /// <summary>The position, unless there is an injury to show in its place.</summary>
    public string PositionText => Injury is null ? Position : "";

    public string Spoken => $"{Name}: {Pts} points, {Reb} rebounds, {Ast} assists, {Scores.PerformanceScore.SpokenAverage(Score)}{(Injury is { } i ? ", " + i.Text.Replace(" · ", ", ") : "")}";
}

/// <summary>A team before the game.</summary>
/// <param name="LastTen">True for a win, oldest first.</param>
/// <param name="Facts">"Won 3 in a row", "9–4 at home", "Second night in a row".</param>
public sealed record TeamForm(int TeamId, string Season, string Abbreviation, string Name, string Record, string LastTenRecord, IReadOnlyList<bool> LastTen, IReadOnlyList<string> Facts,
    IReadOnlyList<WatchedPlayer> Watch, IReadOnlyList<InjuryItem> Injuries)
{
    public string FactsText => string.Join(" · ", Facts);
}

/// <summary>An earlier game of the two teams this season.</summary>
/// <param name="Day">"12 Nov".</param>
public sealed record Meeting(string GameId, string Season, int WinnerId, string Text, string Day);

/// <summary>What there is to know about a game that hasn't started.</summary>
/// <param name="StatsNote">Whose numbers these are when it is too early in the season for its own; else empty.</param>
/// <param name="MeetingsText">"BOS leads the season series 2–1", or that they haven't met.</param>
/// <param name="InjuriesKnown">There is a list of injuries, so nobody on it means that everybody is healthy.</param>
public sealed record MatchupPreview(TeamForm Away, TeamForm Home, IReadOnlyList<GameTeamStat> Stats, string StatsNote, IReadOnlyList<Meeting> Meetings, string MeetingsText, bool InjuriesKnown);

/// <summary>Works the preview out from the database.</summary>
public static class MatchupPreviews
{
    private const int WatchCount = 3;
    /// <summary>Longer than this between games is a break in the season, not rest.</summary>
    private const int MostRest = 7;
    /// <summary>Before a team has played this often, last season says more.</summary>
    private const int EnoughGames = 5;

    public static MatchupPreview Build(PivotDb db, GameSummary game, InjuryService? injuries, CultureInfo culture)
    {
        // Injuries are of now: they say nothing about a game in another season.
        var list = injuries is not null && injuries.Season == game.Season ? injuries.Read(db) : InjuryList.Empty;
        var teams = new[] { game.AwayTeamId, game.HomeTeamId };
        var games = teams.ToDictionary(id => id, id => db.GetTeamGames(id, game.Season));
        var season = game.Season;
        if (games.Values.Any(g => TeamStats.FinalRegular(g).Count < EnoughGames))
        {
            var before = Seasons.Format(Seasons.StartYear(season) - 1);
            if (teams.All(id => db.GetTeamSeason(id, before) is not null)) season = before;
        }
        var current = db.GetCurrentPlayers(Seasons.StartYear(game.Season)).ToDictionary(p => p.PlayerId, p => p.TeamId);

        TeamForm Form(int id, string abbr, string name, bool home)
        {
            var mine = TeamStats.FinalRegular(games[id]);
            var record = TeamStats.Record(games[id]);
            var facts = new List<string>();
            if (mine.Count > 0)
            {
                var run = int.Parse(record.Streak[1..], CultureInfo.InvariantCulture);
                var won = record.Streak[0] == 'W';
                facts.Add(run == 1 ? (won ? "Won their last game" : "Lost their last game") : $"{(won ? "Won" : "Lost")} {run} in a row");
                facts.Add(home ? $"{record.Home} at home" : $"{record.Away} away");
            }
            if (Rest(db.GetTeamSeasonGames(id, game.Season), game) is { } rest) facts.Add(rest);
            var out_ = list.Of(db, id, game.Season).Select(i => (Injury: i, Item: i.Item(injuries!.Today, game.Season, culture: culture))).ToList();
            var maybe = out_.Where(i => i.Injury.PlayerId > 0).ToDictionary(i => i.Injury.PlayerId, i => i.Item);
            var roster = db.GetRoster(id, season).Where(p => current.GetValueOrDefault(p.PlayerId) == id).ToList(); // not those who have left
            var enough = roster.Select(p => p.Games).DefaultIfEmpty(0).Max() / 4;
            var watch = roster.Where(p => p.Games >= enough && !(maybe.GetValueOrDefault(p.PlayerId) is { IsOut: true }))
                .OrderByDescending(p => p.Score ?? double.MinValue).ThenByDescending(p => p.Pts / Math.Max(1, p.Games)).Take(WatchCount)
                .Select(p =>
                {
                    var row = TeamViewModel.RosterOf(p);
                    return new WatchedPlayer(p.PlayerId, p.Name, Positions.Name(p.Position), row.Pts, row.Reb, row.Ast, p.Score, maybe.GetValueOrDefault(p.PlayerId));
                }).ToList();
            return new TeamForm(id, game.Season, abbr, name, mine.Count == 0 ? "" : TeamViewModel.RecordLine(db, record, id, game.Season), record.LastTen,
                mine.TakeLast(10).Select(g => g.Pts > g.OppPts).ToList(), facts, watch, out_.Select(i => i.Item).ToList());
        }

        var meetings = games[game.HomeTeamId].Where(g => g.OppTeamId == game.AwayTeamId && g.Pts is not null && g.OppPts is not null && g.GameId != game.GameId)
            .OrderByDescending(g => g.Date).Select(g =>
            {
                var (home, away) = g.IsHome ? (game.HomeAbbr, game.AwayAbbr) : (game.AwayAbbr, game.HomeAbbr);
                var (homePts, awayPts) = g.IsHome ? (g.Pts!.Value, g.OppPts!.Value) : (g.OppPts!.Value, g.Pts!.Value);
                return new Meeting(g.GameId, game.Season, g.Pts > g.OppPts ? game.HomeTeamId : game.AwayTeamId, $"{away} {awayPts}–{homePts} {home}", g.Date.ToString("d MMM", culture));
            }).ToList();

        return new MatchupPreview(Form(game.AwayTeamId, game.AwayAbbr, game.AwayName, false), Form(game.HomeTeamId, game.HomeAbbr, game.HomeName, true),
            Stats(TeamStats.SeasonTable(db.GetSeasonTeamGames(season, SeasonTypes.Regular)), game.AwayTeamId, game.HomeTeamId),
            season == game.Season ? "" : $"From {season}: this season has only just started", meetings, Series(meetings, game), list.All.Count > 0);
    }

    /// <summary>"Second night in a row", "2 days' rest"; null for a season's first game and after a break. The schedule decides, played or not.</summary>
    internal static string? Rest(IEnumerable<GameSummary> season, GameSummary game)
    {
        var last = season.Where(g => g.Date < game.Date && g.Status != GameStatus.Postponed).Select(g => g.Date).DefaultIfEmpty(DateOnly.MinValue).Max();
        var days = game.Date.DayNumber - last.DayNumber - 1;
        return days > MostRest ? null : days switch { 0 => "Second night in a row", 1 => "1 day's rest", _ => $"{days} days' rest" };
    }

    internal static string Series(IReadOnlyList<Meeting> meetings, GameSummary game)
    {
        if (meetings.Count == 0) return "Their first meeting this season";
        var home = meetings.Count(m => m.WinnerId == game.HomeTeamId);
        var away = meetings.Count - home;
        return home == away ? $"The season series is tied {home}–{away}"
            : $"{(home > away ? game.HomeAbbr : game.AwayAbbr)} {(meetings.Count == 1 ? "won the only meeting so far" : $"leads the season series {Math.Max(home, away)}–{Math.Min(home, away)}")}";
    }

    /// <summary>Both teams' numbers with their places in the league. A stat one of them lacks is left out.</summary>
    internal static IReadOnlyList<GameTeamStat> Stats(IReadOnlyDictionary<int, IReadOnlyList<StatValue>> table, int away, int home)
    {
        if (!table.TryGetValue(away, out var a) || !table.TryGetValue(home, out var h)) return [];
        var rows = new List<GameTeamStat>();
        foreach (var (key, label, _) in TeamStatText.Rows)
        {
            if (a.FirstOrDefault(v => v.Key == key) is not { Value: { } x, Rank: { } i } || h.FirstOrDefault(v => v.Key == key) is not { Value: { } y, Rank: { } j }) continue;
            // Playing fast is no better than playing slowly.
            GameSide? better = key == "pace" || i == j ? null : i < j ? GameSide.Away : GameSide.Home;
            rows.Add(new GameTeamStat(label, TeamStatText.Format(key, x), TeamStatText.Format(key, y), TeamStatText.Ordinal(i), TeamStatText.Ordinal(j), 0, 0, better));
        }
        return rows;
    }
}
