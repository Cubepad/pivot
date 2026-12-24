using System.Globalization;
using System.Text.RegularExpressions;
using Pivot.Core.Awards;
using Pivot.Core.Data;

namespace Pivot.Core.StatSearch;

public enum HonourShow { Awards, Counts, Draft }

/// <summary>A question about awards or the draft, understood. Years are the ones seasons end in: 2004 is 2003-04.</summary>
public sealed record HonourQuery(HonourShow Show)
{
    /// <summary>The award asked for; null for all of them.</summary>
    public string? Award { get; init; }
    public int? TeamNo { get; init; }
    public IReadOnlyList<NamedId> Players { get; init; } = [];
    public NamedId? Team { get; init; }
    public int? FirstYear { get; init; }
    public int? LastYear { get; init; }
    /// <summary>What the question called the period, for its chip.</summary>
    public string Period { get; init; } = "";
    /// <summary>Counts: only players who won it at least this often.</summary>
    public int MinTimes { get; init; }
    public int? Round { get; init; }
    /// <summary>The draft: overall picks from this one to <see cref="LastPick"/>.</summary>
    public int? FirstPick { get; init; }
    public int? LastPick { get; init; }
    /// <summary>The draft: only players from this college, club or school.</summary>
    public string? Origin { get; init; }
}

/// <summary>What was read, with the words that weren't understood and why, where that is known.</summary>
public sealed record HonourParse(HonourQuery Query, IReadOnlyList<string> Unread, IReadOnlyList<string> Missing);

/// <summary>
/// Reads questions about awards and the draft: "which years was lebron an all star", "who won mvp in 2011", "most finals mvps",
/// "first overall picks since 2010". Anything else, and any question that also limits a stat, is left to <see cref="StatQueryParser"/>.
/// </summary>
public static class HonourQuestions
{
    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Longest and most specific first.
    private static readonly (Regex Words, string Code)[] AwardWords = new (string, string)[]
    {
        (@"\ball[- ]?stars?(?: game)? (?:mvps?|most valuable players?)\b", "ASMVP"),
        (@"\b(?:(?:western|eastern|west|east) )?(?:conference|conf|western|eastern|west|east) finals? mvps?\b", "CFMVP"),
        (@"\b(?:nba |emirates )?(?:cup|in[- ]season tournament) mvps?\b", "CUPMVP"),
        (@"\b(?:(?:nba |emirates )?(?:cup|in[- ]season tournament) )?all[- ]tournament(?: teams?)?\b", AwardKinds.CupTeam),
        (@"\b(?:(?:nba )?finals?|playoffs?) (?:mvps?|most valuable players?)\b|\bfmvps?\b", AwardKinds.FinalsMvp),
        (@"\b(?:regular season )?mvps?\b|\bmost valuable players?\b", AwardKinds.Mvp),
        (@"\bdefensive players? of the month\b", "DPOTM"), (@"\brookies? of the month\b", "ROTM"),
        (@"\bplayers? of the month\b|\bpotms?\b", "POTM"), (@"\bplayers? of the week\b|\bpotws?\b", "POTW"),
        (@"\bdefensive players? of the year\b|\bdpoys?\b", AwardKinds.Defender),
        (@"\brookies? of the years?\b|\broty\b|\broy\b(?! [a-z]*(?:hibbert|rogers))", AwardKinds.Rookie),
        (@"\b(?:sixth|6th) (?:man|men)(?: of the years?)?\b|\b6(?:th)?moy\b|\bsmoy\b", "6MOY"),
        (@"\bmost improved(?: players?)?\b|\bmips?\b", "MIP"), (@"\bclutch players? of the years?\b|\bcpoy\b", "CPOY"),
        (@"\bcomeback players? of the years?\b", "COMEBACK"),
        (@"\ball[- ]?nba\b", AwardKinds.AllNba), (@"\ball[- ]?defen[sc]ive\b|\ball[- ]?defen[sc]e\b", AwardKinds.AllDefensive), (@"\ball[- ]?rookie\b", AwardKinds.AllRookie),
        (@"\ball[- ]?stars?\b(?! (?:break|weekend|games?\b))(?: (?:selections?|appearances?|nods?|nominations?))?", AwardKinds.AllStar),
        (@"\bhall of fame(?:rs?)?\b|\bhofs?(?:ers?)?\b", AwardKinds.HallOfFame),
        (@"\bolympic gold(?: medals?)?\b|\bgold medals?\b", "GOLD"), (@"\bolympic silver(?: medals?)?\b|\bsilver medals?\b", "SILVER"), (@"\bolympic bronze(?: medals?)?\b|\bbronze medals?\b", "BRONZE"),
        (@"\bsportsmanship\b", "SPORT"), (@"\bcitizenship\b", "CITIZEN"),
    }.Select(x => (R(x.Item1), x.Item2)).ToArray();

