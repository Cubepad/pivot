namespace Pivot.Core.Stats;

public static class Ages
{
    /// <summary>Age on 1 February of the season's end year ("2005-06" → 1 Feb 2006).</summary>
    public static int? AgeInSeason(DateOnly? birthDate, string season)
    {
        if (birthDate is null || season.Length < 4 || !int.TryParse(season.AsSpan(0, 4), out var startYear))
            return null;
        return AgeOn(birthDate, new DateOnly(startYear + 1, 2, 1));
    }

    /// <summary>Age in whole years on <paramref name="day"/>; null without a birth date.</summary>
    public static int? AgeOn(DateOnly? birthDate, DateOnly day)
    {
        if (birthDate is not { } b) return null;
        var age = day.Year - b.Year;
        if (day < b.AddYears(age)) age--;
        return age;
    }
}
