namespace Pivot.Core.SeasonFeeds;

/// <summary>What NBA.com works out for a whole season, and box scores can't tell.</summary>
public enum SeasonFeed
{
    /// <summary>Usage and offensive and defensive rating of every player.</summary>
    Ratings,
    /// <summary>Everyone's stats in the last five minutes of close games.</summary>
    Clutch,
    /// <summary>One team's five-man groups.</summary>
    Lineups,
    /// <summary>One team with each of its players on the court and off it.</summary>
    OnOff,
}

/// <summary>A player's season by NBA.com's possession counts.</summary>
/// <param name="TeamId">The last team of a player who was traded; the figures are of the whole season.</param>
/// <param name="Minutes">A game.</param>
/// <param name="Usage">The share of the team's plays a player ends while on the court, in percent.</param>
/// <param name="Off">Points the team scores per 100 possessions with the player on the court.</param>
/// <param name="Def">Points it allows.</param>
public sealed record PlayerRatings(int PlayerId, int TeamId, int Games, double Minutes, double Usage, double Off, double Def)
{
    public double Net => Off - Def;
}

/// <summary>A player's totals in the clutch: the last five minutes and overtime, while the teams are within five points.</summary>
/// <param name="Games">Games in which they played such minutes, and how many of those were won.</param>
public sealed record ClutchLine(int PlayerId, int TeamId, int Games, int Wins, double Minutes, int Pts, int Reb, int Ast, int Stl, int Blk, int Tov,
    int Fgm, int Fga, int Fg3m, int Fg3a, int Ftm, int Fta, int PlusMinus)
{
    public double? FgPct => Fga > 0 ? (double)Fgm / Fga : null;
    public double? Fg3Pct => Fg3a > 0 ? (double)Fg3m / Fg3a : null;
    public double? FtPct => Fta > 0 ? (double)Ftm / Fta : null;
    public double? TsPct => Fga + 0.44 * Fta is > 0 and var tries ? Pts / (2 * tries) : null;
}

/// <summary>Five players and how the team did with them on the court together.</summary>
/// <param name="Minutes">In the whole season.</param>
public sealed record Lineup(int TeamId, IReadOnlyList<int> Players, int Games, double Minutes, double Off, double Def)
{
    public double Net => Off - Def;
}

/// <summary>A team with a player on the court, and in the rest of its games' time.</summary>
public sealed record OnOffLine(int TeamId, int PlayerId, double OnMinutes, double OnOff, double OnDef, double OffMinutes, double OffOff, double OffDef)
{
    public double On => OnOff - OnDef;
    public double Off => OffOff - OffDef;
    /// <summary>How much better the team is with the player.</summary>
    public double Swing => On - Off;
}