    // "Champions of 2016" is a team, which the stats reader knows: rings only count with a player, or when they are counted.
    private static readonly Regex Rings = R(@"\b(?:(?:nba )?(?:championships?|champions?|titles?)|championship rings?|rings?|chips?)\b(?! (?:runs?|games?|series))");
    private static readonly Regex AnyAward = R(@"\b(?:awards?|accolades?|honou?rs?|trophy|trophies|achievements?|hardware)\b");
    private static readonly Regex TeamWord = R(@"\b(first|second|third|1st|2nd|3rd)[- ]teams?(?:ers?)?\b|\b(?:teams?|squads?)\b");
    private static readonly Regex Selections = R(@"\b(?:selections?|selected|appearances?|winners?|won|wins?|winning|named|voted|earned|inducted|inductees?|inductions?|members?|made it|of all[- ]?time|ever|multiple|times)\b");

    private static readonly Regex DraftWord = R(@"\bdraft(?:ed|s|ees?|ing)?\b(?: (?:class|classes|night|board|history|picks?|position))?|\blottery picks?\b|\b(?:over ?all|1st|first|number (?:one|1)|no\.? ?1|# ?1|top \d+) (?:over ?all )?picks?\b|\b(?:first|second|1st|2nd)[- ]round(?:ers?| picks?)\b|\bpicked\b");
    private static readonly Regex Undrafted = R(@"\bundrafted\b");
    private static readonly Regex Race = R(@"\b(?:race|ladder|odds|favou?rites?|candidates?|contenders?)\b"); // this season's stats, not past winners
    private static readonly Regex TopPicks = R(@"\btop (\d{1,2})(?: overall)?(?: draft)?(?: picks?)?\b|\b(?:first|1st) (\d{1,2}) picks\b");
    private static readonly Regex Lottery = R(@"\blottery(?: picks?)?\b");
    private static readonly Regex RoundWord = R(@"\b(first|second|third|1st|2nd|3rd)[- ]round(?:ers?| picks?)?\b");
    private static readonly Regex PickNumber = R(@"(?:\b(?:number|no\.?)|#) ?(\d{1,3}|one|two|three|four|five|six|seven|eight|nine|ten)\b(?: (?:over ?all))?(?: draft)?(?: picks?)?|\b(?:pick|picked|drafted) (?:at )?(?:number |no\.? ?|# ?)?(\d{1,3})(?:st|nd|rd|th)?(?: over ?all)?\b|\b(\d{1,3})(?:st|nd|rd|th) (?:over ?all )?(?:draft )?picks?\b|\b(\d{1,3})(?:st|nd|rd|th) over ?all\b");
    private static readonly Regex FirstPicks = R(@"\b(first|second|third|fourth|fifth) (?:over ?all(?: draft)?(?: picks?)?|(?:draft )?picks?)\b");
    private static readonly Regex OriginWord = R(@"\b(?:from|out of|college|university of|attended) (?:the )?([a-z][a-z .&()-]+)");

    private static readonly Regex Counting = R(@"\b(?:the )?most\b|\bhow many (?:players|people|guys)\b|\bmultiple\b|\bmulti[- ]?time\b");
    private static readonly Regex AtLeast = R(@"\b(?:at least |more than |over )?(\d{1,2}|two|three|four|five|six|seven|eight|nine|ten)(?: ?\+| or more)?[- ]*(?:times?|x)?[- ]+(?=~)");
    private static readonly Regex HowMany = R(@"\bhow many(?: times)?\b");

