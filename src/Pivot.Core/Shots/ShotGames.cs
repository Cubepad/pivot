using Pivot.Core.Data;

namespace Pivot.Core.Shots;

/// <summary>The game a shot was taken in, as seen by the shooter's team.</summary>
/// <param name="Versus">"vs Boston Celtics" at home, "at Boston Celtics" away.</param>
public sealed record ShotGame(string GameId, string Versus, DateOnly Date);

public static class ShotGames
{
    /// <summary>The games of a chart's shots, by the shot's game and team. One that isn't stored is left out.</summary>
    public static IReadOnlyDictionary<(int Game, int Team), ShotGame> Of(PivotDb db, IEnumerable<Shot> shots)
    {
        var wanted = shots.Where(s => s.Game != 0).Select(s => (s.Game, s.TeamId)).ToHashSet();
        var games = db.GetGames(wanted.Select(w => Shot.GameId(w.Game)).Distinct()).ToDictionary(g => g.GameId);
        var found = new Dictionary<(int, int), ShotGame>();
        foreach (var (game, team) in wanted)
            if (games.TryGetValue(Shot.GameId(game), out var g))
                found[(game, team)] = new ShotGame(g.GameId, team == g.HomeTeamId ? $"vs {g.AwayName}" : $"at {g.HomeName}", g.Date);
        return found;
    }
}
