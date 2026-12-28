using Pivot.Core.Teams;

namespace Pivot.Core.Scores;

/// <summary>What one player did for one team in a regular season or its playoffs: the minutes are those of the games with a score.</summary>
public readonly record struct TeamScoreLine(int TeamId, int PlayerId, int Games, double Minutes, double? Score);

/// <summary>
/// A team's regular season, or its playoffs, as one performance score: its players' averages, each weighing as much as the minutes they played, so
/// a starter says more than the end of the bench. Whoever played under a quarter of the team's games isn't in it.
/// </summary>
/// <param name="Players">How many players it is made of.</param>
/// <param name="MinGames">The games a player needed to count.</param>
public sealed record TeamScore(double Score, int Rank, bool Tied, int Of, int Players, int MinGames)
{
    public const double MinGamesShare = 0.25;

    /// <summary>"2nd of 30".</summary>
    public string RankText => TeamStats.RankText(Rank, Tied, Of);

    /// <summary>Every team's score by team id, with its place in the league. A team without a scored player is not there.</summary>
    /// <param name="teamGames">The games each team has played.</param>
    public static IReadOnlyDictionary<int, TeamScore> Table(IEnumerable<TeamScoreLine> lines, IReadOnlyDictionary<int, int> teamGames)
    {
        var teams = new List<(int TeamId, double Score, int Players, int MinGames)>();
        foreach (var team in lines.GroupBy(l => l.TeamId))
        {
            var least = Math.Max(1, (int)Math.Ceiling(teamGames.GetValueOrDefault(team.Key) * MinGamesShare));
            var counted = team.Where(l => l.Score is not null && l.Minutes > 0 && l.Games >= least).ToList();
            if (counted.Count == 0) continue;
            // As it is shown: teams with the same number share a place.
            var score = Math.Round(counted.Sum(l => l.Score!.Value * l.Minutes) / counted.Sum(l => l.Minutes), 2, MidpointRounding.AwayFromZero);
            teams.Add((team.Key, score, counted.Count, least));
        }
        return teams.ToDictionary(t => t.TeamId, t => new TeamScore(t.Score, 1 + teams.Count(o => o.Score > t.Score),
            teams.Count(o => o.Score == t.Score) > 1, teams.Count, t.Players, t.MinGames));
    }

    /// <summary>"The players' average, by minutes played. Not counted, with under 8 games: Kawhi Leonard and Aaron Gordon."</summary>
    /// <param name="leftOut">The players with too few games.</param>
    public string Explain(IReadOnlyList<string> leftOut)
    {
        const string how = "The players' average, by minutes played.";
        if (leftOut.Count == 0) return how;
        var names = leftOut.Count switch
        {
            1 => leftOut[0],
            <= 3 => string.Join(", ", leftOut.Take(leftOut.Count - 1)) + " and " + leftOut[^1],
            _ => string.Join(", ", leftOut.Take(3)) + $" and {leftOut.Count - 3} more",
        };
        return $"{how} Not counted, with under {MinGames} games: {names}.";
    }
}