    private static readonly Regex LastFew = R(@"\b(?:last|past) (\d{1,2}|two|three|four|five|six|seven|eight|nine|ten)[ ]+~");

    private const string Year = "((?:19|20)\\d{2})";
    private static readonly Regex SeasonId = R($@"\b(?:in |since |from )?(?:the )?{Year}[-/](\d{{4}}|\d{{2}})\b(?: seasons?)?");
    private static readonly Regex YearRange = R($@"\b(?:between |from )?{Year} ?(?:-|to|and|through|until) ?{Year}\b");
    private static readonly Regex Since = R($@"\b(since|after|before|until|up to) (?:the )?{Year}\b(?: (?:season|draft))?");
    private static readonly Regex Decade = R(@"\b(?:in |during |of |from )?(?:the )?((?:19|20)\d0|[0-9]0)s\b");
    private static readonly Regex LastSpan = R(@"\b(?:in |over )?(?:the )?(?:last|past) (?:(\d{1,2}|two|three|four|five|six|seven|eight|nine|ten) )?(?:seasons?|years?)\b");
    private static readonly Regex ThisSeason = R(@"\b(?:this|the current|current) (?:season|year)\b");
    private static readonly Regex OneYear = R($@"\b(?:in |of |for )?(?:the )?{Year}\b(?: (?:season|draft))?");

    // Words of these questions that say nothing more.
    private static readonly HashSet<string> Extra = new((
        "example eg award awards year years season seasons times time player players when which what who whom whose nba list all every ever won win winner winners get got receive received given " +
        "is was were been be become became has have had did does do pick picks picked overall draft drafted number position go went taken selected selection team teams class history name named " +
        "and or in on by to for of the a an as at from with how many most first last each made make making there his her their player's club college school high university out").Split(' '));

    public static HonourParse? Read(PivotDb db, string text, DateOnly today)
    {
        var entities = new StatEntities(db);
        var t = StatQueryParser.Prepare(entities.ExpandAbbreviations(text ?? ""));
        if (Undrafted.IsMatch(t) || Race.IsMatch(t)) return null;
        var draft = DraftWord.IsMatch(t);
        string? award = null;
        var any = false;
        if (!draft)
        {
            foreach (var (words, code) in AwardWords)
            {
                if (!words.IsMatch(t)) continue;
                award = code;
                t = words.Replace(t, " ~ ");
                break;
            }
            // "Rookie of the year award", but "awards" alone is a question about all of them.
            any = award is null && Cut(ref t, AnyAward) is not null;
        }
        var rings = !draft && award is null && Rings.IsMatch(t);
        if (!draft && award is null && !any && !rings) return null;

        t = entities.Spell(t, StatQueryParser.Filler);
        var players = entities.TakePlayers(ref t);
        var single = t;
        players.AddRange(entities.TakeSingleNames(ref single, new HashSet<string>(StatQueryParser.Filler.Concat(Extra))).Where(p => players.All(x => x.Id != p.Id)));
        t = single;
        if (rings)
        {
            if (players.Count == 0 && !Counting.IsMatch(t)) return null;
            if (Regex.IsMatch(t, @"\bteams?\b|\bfranchises?\b")) return null;
            award = AwardKinds.Champion;
            t = Rings.Replace(t, " ~ ");
        }
        if (any && players.Count == 0) return null; // every award of everyone isn't a question

        NamedId? team = null;
        foreach (var (found, _) in entities.TakeTeams(ref t)) team ??= found;
        if (rings && players.Count == 0 && team is not null) return null; // the team's own titles

        // With a stat and a number in it, it is about games.
        if (Regex.IsMatch(t, @"\d ?\+? ?(?:or more )?(?:-)?(?:points?|pts|rebounds?|assists?|steals?|blocks?|threes|ppg|rpg|apg|games?)\b|\btriple[- ]doubles?\b|\baverag(?:e|ing|ed)\b|\bdouble[- ]doubles?\b")) return null;

        var q = new HonourQuery(draft ? HonourShow.Draft : HonourShow.Awards) { Award = award, Players = players, Team = team };
        t = LastFew.Replace(t, "last $1 seasons "); // "the last 3 MVPs"
        q = draft ? Draft(q, ref t, db) : Awarded(q, ref t);
        q = When(q, ref t, today, draft);
        if (q.Show == HonourShow.Draft && q is { Players.Count: 0, Team: null, FirstYear: null, LastYear: null, Round: null, FirstPick: null, Origin: null })
            q = q with { FirstYear = LatestDraft(db), LastYear = LatestDraft(db), Period = LatestDraft(db).ToString(CultureInfo.InvariantCulture) };

        var unread = Regex.Matches(t, "[a-z0-9]+").Select(m => m.Value).Where(w => !Extra.Contains(w) && !StatQueryParser.Filler.Contains(w)).Distinct().ToList();
        return new HonourParse(q, unread, unread.Select(StatGaps.Why).OfType<string>().Distinct().ToList());
    }

