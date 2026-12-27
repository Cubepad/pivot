namespace Pivot.Core.Players;

/// <summary>Names with an initial, for narrow tables: "D. Booker", "G. Trent Jr.".</summary>
public static class ShortNames
{
    /// <summary>The short form of each name. Two that would read the same, like Jalen and Jaylin Williams, stay whole.</summary>
    public static IReadOnlyDictionary<string, string> Of(IEnumerable<string> names) => names.Distinct().GroupBy(Short)
        .SelectMany(g => g.Count() == 1 ? [(Name: g.First(), Short: g.Key)] : g.Select(n => (Name: n, Short: n)))
        .ToDictionary(n => n.Name, n => n.Short);

    private static string Short(string name)
    {
        var space = name.IndexOf(' ');
        return space <= 0 || space == name.Length - 1 ? name : $"{name[0]}. {name[(space + 1)..].TrimStart()}";
    }
}
