namespace Pivot.Core.Data;

public record TeamSeason(int TeamId, string Season, string City, string Name, string Abbreviation);

public record Player(int PlayerId, string Name, int FromYear, int ToYear);

public record Game(string GameId, string Season, string SeasonType, DateOnly Date, int HomeTeamId, int AwayTeamId, int? HomePts, int? AwayPts);

/// <summary>A player's box score line. Null is a stat nobody recorded, which happens only before 1996-97.</summary>
public record PlayerGameLine(string GameId, int PlayerId, int TeamId, double? Min, int Pts, int? Reb, int? Oreb, int? Dreb, int? Ast, int? Stl, int? Blk, int? Tov, int? Pf, int Fgm, int? Fga, int? Fg3m, int? Fg3a, int Ftm, int? Fta, int? PlusMinus)
{
    /// <summary>False for a player listed with no minutes. The logs list only players who played, so unknown minutes count.</summary>
    public bool Played => Min is null or > 0;

    /// <summary>The exact time played, which the logs round to whole minutes. Null until NBA.com's is fetched, and before 1996-97.</summary>
    public int? Seconds { get; init; }
}

/// <summary>A team's box score line. Null is a stat nobody recorded, as in <see cref="PlayerGameLine"/>.</summary>
public record TeamGameLine(string GameId, int TeamId, bool IsHome, bool Won, int Pts, int? Reb, int? Oreb, int? Dreb, int? Ast, int? Stl, int? Blk, int? Tov, int? Pf, int Fgm, int? Fga, int? Fg3m, int? Fg3a, int Ftm, int? Fta, int? PlusMinus);

/// <summary>
/// What a season's official totals add to a player's game logs for one stat: the total over the <paramref name="Games"/>
/// games whose log lacks it. For a rate ("FG%") <paramref name="Value"/> holds the tries and <paramref name="Made"/> the makes.
/// </summary>
/// <param name="TeamId">The only team the player had games for that season, else 0.</param>
public sealed record SeasonGap(int PlayerId, string Season, string SeasonType, int TeamId, string Stat, int Games, double Value, double Made = 0);

/// <summary>A player's official totals for a season (leagueleaders). Null is a stat the league didn't keep.</summary>
public sealed record OfficialTotals(int PlayerId, int Games, IReadOnlyDictionary<string, double?> Stats);

public record StandingRow(string Season, int TeamId, string Conference, int ConfRank, int Wins, int Losses, double WinPct, double GamesBack, string Home, string Road, string Last10, string Streak);

public record SeasonSyncState(string Season, string SeasonType, DateTimeOffset? CompletedAt, string? LastError);

public record PlayerBio(int PlayerId, DateOnly? BirthDate, string Position, string Height, string Weight, string College, string Country, int? DraftYear, int? DraftRound, int? DraftNumber, DateTimeOffset FetchedAt);

/// <param name="Seasons">Each player's season, aligned with <paramref name="PlayerIds"/>; null means "use the player's default".</param>
public record SavedComparison(long Id, string Name, IReadOnlyList<int> PlayerIds, IReadOnlyList<string?> Seasons, string Mode, DateTimeOffset CreatedAt);

/// <summary>A player's averages, and the last team and season they cover.</summary>
public sealed record PlayerAverages(double Pts, double? Reb, double? Ast, int TeamId, string Season);

public record PlayerGameRow(PlayerGameLine Line, string Season, string SeasonType, DateOnly Date, int OpponentTeamId, bool IsHome, bool Won, int? TeamFga, int? TeamFta, int? TeamTov, double? TeamMin, double? Score = null);

/// <param name="StartUtc">Scheduled tip-off, from the league schedule; null when unknown.</param>
/// <param name="Status">League schedule status (see <see cref="GameStatus"/>); null for games only seen in a game log.</param>
/// <param name="Label">The league schedule's label ("Emirates NBA Cup"); null when it has none or none was stored.</param>
/// <param name="SubLabel">The label's second part ("East Group A").</param>
public record GameSummary(string GameId, string Season, string SeasonType, DateOnly Date, int HomeTeamId, string HomeAbbr, string HomeName, int? HomePts, int AwayTeamId, string AwayAbbr, string AwayName, int? AwayPts,
    DateTimeOffset? StartUtc = null, int? Status = null, string? Label = null, string? SubLabel = null,
    string? Arena = null, string? ArenaCity = null);

/// <summary>A game that has tipped off and has no result stored yet.</summary>
public sealed record AwaitedGame(string GameId, DateOnly Date, int HomeTeamId, int AwayTeamId);

/// <summary>A game from the league schedule (scheduleleaguev2): played or not, without points.</summary>
/// <param name="Date">The game's day in Eastern time, as in the game logs.</param>
/// <param name="StartUtc">Tip-off; null when unknown or TBD.</param>
/// <param name="Status">1 scheduled, 2 live, 3 final, 4 postponed (see <see cref="GameStatus"/>).</param>
public record ScheduledGame(string GameId, string Season, string SeasonType, DateOnly Date, int HomeTeamId, int AwayTeamId,
    DateTimeOffset? StartUtc, int Status, string? Label = null, string? SubLabel = null,
    string? Arena = null, string? ArenaCity = null);

/// <summary>scheduleleaguev2's gameStatus values, plus Pivot's own <see cref="Postponed"/>.</summary>
public static class GameStatus
{
    public const int Scheduled = 1;
    public const int Live = 2;
    public const int Final = 3;
    /// <summary>Not an NBA.com gameStatus: Pivot stores 4 when the schedule's postponedStatus is "Y".</summary>
    public const int Postponed = 4;
}

public record BoxLine(PlayerGameLine Line, string Name, double? Score = null);

/// <summary>A game's highest performance score.</summary>
public sealed record TopScore(int PlayerId, string Name, int TeamId, double Score);

public record StarterInfo(int PlayerId, int TeamId, bool Starter, string Position);

/// <param name="FlowFetchedAt">When the flow was last saved or marked unavailable.</param>
public record GameDetailsState(bool StartersCached, bool FlowCached, bool FlowUnavailable, DateTimeOffset? FlowFetchedAt = null);

/// <param name="Pts">Null (with OppPts) when the game is not final. Line/OppLine are null when their team_game_lines row is missing.</param>
/// <param name="TeamMinutes">Sum of the team's player minutes in the game, at least 240.</param>
public record TeamGameRow(int TeamId, string GameId, string Season, string SeasonType, DateOnly Date, bool IsHome, int OppTeamId, string OppAbbr, int? Pts, int? OppPts, TeamGameLine? Line, TeamGameLine? OppLine, double TeamMinutes);

/// <summary>
/// A player's season with a team. Null is a stat most of the games lack. Where only some do, the figure is what the others
/// average times <paramref name="Games"/>, and makes and tries come from the games with both, so averages and percentages are right.
/// </summary>
public record RosterLine(int PlayerId, string Name, int Games, double? Min, double Pts, double? Reb, double? Ast, double? Stl, double? Blk, double? Tov, double? Fgm, double? Fga, double? Fg3m, double? Fg3a, double? Ftm, double? Fta, double? PlusMinus, double? Score = null, string Position = "");

public record FranchiseSpan(string City, string Name, string Abbreviation, string FirstSeason, string LastSeason);