    private static HonourQuery Awarded(HonourQuery q, ref string t)
    {
        if (TeamWord.Match(t) is { Success: true } team)
        {
            q = q with { TeamNo = team.Groups[1].Value switch { "first" or "1st" => 1, "second" or "2nd" => 2, "third" or "3rd" => 3, _ => null } };
            t = TeamWord.Replace(t, " ");
        }
        var counts = Cut(ref t, Counting) is not null;
        t = Regex.Replace(t, @"\s+", " ");
        if (q.Players.Count == 0 && Cut(ref t, AtLeast) is { } least)
        {
            var n = Number(least.Groups[1].Value) + (least.Value.StartsWith("more", StringComparison.Ordinal) || least.Value.StartsWith("over", StringComparison.Ordinal) ? 1 : 0);
            (counts, q) = (true, q with { MinTimes = n });
        }
        // For someone named, "how many" is the list itself, with its count above it.
        if (Cut(ref t, HowMany) is not null && q.Players.Count == 0) counts = true;
        t = Selections.Replace(t, " ");
        if (counts && q.Players.Count == 0 && q.MinTimes == 0) q = q with { MinTimes = 1 };
        return counts && q.Players.Count == 0 ? q with { Show = HonourShow.Counts } : q;
    }

    private static HonourQuery Draft(HonourQuery q, ref string t, PivotDb db)
    {
        if (Cut(ref t, RoundWord) is { } round) q = q with { Round = round.Groups[1].Value[0] switch { 'f' or '1' => 1, 's' or '2' => 2, _ => 3 } };
        if (Cut(ref t, TopPicks) is { } top) q = q with { FirstPick = 1, LastPick = Number(top.Groups[1].Success ? top.Groups[1].Value : top.Groups[2].Value) };
        else if (Cut(ref t, Lottery) is not null) q = q with { FirstPick = 1, LastPick = 14 };
        else if (Cut(ref t, FirstPicks) is { } first)
        {
            var n = Array.IndexOf(["first", "second", "third", "fourth", "fifth"], first.Groups[1].Value) + 1;
            q = q with { FirstPick = n, LastPick = n };
        }
        else if (PickNumber.Match(t) is { Success: true } pick)
        {
            var word = pick.Groups.Values.Skip(1).First(g => g.Success).Value;
            if (Number(word) is > 0 and < 300 and var n)
            {
                q = q with { FirstPick = n, LastPick = n };
                t = t.Remove(pick.Index, pick.Length).Insert(pick.Index, " ");
            }
        }
        t = DraftWord.Replace(t, " ");
        if (OriginWord.Match(t) is { Success: true } from && FindOrigin(db, from.Groups[1].Value) is { } origin)
        {
            q = q with { Origin = origin.Name };
            t = t.Remove(from.Index, from.Length).Insert(from.Index, " " + origin.After + " ");
        }
        else if (q.Team is null) // "Kentucky draft picks"
        {
            var words = Regex.Matches(t, "[a-z][a-z&()-]*").Select(m => m.Value).Where(w => !Extra.Contains(w) && !StatQueryParser.Filler.Contains(w)).ToList();
            if (words.Count > 0 && FindOrigin(db, string.Join(' ', words)) is { } college)
            {
                q = q with { Origin = college.Name };
                foreach (var w in words.Take(words.Count - college.After.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)) t = Regex.Replace(t, $@"\b{Regex.Escape(w)}\b", " ");
            }
        }
        return q;
    }

