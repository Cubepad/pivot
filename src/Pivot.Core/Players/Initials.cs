namespace Pivot.Core.Players;

public static class Initials
{
    /// <summary>The first letter of the first word and of the last word, upper-cased. One word gives one letter; blank gives "".</summary>
    public static string From(string? name)
    {
        var words = (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "";
        var first = char.ToUpperInvariant(words[0][0]).ToString();
        return words.Length == 1 ? first : first + char.ToUpperInvariant(words[^1][0]);
    }
}
