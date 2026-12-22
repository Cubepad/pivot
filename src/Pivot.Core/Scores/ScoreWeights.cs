namespace Pivot.Core.Scores;

/// <summary>A season's regular season box score totals over every player.</summary>
public sealed record ScoreTotals(int Games, double Min, double Pts, double Oreb, double Dreb, double Ast, double Stl, double Blk,
    double Tov, double Pf, double Fgm, double Fga, double Fta);

/// <summary>What each box score number adds to a game's value in one season (a score_seasons row).</summary>
public sealed record ScoreWeights(double Min, double Pts, double Oreb, double Dreb, double Ast, double Stl, double Blk,
    double Tov, double Pf, double Fgm, double Fga, double Fta)
{
    /// <summary>About two weeks of games: before that a season's own totals are too thin, and the season before stands in.</summary>
    public const int EnoughGames = 100;

    /// <summary>Possessions per player minute, averaged over 1996-97 to 2026-27. Fixed, so that old scores never move.</summary>
    private const double AveragePace = 0.400137;

    /// <summary>Averages over 1996-97 to 2026-27, for when no season has enough games.</summary>
    public static ScoreWeights Default { get; } = Of(pointsPerPossession: 1.0594, offensiveShare: 0.2632, pace: AveragePace, typicalPerMinute: 0.22157);

    public static ScoreWeights? From(ScoreTotals t)
    {
        var possessions = t.Fga + 0.44 * t.Fta - t.Oreb + t.Tov;
        if (t.Games < EnoughGames || t.Min <= 0 || possessions <= 0 || t.Oreb + t.Dreb <= 0) return null;
        var w = Of(t.Pts / possessions, t.Oreb / (t.Oreb + t.Dreb), AveragePace, 0);
        var typical = (w.Pts * t.Pts + w.Oreb * t.Oreb + w.Dreb * t.Dreb + w.Ast * t.Ast + w.Stl * t.Stl + w.Blk * t.Blk
            + w.Tov * t.Tov + w.Pf * t.Pf + w.Fgm * t.Fgm + w.Fga * t.Fga + w.Fta * t.Fta) / t.Min;
        return Of(t.Pts / possessions, t.Oreb / (t.Oreb + t.Dreb), possessions / t.Min, typical);
    }

    /// <summary>
    /// A shot costs most of a possession (not all: someone has to take it), a miss gives a little back through the chance of an
    /// offensive rebound, and a turnover costs all of it. A quick season has more of everything, so values are divided by pace.
    /// Assists, steals, blocks and fouls are worth what on/off results since 1996-97 say they are.
    /// </summary>
    private static ScoreWeights Of(double pointsPerPossession, double offensiveShare, double pace, double typicalPerMinute)
    {
        var (v, o, shot, p) = (pointsPerPossession, offensiveShare, 0.8 * pointsPerPossession, pace / AveragePace);
        return new ScoreWeights(Min: -typicalPerMinute / p, Pts: 1 / p, Oreb: v * (1 - o) / p, Dreb: v * o / p, Ast: 0.5 / p,
            Stl: (v + 0.3) / p, Blk: 0.8 / p, Tov: -v / p, Pf: -0.38 / p, Fgm: -shot * o / p, Fga: -shot * (1 - o) / p, Fta: -0.44 * shot / p);
    }
}
