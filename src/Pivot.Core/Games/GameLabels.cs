using Pivot.Core.Data;

namespace Pivot.Core.Games;

/// <summary>What makes a game special.</summary>
/// <param name="Title">"First Round · Game 3", "NBA Cup · East Group A" or "Christmas Day".</param>
/// <param name="Detail">The playoff series score after the game ("BOS leads 2–1"); empty otherwise.</param>
public sealed record GameLabel(string Title, string Detail)
{
    /// <summary>Both parts on one line.</summary>
    public string Text => Detail.Length == 0 ? Title : $"{Title} \u00b7 {Detail}";
}

public static class GameLabels
{
    private const string CupName = "NBA Cup";
    private const string CupFinal = "Championship";
    private static readonly string[] Rounds = ["First Round", "Conference Semifinals", "Conference Finals", "NBA Finals"];

    /// <summary>The game's label; null for an ordinary game.</summary>
    public static GameLabel? For(PivotDb db, GameSummary g)
    {
        if (g.SeasonType == SeasonTypes.Playoffs) return Series(g, db.GetTeamPlayoffGames(g.HomeTeamId, g.Season));
        if (g.Label?.Contains(CupName, StringComparison.OrdinalIgnoreCase) == true || g.SeasonType == SeasonTypes.Cup)
        {
            var stage = g.SubLabel ?? (g.SeasonType == SeasonTypes.Cup ? CupFinal : null);
            return new GameLabel(stage == null ? CupName : $"{CupName} \u00b7 {stage}", "");
        }
        return g.Date is { Month: 12, Day: 25 } ? new GameLabel("Christmas Day", "") : null;
    }

    /// <summary>
    /// The round, game number and series score of a playoff game. A series is the games between two teams in one
    /// postseason, and the round is how many opponents the home team had met by then, so this needs nothing from the
    /// NBA beyond the games: game ids only encode the round from 2001-02 on.
    /// </summary>
    /// <param name="teamPlayoffGames">The home team's playoff games of that season, oldest first, played or not.</param>
    public static GameLabel Series(GameSummary g, IReadOnlyList<GameSummary> teamPlayoffGames)
    {
        int Opponent(GameSummary x) => x.HomeTeamId == g.HomeTeamId ? x.AwayTeamId : x.HomeTeamId;

        var opponents = teamPlayoffGames.Select(Opponent).Distinct().ToList();
        var round = opponents.IndexOf(g.AwayTeamId);
        var series = teamPlayoffGames.Where(x => Opponent(x) == g.AwayTeamId).ToList();
        var number = series.FindIndex(x => x.GameId == g.GameId) + 1;
        if (round < 0 || round >= Rounds.Length || number == 0) return new GameLabel(SeasonTypes.Playoffs, "");

        var title = $"{Rounds[round]} \u00b7 Game {number}";
        if (g.HomePts is null || g.AwayPts is null) return new GameLabel(title, "");

        var played = series.Take(number).Where(x => x.HomePts is not null && x.AwayPts is not null).ToList();
        var home = played.Count(x => x.HomePts > x.AwayPts == (x.HomeTeamId == g.HomeTeamId));
        var away = played.Count - home;
        if (home == away) return new GameLabel(title, $"Series tied {home}\u2013{away}");

        var (leader, most, least) = home > away ? (g.HomeAbbr, home, away) : (g.AwayAbbr, away, home);
        // The first round was best of five until 2002-03.
        var needed = round == 0 && Seasons.StartYear(g.Season) < 2002 ? 3 : 4;
        return new GameLabel(title, $"{leader} {(most >= needed ? "wins" : "leads")} {most}\u2013{least}");
    }
}
