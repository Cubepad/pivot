using System.Globalization;
using System.Text.RegularExpressions;

namespace Pivot.Core.StatSearch;

/// <summary>Reads "this month", "last 10 games", "2023-24", "since 2020" and the like out of lower-case text.</summary>
internal static class StatPeriods
{
    private const string Months = "january|jan|february|feb|march|mar|april|apr|may|june|jun|july|jul|august|aug|september|sept|sep|october|oct|november|nov|december|dec";
    private const string Gap = " ~ ";

    private static readonly Regex LastGames = R(@"\b(?:in |over |for )?(?:the |his |their |its )?(?:last|past|previous|recent) (\d{1,2}) games?\b");
    private static readonly Regex LastSpan = R(@"\b(?:in |over |during |within )?(?:the )?(?:last|past|previous) (?:(\d{1,3}) )?(days?|weeks?|months?|seasons?|years?)\b");
    private static readonly Regex ThisSpan = R(@"\b(?:in |during |so far )?(?:this|the current|current) (week|month|season|year)(?: so far)?\b");
    private static readonly Regex Day = R(@"\b(today|tonight|yesterday|last night)\b");
    private static readonly Regex SeasonRange = R(@"\b(?:in |during |since |from )?(?:the )?((?:19|20)\d{2})[-/](\d{4}|\d{2})\b(?: season)?");
    private static readonly Regex EndingYear = R(@"\b(?:in |during )?(?:the )?((?:19|20)\d{2}) (?=(?:nba )?(?:season|regular season|playoffs?|postseason|finals|conference finals)\b)");
    private static readonly Regex YearRange = R(@"\b(?:between|from) ((?:19|20)\d{2}) (?:and|to|through|until) ((?:19|20)\d{2})\b");
    private static readonly Regex SinceYear = R(@"\b(?:since|after|from) (?:the )?((?:19|20)\d{2})\b(?! ?-)");
    private static readonly Regex Decade = R(@"\b(?:in |during )?(?:the )?((?:19|20)\d0|(?<!points (?:in )?(?:the )?)[015-9]0)s\b");
    private static readonly Regex Era = R(@"\b(?:in |during |since |of |from )?(?:the )?(play[- ]by[- ]play|box[- ]scores?|shot[- ]clock|modern) era\b");
    private static readonly Regex InYear = R(@"\b(?:in|during) ((?:19|20)\d{2})\b");
    private static readonly Regex OnDate = R($@"\b(?:on )?(?:({Months})\.? (\d{{1,2}})(?:st|nd|rd|th)?|(\d{{1,2}})(?:st|nd|rd|th)? (?:of )?({Months}))\b(?:,? ((?:19|20)\d{{2}}))?");
    private static readonly Regex IsoDate = R(@"\b(?:on )?((?:19|20)\d{2})-(\d{2})-(\d{2})\b");
    private static readonly Regex InMonth = R($@"\b(in|during|since|last|this) ({Months})\b(?: ((?:19|20)\d{{2}}))?");
    private static readonly Regex AllTime = R(@"\b(?:in |of )?(?:all[- ]?time|(?:nba |league )?history|(?:his |their |the |a )?careers?|ever)\b(?! high)");
    private static readonly Regex OneSeason = R(@"\b(?:in |during |over |for )?(?:a|any|one) (?:single |whole |full )?season\b|\bsingle[- ]season\b|\b(?:by|per|each|every) season\b");

    // "2016 and 2022", "2012-13 vs 2015-16", "2012 finals and 2016 finals": years with nothing but joining words between them.
    private static readonly Regex YearWord = R(@"(?<![-/\d>])\b((?:19|20)\d{2})(?:[-/](\d{2})(?!\d))?\b(?![-/%\d]| ?\{)");
    private static readonly Regex Between = R(@"^(?:[\s~,&]|\b(?:and|or|vs|versus|v|against|with|then|compared|to|the|his|their|in|nba|seasons?|regular|finals?|playoffs?|post[- ]?season|conference|eastern|western|semi[- ]?finals|first|second|round)\b)*(?:(?<=\b(?:and|vs|versus|against|with|to) )[a-z]+ (?:[a-z]+ )?(?:in )?)?$");
    private static readonly Regex Joining = R(@"\b(?:and|or|vs|versus|v|against|with|then|compared to|compared)\b|[,&]");
    private static readonly Regex OpenYear = R(@"\b(?:since|after|before|until|from|between|to|through) (?:the )?$|\b(?:" + Months + @")\.? (?:\d{1,2}(?:st|nd|rd|th)?,? )?$");
    private static readonly Regex SeasonSpan = R(@"(?<!\b(?:from|between) )(?<![-/\d])\b((?:19|20)\d{2}) ?(?:-|to|through|until) ?((?:19|20)\d{2})\b(?![-/%\d]| ?\{)");

