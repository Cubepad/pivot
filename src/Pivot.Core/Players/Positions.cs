namespace Pivot.Core.Players;

/// <summary>Players' positions as NBA.com's player index writes them: "G", "F-C".</summary>
public static class Positions
{
    /// <summary>"Guard", "Forward-Center"; "" when there is none. A letter it doesn't know stays as it is.</summary>
    public static string Name(string? position) => string.Join("-", (position ?? "").Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(p => p switch { "G" => "Guard", "F" => "Forward", "C" => "Center", _ => p }));
}
