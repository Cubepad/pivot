namespace Pivot.Core.Scores;

/// <summary>A season's regular season box score totals over every player.</summary>
public sealed record ScoreTotals(int Games, double Min, double Pts, double Oreb, double Dreb, double Ast, double Stl, double Blk,
    double Tov, double Pf, double Fgm, double Fga, double Fta);

/// <summary>
/// What each number adds to a game's value in one season (a score_seasons row). <see cref="OppPoss"/> and <see cref="OppPts"/>
/// go with the opponent's possessions and points, for every minute the player was on the floor.
/// </summary>
public sealed record ScoreWeights(double Min, double Pts, double Oreb, double Dreb, double Ast, double Stl, double Blk,
    double Tov, double Pf, double Fgm, double Fga, double Fta, double Pm, double OppPoss, double OppPts)
{
    /// <summary>About two weeks of games: before that a season's own totals are too thin, and the season before stands in.</summary>
    public const int EnoughGames = 100;

    /// <summary>Possessions per player minute, averaged over 1996-97 to 2026-27. Fixed, so that old scores never move.</summary>
    private const double AveragePace = 0.400137;

    /// <summary>Averages over 1996-97 to 2026-27, for when no season has enough games.</summary>
    public static ScoreWeights Default { get; } = Of(1.0573, 0.2629, AveragePace, typicalPerMinute: 0.39098, allowed: 1.0500);

    /// <param name="allowed">Points per possession over whole teams; null while no team lines are stored.</param>
    public static ScoreWeights? From(ScoreTotals t, double? allowed)
    {
        var possessions = t.Fga + 0.44 * t.Fta - t.Oreb + t.Tov;
        if (t.Games < EnoughGames || t.Min <= 0 || possessions <= 0 || t.Oreb + t.Dreb <= 0) return null;
        var v = t.Pts / possessions;
        var w = Of(v, t.Oreb / (t.Oreb + t.Dreb), AveragePace, 0, allowed ?? v);
        // Plus-minus and defense cancel out over a season, so they are no part of the typical game.
        var typical = (w.Pts * t.Pts + w.Oreb * t.Oreb + w.Dreb * t.Dreb + w.Ast * t.Ast + w.Stl * t.Stl + w.Blk * t.Blk
            + w.Tov * t.Tov + w.Pf * t.Pf + w.Fgm * t.Fgm + w.Fga * t.Fga + w.Fta * t.Fta) / t.Min;
        return Of(v, t.Oreb / (t.Oreb + t.Dreb), possessions / t.Min, typical, allowed ?? v);
    }

    /// <summary>
    /// Points, with everything else in points too. A missed shot costs about half a possession, since someone has to take the
    /// shots. The weights of assists, steals, blocks and defensive rebounds lean on what predicted the next season's
    /// game margins from 1996-97 on: blocks, steals and assists say more than their box score value, defensive rebounds less.
    /// Everything is divided by the season's pace, and the minutes carry a quarter of what a typical player gives a
    /// minute (see <see cref="PerformanceScore.ExpectedMinutes"/>).
    /// Two numbers cover the defense no box score shows. Plus-minus counts for a fifth, as each of the five on the floor
    /// had a part in it. So does holding the opponent under the league's points per possession, for the minutes played.
    /// </summary>
    private static ScoreWeights Of(double pointsPerPossession, double offensiveShare, double pace, double typicalPerMinute, double allowed)
    {
        var (v, o, shot, p) = (pointsPerPossession, offensiveShare, 0.55 * pointsPerPossession, pace / AveragePace);
        const double fifth = 0.2;
        return new ScoreWeights(Min: -0.25 * typicalPerMinute / p, Pts: 1 / p, Oreb: 0.95 * v * (1 - o) / p, Dreb: 0.35 / p, Ast: 0.75 / p,
            Stl: (v + 0.5) / p, Blk: 1.5 / p, Tov: -0.9 * v / p, Pf: -0.2 / p, Fgm: -shot * o / p, Fga: -shot * (1 - o) / p, Fta: -0.34 * shot / p,
            Pm: fifth / p, OppPoss: fifth * allowed / 48 / p, OppPts: -fifth / 48 / p);
    }
}