    /// <summary>The longest run of words from the start that names a college, club or school, whole.</summary>
    private static (string Name, string After)? FindOrigin(PivotDb db, string words)
    {
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var known = db.GetDraftOrigins();
        for (var n = parts.Length; n > 0; n--)
            if (known.TryGetValue(string.Join(' ', parts.Take(n)), out var name)) return (name, string.Join(' ', parts.Skip(n)));
        return null;
    }

    private static HonourQuery When(HonourQuery q, ref string t, DateOnly today, bool draft)
    {
        var current = Seasons.StartYear(Seasons.Current(today)) + 1;
        HonourQuery Span(int? first, int? last, string label) => q with { FirstYear = first, LastYear = last, Period = label };
        string Name(int year) => draft || q.Award is AwardKinds.HallOfFame or "GOLD" or "SILVER" or "BRONZE" ? year.ToString(CultureInfo.InvariantCulture) : Seasons.Format(year - 1);

        // "2003-04" is a season; "2003-2010" is a span.
        if (SeasonId.Match(t) is { Success: true } id && int.Parse(id.Groups[1].Value) is var start && (id.Groups[2].Value.Length == 2 || int.Parse(id.Groups[2].Value) == start + 1))
        {
            t = t.Remove(id.Index, id.Length);
            return id.Value.StartsWith("since", StringComparison.Ordinal) ? Span(start + 1, null, $"Since {Name(start + 1)}") : Span(start + 1, start + 1, Name(start + 1));
        }
        if (Cut(ref t, YearRange) is { } range)
        {
            var (a, b) = (int.Parse(range.Groups[1].Value), int.Parse(range.Groups[2].Value));
            return Span(Math.Min(a, b), Math.Max(a, b), $"{Math.Min(a, b)} to {Math.Max(a, b)}");
        }
        if (Cut(ref t, Since) is { } since)
        {
            var year = int.Parse(since.Groups[2].Value);
            return since.Groups[1].Value switch
            {
                "since" => Span(year, null, $"Since {year}"), "after" => Span(year + 1, null, $"After {year}"),
                "before" => Span(null, year - 1, $"Before {year}"), _ => Span(null, year, $"Up to {year}"),
            };
        }
        if (Cut(ref t, Decade) is { } decade)
        {
            var from = int.Parse(decade.Groups[1].Value);
            if (from < 100) from += from >= 40 ? 1900 : 2000;
            return Span(from, from + 9, $"{from}s");
        }
        if (Cut(ref t, LastSpan) is { } last)
        {
            // A season's awards come at its end, so the last one with any is the season before.
            var end = draft ? today.Month >= 7 ? today.Year : today.Year - 1 : current - 1;
            var years = last.Groups[1].Success ? Number(last.Groups[1].Value) : 1;
            return years == 1 ? Span(end, end, Name(end)) : Span(end - years + 1, null, $"Last {years} years");
        }
        if (Cut(ref t, ThisSeason) is not null) return Span(current, current, Name(current));
        if (Cut(ref t, OneYear) is { } one)
        {
            var year = int.Parse(one.Groups[1].Value);
            return Span(year, year, Name(year));
        }
        return q;
    }

    private static int LatestDraft(PivotDb db) => db.LatestDraftYear() ?? 0;

    private static int Number(string word) => StatQueryParser.NumberWords.TryGetValue(word, out var n) ? n : int.TryParse(word, out var digits) ? digits : 0;

    private static Match? Cut(ref string text, Regex pattern)
    {
        var m = pattern.Match(text);
        if (!m.Success) return null;
        text = text[..m.Index] + " " + text[(m.Index + m.Length)..];
        return m;
    }
}
