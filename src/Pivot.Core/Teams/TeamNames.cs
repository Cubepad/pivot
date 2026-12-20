using Pivot.Core.Data;

namespace Pivot.Core.Teams;

/// <summary>Visible team names. Sync stores City "" and the full name in Name ("Seattle SuperSonics"), so names
/// must never be built by plain concatenation.</summary>
public static class TeamNames
{
    /// <summary>The trimmed name when the city is empty or the name already starts with it, else "{City} {Name}".</summary>
    public static string Display(string? city, string? name)
    {
        var c = city?.Trim() ?? "";
        var n = name?.Trim() ?? "";
        if (c.Length == 0) return n;
        if (n.Length == 0) return c;
        if (n.Equals(c, StringComparison.Ordinal) || n.StartsWith(c + " ", StringComparison.Ordinal)) return n;
        return $"{c} {n}";
    }

    public static string Display(TeamSeason t) => Display(t.City, t.Name);

    /// <summary>Joins adjacent spans whose display names are equal (keeping the first span's names and abbreviation).</summary>
    public static IReadOnlyList<FranchiseSpan> MergeSpans(IReadOnlyList<FranchiseSpan> spans)
    {
        var merged = new List<FranchiseSpan>();
        foreach (var s in spans)
        {
            if (merged.Count > 0 && Display(merged[^1].City, merged[^1].Name) == Display(s.City, s.Name))
                merged[^1] = merged[^1] with { LastSeason = s.LastSeason };
            else merged.Add(s);
        }
        return merged;
    }
}
