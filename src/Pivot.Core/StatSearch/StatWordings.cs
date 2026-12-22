using System.Globalization;
using System.Text.RegularExpressions;

namespace Pivot.Core.StatSearch;

/// <summary>
/// Everyday ways of asking, rewritten as the plainer words <see cref="StatQueryParser"/> reads: "who dropped 40" becomes
/// "who scored 40", "50/40/90 club" its three percentages. Also puts right small typing slips.
/// </summary>
internal static class StatWordings
{
    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const string Break = "(?:[/ -]|~|\\band\\b)+";

    // In order; the text is lower case, without apostrophes, and commas are "~".
    private static readonly (Regex Pattern, string Plain)[] Plainer = new (string, string)[]
    {
        // Shooting lines
        ($@"\b(?:the )?50{Break}40{Break}90\b(?: (?:shooting|splits?|club|players?|guys|lines?))*(?: (seasons?))?", " averaging at least 50% from the field ~ at least 40% from three ~ at least 90% from the line ~ $1 "),
        (@"(?<=from the line ~) seasons?\b", " in a season "),
        (@"\b(?:didnt|did not|doesnt|dont|never|without|not) miss(?:ed|ing|es)?(?: (?:a|any|one|single|his|their))* free throws?\b", " 100% free throw percentage "),
        (@"\b(?:didnt|did not|doesnt|dont|never|without|not) miss(?:ed|ing|es)?(?: (?:a|any|one|single|his|their|from))* (?:three|3|threes|3s)(?:[- ]?pointers?)?\b", " 100% three point percentage "),
        (@"\b(?:didnt|did not|doesnt|dont|never|without|not) miss(?:ed|ing|es)?(?: (?:a|any|one|single|his|their))*(?: (?:shots?|field goals?))?\b|\bperfect (?:shooting|from the (?:field|floor))\b", " 100% field goal percentage "),
        // Lines
        (@"\b5 ?(?:x|by) ?5s?\b", " 5 in every category "),
        ($@"\baverag(?:e|es|ed|ing)( at least| over)? (\d+){Break}(\d+)\b{Break}(\d+)\b(?! ?(?:%|\.\d|[a-z]*(?:points?|pts|reb|ast|assist|board|dime|steal|block|three|minute)))", " averaging$1 $2 points ~$1 $3 rebounds ~$1 $4 assists "),
        ($@"\baverag(?:e|es|ed|ing)( at least| over)? (\d+){Break}(\d+)\b(?!{Break}\d)(?! ?(?:%|\.\d|or |\+|[a-z]*(?:points?|pts|reb|ast|assist|board|dime|steal|block|three|minute|turnover)))", " averaging$1 $2 points ~$1 $3 rebounds "),
        (@"\b(\d{2})[- ]?(?:pieces?|burgers?|bombs?|balls?|bangers?)\b", " $1 point games "),
        (@"\b(?:dropp?(?:ed|s|ing)?|poured in|pouring in|explod(?:ed|es|ing) for|erupt(?:ed|s|ing) for|(?:went|goes|go|going)(?: off)? for|pop(?:ped|s)?(?: off)? for|had|has|have|put up)(?= (?:(?:at least|over|more than) )?\d{2}\b)", " scored "),
        // Who leads
        (@"\b(?:in|for) scoring\b", " in points "),
        (@"\bscoring (?:champ(?:ion)?s?|titles?|race|kings?)\b", " scoring leaders "), (@"\b(rebound|assist|steal|block)(?:s|ing)? (?:champ(?:ion)?s?|titles?|race|kings?)\b", " $1 leaders "),
        (@"\b(?:scores?|scored|scoring)(?: the)? most\b(?! (?:points?|pts|threes|3s|field|free|games))", " most points "),
        (@"\b(?:turn(?:s|ed|ing)? (?:it|the ball) over|cough(?:s|ed|ing)? (?:it|the ball) up)(?: the)? (most|least)\b", " $1 turnovers "), (@"\bturn(?:s|ed|ing)? (?:it|the ball) over\b", " turnovers "),
        (@"\b(?:takes?|taking|took|shoots?|attempts?|attempted|jacks? up)(?: the)? (most|fewest|least) (?:threes|3s|(?:three|3)[- ]?pointers?)\b", " $1 three point attempts "),
        (@"\bmost efficient(?: scorers?| players?| shooters?)?\b", " best true shooting leaders "), (@"\bleast efficient(?: scorers?| players?| shooters?)?\b|\bmost inefficient(?: scorers?| players?| shooters?)?\b", " worst true shooting leaders "),
        // Teams and results
        (@"\b(?:best|top) (?:defen[sc]es?|defensive teams?)\b", " teams allowing the fewest points "), (@"\bworst (?:defen[sc]es?|defensive teams?)\b", " teams allowing the most points "),
        (@"\b(?:best|top) (?:offen[sc]es?|offensive teams?)\b", " highest scoring teams "), (@"\bworst (?:offen[sc]es?|offensive teams?)\b", " lowest scoring teams "),
        (@"\b(?:games? )?decided by\b", " teams that won by "), (@"\b(?:close|closest|tight) games?\b|\bnail[- ]?biters?\b", " teams that won by at most 5 "),
        (@"\bblow ?outs?(?: (?:wins?|games?))?\b", " teams that won by at least 20 "),
        // Who stands out
        (@"\bmvps?(?: (?:ladder|race|candidates?|favou?rites?|frontrunners?|contenders?|rankings?))?\b", " best players "),
        (@"\b(?:monster|huge|insane|crazy|massive|elite|standout|incredible|amazing) (games?|nights?|performances?|outings?)\b", " best $1 "), (@"\bstat[- ]?stuff(?:ers?|ing)\b|\bcarried\b", " best performances "),
        (@"\b(best|greatest|top|worst) (?:(?:individual|single|player|statistical) )*seasons?\b(?! averages?)", " $1 players in a season "),
        (@"\b(?:whos |who is )?(?:hot|hottest|on fire|on a heater|in form)(?: players?)?(?: right now| lately| recently)?\b", " best players lately "),
        (@"\b(?:right now|currently|at the moment|these days|as of now)\b", " "),
        (@"\bcompar(?:e|ed|ing|ison)(?: (?:of|between))?\b", " averaging "),
        // When
        (@"\b(?:christmas|xmas)(?: (?:day|games?))*\b", " 25 december "), (@"\bnew years?(?: day)\b", " 1 january "),
        (@"\btwice\b|\bmore than once\b", " 2 times "),
    }.Select(p => (R(p.Item1), p.Item2)).ToArray();