    private static readonly Regex SlashedYears = R(@"(?<![-/\d])\b((?:19|20)\d{2})/((?:19|20)\d{2})\b(?![-/%\d])");

    private static StatPeriod? TakeSeveral(ref string text)
    {
        if (SeasonSpan.Match(text) is { Success: true } span && Int(span.Groups[2].Value) - Int(span.Groups[1].Value) is not (0 or 1))
        {
            text = text.Remove(span.Index, span.Length).Insert(span.Index, Gap);
            return SeasonsBetween(Int(span.Groups[1].Value), Int(span.Groups[2].Value));
        }
        // "2016/2022" is two seasons, "2015/2016" one.
        text = SlashedYears.Replace(text, m => Int(m.Groups[2].Value) == Int(m.Groups[1].Value) + 1 ? m.Value : $"{m.Groups[1].Value} and {m.Groups[2].Value}");
        var years = YearWord.Matches(text).ToList();
        if (years.Count < 2 || OpenYear.IsMatch(text[..years[0].Index])) return null;
        for (var i = 1; i < years.Count; i++)
        {
            var between = text[(years[i - 1].Index + years[i - 1].Length)..years[i].Index];
            if (!Between.IsMatch(between) || OpenYear.IsMatch(between) || Regex.IsMatch(between, @"^ to $")) return null;
        }
        // The rounds named between them still count.
        var (start, end) = (years[0].Index, years[^1].Index + years[^1].Length);
        text = text[..start] + Gap + Joining.Replace(YearWord.Replace(text[start..end], Gap), " ") + Gap + text[end..];
        return StatPeriod.Seasons(years.Select(y => Id(Int(y.Groups[1].Value) - (y.Groups[2].Success ? 0 : 1))));
    }

