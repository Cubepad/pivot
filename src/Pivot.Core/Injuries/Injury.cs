using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.Injuries;

/// <summary>A player who is hurt or away, in ESPN's words.</summary>
/// <param name="PlayerId">0 for somebody Pivot doesn't know, such as a rookie hurt before the season.</param>
/// <param name="Status">"Out", "Day-To-Day", "Out for the season" or whatever else ESPN says.</param>
/// <param name="Part">"Foot", or a reason such as "Illness"; empty when ESPN doesn't say.</param>
/// <param name="Detail">"Fracture"; empty when ESPN doesn't say.</param>
/// <param name="Side">"Left" or "Right"; empty when it doesn't matter.</param>
/// <param name="Returns">The day ESPN expects them back, which is a guess.</param>
/// <param name="Reported">When ESPN last wrote about it.</param>
public sealed record Injury(int PlayerId, string Name, int TeamId, string Status, string Part, string Detail, string Side, DateOnly? Returns, DateTimeOffset? Reported)
{
    public const string ForTheSeason = "Out for the season";

    /// <summary>Not expected to play; false for somebody who may.</summary>
    public bool IsOut => !IsDayToDay;

    public bool IsDayToDay => Status.Equals("Day-To-Day", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Out", "Day-to-day".</summary>
    public string StatusText => IsDayToDay ? "Day-to-day" : Status;

    /// <summary>"Out · foot · about 11 Jan". The day is left out once it has passed, and for a whole season.</summary>
    public string Text(DateOnly today, CultureInfo? culture = null)
    {
        var parts = new List<string> { StatusText };
        if (Part.Length > 0) parts.Add(Lower(Part));
        if (Back(today) is { } day) parts.Add("about " + day.ToString(day.Year == today.Year || day < today.AddMonths(6) ? "d MMM" : "MMM yyyy", culture ?? CultureInfo.CurrentCulture));
        return string.Join(" · ", parts);
    }

    /// <summary>"Left foot fracture. Expected back about 11 January. ESPN, 28 December."</summary>
    public string Tip(DateOnly today, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var what = string.Join(" ", new[] { Side, Lower(Part), Lower(Detail) }.Where(s => s.Length > 0));
        var tip = what.Length == 0 ? StatusText + "." : $"{char.ToUpper(what[0], culture)}{what[1..]}.";
        if (Back(today) is { } day) tip += $" Expected back about {day.ToString("d MMMM", culture)}.";
        else if (Status == ForTheSeason) tip += " Out for the season.";
        return tip + (Reported is { } at ? $" ESPN, {at.ToLocalTime().ToString("d MMMM", culture)}." : " From ESPN.");
    }

    /// <summary>How it is shown in a list.</summary>
    /// <param name="abbreviation">The team's, where the list has several; else empty.</param>
    public InjuryItem Item(DateOnly today, string season, string abbreviation = "", CultureInfo? culture = null) =>
        new(PlayerId, TeamId, season, abbreviation, Name, Text(today, culture), Tip(today, culture), IsOut);

    private DateOnly? Back(DateOnly today) => Status != ForTheSeason && Returns is { } day && day >= today ? day : null;

    /// <summary>"Lower Leg" → "lower leg"; "ACL" and "Achilles" stay as they are.</summary>
    private static string Lower(string text) => string.Join(' ', text.Split(' ').Select(w => w == "Achilles" || w.Length > 1 && w == w.ToUpperInvariant() ? w : w.ToLowerInvariant()));
}

/// <summary>A line of an injury list: "Out · foot · about 11 Jan".</summary>
public sealed record InjuryItem(int PlayerId, int TeamId, string Season, string Abbreviation, string Name, string Text, string Tip, bool IsOut)
{
    /// <summary>The team's abbreviation first, where there is one.</summary>
    public string Line => Abbreviation.Length > 0 ? $"{Abbreviation} · {Text}" : Text;

    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => $"{Name}: {Line.Replace(" · ", ", ")}";
}

/// <summary>Everyone who is hurt or away.</summary>
public sealed class InjuryList(IReadOnlyList<Injury> injuries)
{
    public static readonly InjuryList Empty = new([]);

    private readonly Dictionary<int, Injury> _byPlayer = injuries.Where(i => i.PlayerId > 0).GroupBy(i => i.PlayerId).ToDictionary(g => g.Key, g => g.First());

    public IReadOnlyList<Injury> All => injuries;

    /// <summary>Null for a healthy player.</summary>
    public Injury? this[int playerId] => _byPlayer.GetValueOrDefault(playerId);

    /// <summary>One team's, those who play most first: who is missed says more than how many are.</summary>
    public IReadOnlyList<Injury> Of(PivotDb db, int teamId, string season)
    {
        var mine = injuries.Where(i => i.TeamId == teamId).ToList();
        if (mine.Count < 2) return mine;
        var minutes = db.GetUsualMinutes(mine.Select(i => i.PlayerId).Where(id => id > 0).ToList(), season);
        return mine.OrderByDescending(i => minutes.GetValueOrDefault(i.PlayerId)).ThenBy(i => i.Name, StringComparer.CurrentCulture).ToList();
    }
}
