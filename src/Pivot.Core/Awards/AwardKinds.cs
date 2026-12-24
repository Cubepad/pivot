using System.Globalization;

namespace Pivot.Core.Awards;

/// <summary>An award Pivot knows. <see cref="Often"/>: given out many times a season, so it is counted rather than listed.</summary>
public sealed record AwardKind(string Code, string Name, string Plural, bool Often = false);

/// <summary>A player's award in one season. <see cref="Season"/> is a plain year for the Olympics and the Hall of Fame.</summary>
/// <param name="TeamNo">1 for All-NBA First Team and so on; null when the award has no teams.</param>
/// <param name="Times">How many times that season: above 1 only for weekly and monthly awards.</param>
/// <param name="Dates">When, for those: "2004-11-01,2005-01-01", oldest first. A month is its first day. Empty when NBA.com doesn't say.</param>
public sealed record PlayerAward(int PlayerId, string Award, string Season, int? TeamNo, string Team, int Times, string Dates = "")
{
    public int EndYear => AwardKinds.EndYear(Season);

    /// <summary>"November" for one month, "Nov, Jan" for more, "Nov 14, Nov 28" for weeks; empty when it isn't known.</summary>
    public string When
    {
        get
        {
            var days = Dates.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList();
            var format = Award == AwardKinds.PlayerOfTheWeek ? "MMM d" : days.Count == 1 ? "MMMM" : "MMM";
            return string.Join(", ", days.Select(d => d.ToString(format, CultureInfo.InvariantCulture)));
        }
    }
}

/// <summary>Every kind of award, most prestigious first, and how NBA.com words them.</summary>
public static class AwardKinds
{
    public const string Mvp = "MVP", FinalsMvp = "FMVP", Champion = "CHAMPION", AllStar = "ALLSTAR", AllNba = "ALLNBA", AllDefensive = "ALLDEF",
        AllRookie = "ALLROOKIE", Rookie = "ROY", Defender = "DPOY", HallOfFame = "HOF", CupTeam = "CUPTEAM", PlayerOfTheWeek = "POTW";

    public static readonly IReadOnlyList<AwardKind> All =
    [
        new(Mvp, "MVP", "MVPs"),
        new(FinalsMvp, "Finals MVP", "Finals MVPs"),
        new(Champion, "Champion", "Championships"),
        new(Defender, "Defensive Player of the Year", "Defensive Player of the Year awards"),
        new(AllNba, "All-NBA", "All-NBA teams"),
        new(AllStar, "All-Star", "All-Star selections"),
        new("ASMVP", "All-Star Game MVP", "All-Star Game MVPs"),
        new(AllDefensive, "All-Defensive", "All-Defensive teams"),
        new(Rookie, "Rookie of the Year", "Rookie of the Year awards"),
        new("6MOY", "Sixth Man of the Year", "Sixth Man of the Year awards"),
        new("MIP", "Most Improved Player", "Most Improved Player awards"),
        new("CPOY", "Clutch Player of the Year", "Clutch Player of the Year awards"),
        new("CFMVP", "Conference Finals MVP", "Conference Finals MVPs"),
        new("CUPMVP", "NBA Cup MVP", "NBA Cup MVPs"),
        new(CupTeam, "NBA Cup All-Tournament", "NBA Cup All-Tournament teams"),
        new(AllRookie, "All-Rookie", "All-Rookie teams"),
        new(HallOfFame, "Hall of Fame", "Hall of Fame inductions"),
        new("GOLD", "Olympic gold", "Olympic gold medals"),
        new("SILVER", "Olympic silver", "Olympic silver medals"),
        new("BRONZE", "Olympic bronze", "Olympic bronze medals"),
        new("COMEBACK", "Comeback Player of the Year", "Comeback Player of the Year awards"),
        new("SPORT", "Sportsmanship Award", "Sportsmanship Awards"),
        new("CITIZEN", "Citizenship Award", "Citizenship Awards"),
        new("POTM", "Player of the Month", "Player of the Month awards", true),
        new("DPOTM", "Defensive Player of the Month", "Defensive Player of the Month awards", true),
        new("ROTM", "Rookie of the Month", "Rookie of the Month awards", true),
        new(PlayerOfTheWeek, "Player of the Week", "Player of the Week awards", true),
    ];

    private static readonly Dictionary<string, (AwardKind Kind, int Rank)> ByCode = All.Select((k, i) => (k, i)).ToDictionary(x => x.k.Code, x => (x.k, x.i));

    public static AwardKind Get(string code) => ByCode[code].Kind;

    public static int Rank(string code) => ByCode.TryGetValue(code, out var x) ? x.Rank : int.MaxValue;

    /// <summary>NBA.com's wording to a code; null for awards Pivot leaves out (Sporting News, IBM) or doesn't know.</summary>
    public static string? CodeOf(string description)
    {
        bool Has(string s) => description.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("Sporting News") || Has("IBM")) return null;
        if (Has("Most Valuable Player"))
            return Has("All-Star") ? "ASMVP" : Has("Conference Finals") ? "CFMVP" : Has("Finals") ? FinalsMvp : Has("Cup") || Has("Tournament") ? "CUPMVP" : Mvp;
        if (Has("All-Tournament")) return CupTeam;
        if (Has("All-NBA")) return AllNba;
        if (Has("All-Defensive")) return AllDefensive;
        if (Has("All-Rookie")) return AllRookie;
        if (Has("All-Star")) return AllStar;
        if (Has("Champion")) return Champion;
        if (Has("of the Month")) return Has("Defensive") ? "DPOTM" : Has("Rookie") ? "ROTM" : "POTM";
        if (Has("of the Week")) return PlayerOfTheWeek;
        if (Has("Defensive Player of the Year")) return Defender;
        if (Has("Rookie of the Year")) return Rookie;
        if (Has("Sixth Man")) return "6MOY";
        if (Has("Most Improved")) return "MIP";
        if (Has("Clutch")) return "CPOY";
        if (Has("Comeback")) return "COMEBACK";
        if (Has("Hall of Fame")) return HallOfFame;
        if (Has("Olympic")) return Has("Gold") ? "GOLD" : Has("Silver") ? "SILVER" : Has("Bronze") ? "BRONZE" : null;
        if (Has("Sportsmanship")) return "SPORT";
        return Has("Citizenship") ? "CITIZEN" : null;
    }

    /// <summary>"2003-04" → 2004, "2008" → 2008; 0 when there is no year to read.</summary>
    public static int EndYear(string season) =>
        season.Length < 4 || !int.TryParse(season[..4], out var year) ? 0 : season.Length > 4 ? year + 1 : year;

    /// <summary>"All-NBA First Team"; just the name for awards without teams.</summary>
    public static string Title(string code, int? teamNo) =>
        Get(code).Name + (teamNo switch { 1 => " First Team", 2 => " Second Team", 3 => " Third Team", _ => "" });
}
