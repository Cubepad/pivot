namespace Pivot.Core.Stats;

public static class Ages
{
    /// <summary>Age on 1 February of the season's end year ("2005-06" → 1 Feb 2006).</summary>
    public static int? AgeInSeason(DateOnly? birthDate, string season)
    {
        if (birthDate is null || season.Length < 4 || !int.TryParse(season.AsSpan(0, 4), out var startYear))
            return null;
        var ref1 = new DateOnly(startYear + 1, 2, 1);
        var b = birthDate.Value;
        var age = ref1.Year - b.Year;
        if (ref1 < b.AddYears(age)) age--;
        return age;
    }
}
