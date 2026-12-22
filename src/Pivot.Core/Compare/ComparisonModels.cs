using Pivot.Core.Data;

namespace Pivot.Core.Compare;

/// <param name="Gaps">What official season totals add to the games' missing stats.</param>
/// <param name="Partial">The career's first seasons aren't downloaded yet.</param>
public record ComparedPlayer(int PlayerId, string Name, int FromYear, IReadOnlyList<PlayerGameRow> Games, DateOnly? BirthDate,
    IReadOnlyList<SeasonGap>? Gaps = null, bool Partial = false);

public record StatRow(string Key, IReadOnlyList<double?> Values, IReadOnlyList<int> LeaderIndexes);

public record Series(int PlayerId, string Name, IReadOnlyList<(double X, double Y)> Points);

public record SeasonResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<int> GamesPlayed, IReadOnlyList<Series> LastTen);

public record H2HGame(string GameId, DateOnly Date, string Season, string SeasonType, IReadOnlyList<int> TeamIds, IReadOnlyList<int?> Points);

public record HeadToHeadResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<H2HGame> Games);

public enum CareerAxis { Age, SeasonOfCareer }

public record CareerResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<Series> BySeason, CareerAxis Axis, IReadOnlyList<int> PartialCareerPlayerIds);
