using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Playoffs;

/// <summary>Where a finished playoff game stood in its series.</summary>
/// <param name="Round">1 for the first round to 4 for the NBA Finals, counted back from the Finals in the old formats.</param>
/// <param name="Side">"East" or "West"; empty for the Finals and for series between the two.</param>
/// <param name="Title">"West Finals", "East Division Semifinals" or "NBA Finals".</param>
/// <param name="Number">1 for the series' first game.</param>
/// <param name="HomeWins">The home team's wins in the series before this game.</param>
/// <param name="Needed">Wins that take the series.</param>
public sealed record SeriesGame(string GameId, string Season, int HomeTeamId, int AwayTeamId, int Round, string Side, string Title, int Number,
    int HomeWins, int AwayWins, int Needed)
{
    /// <summary>A loss would end the team's season.</summary>
    public bool Eliminates(int team) => (team == HomeTeamId ? AwayWins : HomeWins) == Needed - 1;

    /// <summary>A win would take the series.</summary>
    public bool Clinches(int team) => (team == HomeTeamId ? HomeWins : AwayWins) == Needed - 1;
}

/// <summary>
/// Reads the playoff games of any season as series. Only game ids from 2001-02 on give the round; before that it follows
/// from who met whom, as in the brackets.
/// </summary>
public static class SeriesGames
{
    private const string IdsGiveRounds = "2001-02";

    private sealed record Played(string GameId, string Season, int Home, int Away, bool HomeWon);

    /// <param name="first">The first season wanted, or null for the earliest.</param>
    public static List<SeriesGame> Read(PivotDb db, string? first = null, string? last = null)
    {
        var games = db.Query("SELECT game_id, season, home_team_id, away_team_id, home_pts > away_pts FROM games WHERE season_type = $type AND home_pts IS NOT NULL AND away_pts IS NOT NULL " +
            "AND season >= $first AND season <= $last ORDER BY season, date, game_id",
            [("$type", SeasonTypes.Playoffs), ("$first", first ?? ""), ("$last", last ?? "9999")],
            r => new Played(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4) != 0));
        var sides = db.Query("SELECT season, team_id, conference FROM standings WHERE season >= $first AND season <= $last",
            [("$first", first ?? ""), ("$last", last ?? "9999")], r => (Season: r.GetString(0), Team: r.GetInt32(1), Side: r.IsDBNull(2) ? "" : TeamStatText.Conference(r.GetString(2)) ?? ""))
            .GroupBy(x => (x.Season, x.Team)).ToDictionary(g => g.Key, g => g.First().Side);
        return games.GroupBy(g => g.Season).SelectMany(s => Seasons.HasBoxScores(s.Key) ? Modern(s.Key, s.ToList(), t => sides.GetValueOrDefault((s.Key, t), "")) : Old(db, s.Key)).ToList();
    }

    private static IEnumerable<SeriesGame> Modern(string season, List<Played> games, Func<int, string> side)
    {
        static (int, int) Pair(Played g) => (Math.Min(g.Home, g.Away), Math.Max(g.Home, g.Away));
        var final = Pair(games[^1]);
        var met = new Dictionary<int, List<int>>();
        int Meet(int team, int other)
        {
            if (!met.TryGetValue(team, out var list)) met[team] = list = [];
            if (!list.Contains(other)) list.Add(other);
            return list.IndexOf(other) + 1;
        }
        // Before the ids said so, the last two teams standing played the Finals.
        var rounds = new Dictionary<(int, int), int>();
        foreach (var g in games)
        {
            var met1 = Math.Max(Meet(g.Home, g.Away), Meet(g.Away, g.Home));
            if (rounds.ContainsKey(Pair(g))) continue;
            rounds[Pair(g)] = string.CompareOrdinal(season, IdsGiveRounds) >= 0 && g.GameId.Length > 7 && g.GameId[7] is >= '1' and <= '4' ? g.GameId[7] - '0'
                : Pair(g) == final ? 4 : Math.Min(3, met1);
        }
        foreach (var series in games.GroupBy(Pair))
        {
            var round = rounds[series.Key];
            var (a, b) = (side(series.Key.Item1), side(series.Key.Item2));
            var where = round < 4 && a == b ? a : "";
            var title = round == 4 ? PlayoffSeries.RoundNames[3] : where.Length == 0 ? PlayoffSeries.RoundNames[round - 1]
                : where + " " + PlayoffSeries.RoundNames[round - 1].Replace("Conference ", "", StringComparison.Ordinal);
            var needed = round == 1 && Seasons.StartYear(season) < 2002 ? 3 : 4; // the first round was best of five until 2002-03
            foreach (var g in Count(series.Select(g => (g.GameId, g.Home, g.Away, g.HomeWon)), season, round, where, title, needed)) yield return g;
        }
    }

    /// <summary>The brackets already know the old formats, with their byes and series of every length.</summary>
    private static IEnumerable<SeriesGame> Old(PivotDb db, string season) =>
        PlayoffBracket.Read(db, season) is not { } bracket ? [] : bracket.Series.SelectMany(s =>
        {
            var name = s.Title;
            var side = s.Round == 3 ? "" : name.StartsWith("West", StringComparison.Ordinal) ? "West" : name.StartsWith("East", StringComparison.Ordinal) ? "East" : "";
            return Count(s.Games.Where(g => g.HomePts is not null && g.AwayPts is not null).Select(g => (g.GameId, g.HomeTeamId, g.AwayTeamId, g.HomePts > g.AwayPts)),
                season, s.Round + 1, side, name, s.Needed);
        });

    private static IEnumerable<SeriesGame> Count(IEnumerable<(string Id, int Home, int Away, bool HomeWon)> games, string season, int round, string side, string title, int needed)
    {
        var wins = new Dictionary<int, int>();
        var number = 0;
        foreach (var g in games)
        {
            yield return new SeriesGame(g.Id, season, g.Home, g.Away, round, side, title, ++number, wins.GetValueOrDefault(g.Home), wins.GetValueOrDefault(g.Away), needed);
            var winner = g.HomeWon ? g.Home : g.Away;
            wins[winner] = wins.GetValueOrDefault(winner) + 1;
        }
    }
}
