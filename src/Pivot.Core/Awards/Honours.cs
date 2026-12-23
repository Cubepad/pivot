namespace Pivot.Core.Awards;

/// <summary>One award with every season the player won it, for the player's page.</summary>
public sealed record Honour(AwardKind Kind, int Times, IReadOnlyList<string> Seasons)
{
    /// <summary>"4× MVP", or "MVP" for a single one.</summary>
    public string Text => Times == 1 ? Kind.Name : $"{Times}\u00d7 {Kind.Name}";

    /// <summary>What a search for the whole list asks.</summary>
    public string Question(string player) => $"{player} {Kind.Name}";

    public static IReadOnlyList<Honour> From(IEnumerable<PlayerAward> awards) => awards.GroupBy(a => a.Award)
        .OrderBy(g => AwardKinds.Rank(g.Key))
        .Select(g => new Honour(AwardKinds.Get(g.Key), g.Sum(a => a.Times), g.OrderBy(a => a.EndYear).Select(a => a.Season).ToList())).ToList();
}

/// <summary>A draft pick. Numbers are null where nobody recorded them. <see cref="Origin"/> is the college, club or school.</summary>
public sealed record DraftPick(int PlayerId, string Name, int Year, int? Round, int? Pick, int? Overall, int TeamId, string Team, string Origin);
