namespace Pivot.Core.Games;

/// <summary>Wording for where a game is played.</summary>
public static class ArenaText
{
    /// <summary>"TD Garden, Boston"; the arena alone when its city is unknown or already in its name; empty without an arena.</summary>
    public static string For(string? arena, string? city)
    {
        if (string.IsNullOrWhiteSpace(arena)) return "";
        return string.IsNullOrWhiteSpace(city) || arena.Contains(city, StringComparison.OrdinalIgnoreCase) ? arena : $"{arena}, {city}";
    }
}