    private static readonly Regex Lately = R(@"\b(?:lately|recently|of late)\b"), OtherPeriod = R(@"\b(?:last|past|this|since|in) (?:the )?(?:\d|night|week|month|season|year|few)");
    private static readonly Regex ShortSeason = R(@"\b((?:19|20)\d{2}) (\d{2})\b"), BareYear = R(@"(?<!\b(?:in|since|after|from|during|and|to|through|until|between|january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec|\d|st|nd|rd|th) )(?<![-/\d])\b((?:19|20)\d{2})\b(?![-/%]| (?:nba |points?|season|regular|playoff|postseason|to |and |or |career|total))");

    public static string Plain(string t, DateOnly today)
    {
        foreach (var (pattern, plain) in Plainer) t = pattern.Replace(t, plain);
        t = Lately.Replace(t, OtherPeriod.IsMatch(t) ? " " : " last 2 weeks ");
        t = Regex.Replace(t, @"\bthis decade\b", $"the {today.Year / 10 * 10}s");
        t = Regex.Replace(t, @"\b(?:last|past) decade\b", "last 10 seasons");
        t = ShortSeason.Replace(t, m => (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1) % 100 == int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
            ? $"{m.Groups[1].Value}-{m.Groups[2].Value}" : m.Value);
        t = BareYear.Replace(t, "$1 season"); // "scoring leaders 2016" means the season that ended then
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    // ---- Typing slips ----

    /// <summary>Words worth correcting to.</summary>
    private static readonly string[] Common = ("points rebounds rebound assists assist steals steal blocks block turnovers turnover minutes fouls threes pointers pointer three double triple doubles " +
        "shooting percentage throws throw field goals attempts effective performance performances rating ratings score scored scoring scorers scorer average averages averaging averaged players player " +
        "teams games season seasons career playoffs playoff yesterday tonight month highest lowest leaders leader leading rookies rookie against allowed regular january february november december october").Split(' ');

    /// <summary>Real words close to one of those, or that the parser reads or reports itself; never "corrected".</summary>
    private static readonly HashSet<string> Real = new(("score scores scorer scorers pointing blocked blocker blockers stealing rebounder rebounders rebounding assisted assisting averagely fouled fouling throwing thrown doubled tripled " +
        "attempt attempted leads lead playing played player plays teammate teammates game season seasonal starter starters starting bench march april august june july september week weeks weekend months days nights " +
        "decade history road away home beat beating beats victory victories defeat defeats losses losing winning allow allows allowing opponent opponents opposing conceded conceding defense defence offense offence " +
        "defensive offensive center centers guard guards forward forwards country college drafted height tall short young older younger passes passer passers playmaker playmakers corner paint clutch quarter quarters half " +
        "halves overtime straight consecutive streak streaks final finals round rounds east west eastern western conference division coach field floor stripe downtown behind beyond through until between least better worse " +
        "under above below exactly equal minus plus boards board dimes dime triples combined total totals percent true three threes legendary perfect shots shot blowout blowouts close hosted carried monster people where " +
        "there these those their which while would could should about after before since every other another really little great scoreless").Split(' '));

    /// <summary>"asists" → "assists", "leborn" → "lebron". Only words nothing knows, one slip away (two for long ones) from one that is.</summary>
    public static string Spell(string t, Func<string, bool> isKnown, IEnumerable<string> names)
    {
        List<string>? all = null;
        return Regex.Replace(t, "[a-z]{5,}", m =>
        {
            var word = m.Value;
            if (Real.Contains(word) || Common.Contains(word) || isKnown(word)) return word;
            foreach (var words in new[] { Common, (IReadOnlyList<string>)(all ??= names.Where(n => n.Length >= 5).ToList()) })
            {
                var close = words.Where(w => w[0] == word[0] && Math.Abs(w.Length - word.Length) <= 2).Select(w => (w, Slips(word, w)))
                    .Where(x => x.Item2 <= (word.Length >= 8 ? 2 : 1)).ToList();
                if (close.Count == 0) continue;
                var least = close.Min(x => x.Item2);
                var best = close.Where(x => x.Item2 == least).ToList();
                if (best.Count == 1 || ReferenceEquals(words, Common)) return best[0].w; // the commoner comes first
            }
            return word;
        });
    }

    /// <summary>Letters added, dropped, changed or swapped with their neighbour.</summary>
    internal static int Slips(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