    /// <summary>The seasons that ended in these years and all between.</summary>
    public static StatPeriod SeasonsBetween(int a, int b)
    {
        var (first, last) = (Id(Math.Min(a, b) - 1), Id(Math.Max(a, b) - 1));
        return new StatPeriod($"{first} to {last}", FirstSeason: first, LastSeason: last);
    }

    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Takes the period out of <paramref name="text"/>. Null when it names none; bySeason for "in a season".</summary>
    public static StatPeriod? Take(ref string text, DateOnly today, out bool bySeason)
    {
        bySeason = false;
        if (OneSeason.IsMatch(text))
        {
            text = OneSeason.Replace(text, Gap);
            bySeason = true;
        }
        var current = Seasons.Current(today);
        var start = Seasons.StartYear(current);

        if (Cut(ref text, Era) is { } era)
            return Since(era.Groups[1].Value[0] switch { 'p' or 'm' => Seasons.PlayByPlayStartYear, 'b' => Seasons.BoxScoreStartYear, _ => 1954 });
        if (Cut(ref text, LastGames) is { } games)
            return new StatPeriod($"Last {games.Groups[1].Value} games", LastGames: Math.Clamp(Int(games.Groups[1].Value), 1, 82));
        if (TakeSeveral(ref text) is { } several) return several;
        if (Cut(ref text, IsoDate) is { } iso && Date(Int(iso.Groups[1].Value), Int(iso.Groups[2].Value), Int(iso.Groups[3].Value)) is { } isoDay)
            return OneDay(isoDay);
        if (Cut(ref text, SeasonRange) is { } season)
        {
            var from = Int(season.Groups[1].Value);
            var id = Id(from);
            if (season.Value.StartsWith("since", StringComparison.Ordinal))
                return new StatPeriod($"Since {id}", FirstSeason: id);
            return StatPeriod.Season(id);
        }
        if (Cut(ref text, EndingYear) is { } ending)
            return StatPeriod.Season(Id(Int(ending.Groups[1].Value) - 1));
        if (Cut(ref text, YearRange) is { } years)
        {
            var (a, b) = (Int(years.Groups[1].Value), Int(years.Groups[2].Value));
            return new StatPeriod($"{Math.Min(a, b)} to {Math.Max(a, b)}", new DateOnly(Math.Min(a, b), 1, 1), new DateOnly(Math.Max(a, b), 12, 31));
        }
        if (Cut(ref text, OnDate) is { } on)
        {
            var month = MonthNumber(on.Groups[1].Success ? on.Groups[1].Value : on.Groups[4].Value);
            var day = Int(on.Groups[2].Success ? on.Groups[2].Value : on.Groups[3].Value);
            if (on.Groups[5].Success)
            {
                if (Date(Int(on.Groups[5].Value), month, day) is { } exact) return OneDay(exact);
            }
            else
            {
                for (var y = today.Year; y >= today.Year - 8; y--)
                    if (Date(y, month, day) is { } d && d <= today) return OneDay(d);
            }
        }
        if (Cut(ref text, InMonth) is { } inMonth)
        {
            var month = MonthNumber(inMonth.Groups[2].Value);
            var year = inMonth.Groups[3].Success ? Int(inMonth.Groups[3].Value)
                : month < today.Month || (month == today.Month && inMonth.Groups[1].Value != "last") ? today.Year : today.Year - 1;
            var first = new DateOnly(year, month, 1);
            var name = first.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            return inMonth.Groups[1].Value == "since"
                ? new StatPeriod($"Since {name}", first)
                : new StatPeriod(name, first, first.AddMonths(1).AddDays(-1));
        }
        if (Cut(ref text, SinceYear) is { } since)
            return new StatPeriod($"Since {since.Groups[1].Value}", new DateOnly(Int(since.Groups[1].Value), 1, 1));
        if (Cut(ref text, Decade) is { } decade)
        {
            var n = Int(decade.Groups[1].Value);
            if (n < 100) n += n >= 50 ? 1900 : 2000;
            return new StatPeriod($"The {n}s", FirstSeason: Id(n), LastSeason: Id(n + 9)); // whole seasons, 1960-61 to 1969-70, so that season totals add up
        }
        if (Cut(ref text, InYear) is { } inYear)
        {
            var y = Int(inYear.Groups[1].Value);
            return new StatPeriod(inYear.Groups[1].Value, new DateOnly(y, 1, 1), new DateOnly(y, 12, 31));
        }
        if (Cut(ref text, Day) is { } dayWord)
            return dayWord.Value is "yesterday" or "last night"
                ? new StatPeriod("Yesterday", today.AddDays(-1), today.AddDays(-1))
                : new StatPeriod("Today", today, today);
        if (Cut(ref text, ThisSpan) is { } span)
        {
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            return span.Groups[1].Value switch
            {
                "week" => new StatPeriod("This week", monday, today),
                "month" => new StatPeriod("This month", new DateOnly(today.Year, today.Month, 1), today),
                _ => StatPeriod.Season(current, "This season"),
            };
        }
        if (Cut(ref text, LastSpan) is { } last)
        {
            var n = last.Groups[1].Success ? Math.Clamp(Int(last.Groups[1].Value), 1, 400) : 0;
            var unit = last.Groups[2].Value.TrimEnd('s');
            if (n == 0)
            {
                var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                var month = new DateOnly(today.Year, today.Month, 1);
                return unit switch
                {
                    "day" => new StatPeriod("Yesterday", today.AddDays(-1), today.AddDays(-1)),
                    "week" => new StatPeriod("Last week", monday.AddDays(-7), monday.AddDays(-1)),
                    "month" => new StatPeriod("Last month", month.AddMonths(-1), month.AddDays(-1)),
                    _ => StatPeriod.Season(Id(start - 1), "Last season"),
                };
            }
            var label = $"Last {n} {unit}{(n == 1 ? "" : "s")}";
            return unit switch
            {
                "day" => new StatPeriod(label, today.AddDays(-n), today),
                "week" => new StatPeriod(label, today.AddDays(-7 * n), today),
                "month" => new StatPeriod(label, today.AddMonths(-n), today),
                _ => new StatPeriod(label, FirstSeason: Id(Math.Max(Seasons.FirstStartYear, start - n + 1)), LastSeason: current),
            };
        }
        if (Cut(ref text, AllTime) is not null) return StatPeriod.AllTime;
        return bySeason ? StatPeriod.AllTime : null;
    }

    private static StatPeriod Since(int startYear) => new($"Since {Id(startYear)}", FirstSeason: Id(startYear));

    private static Match? Cut(ref string text, Regex pattern)
    {
        var m = pattern.Match(text);
        if (!m.Success) return null;
        text = text[..m.Index] + Gap + text[(m.Index + m.Length)..];
        return m;
    }

    private static StatPeriod OneDay(DateOnly d) => new(d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), d, d);

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    private static string Id(int startYear) => $"{startYear}-{(startYear + 1) % 100:00}";

    private static int MonthNumber(string word) =>
        Array.FindIndex(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames, m => m.StartsWith(word[..3], StringComparison.OrdinalIgnoreCase)) + 1;

    private static DateOnly? Date(int year, int month, int day) =>
        month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
}
