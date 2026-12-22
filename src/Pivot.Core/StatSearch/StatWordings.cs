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
        (@"\bhead[- ]to[- ]head\b|\bh2h\b", " "),
        // Slang the reader can place by itself
        (@"\b(\d|1[0-5]) (?:bombs|triples|treys)\b", " $1 threes "), (@"\btreys?\b", " threes "),
        (@"\bcharity stripe\b", " free throw line "), (@"\bswat(?:s|ted|ting)?\b|\breject(?:s|ed|ing|ions?)\b", " blocks "),
        (@"\bpick[- ]?pockets?\b|\bpicked pockets\b|\bswipes?\b", " steals "), (@"\bball ?hogs?\b|\bchuckers?\b", " most field goal attempts leaders "),
        (@"\b(?:(?:in|during|since|of|from) )?(?:the )?(?:three|3)[- ]?(?:points?|pointers?|pt) era\b", " since 1979-80 "),
        (@"\b(?:snipers?|sharp ?shooters?)\b", " three point shooters "), (@"\bcrash(?:es|ed|ing)? the (?:boards|glass)\b", " rebounds "), (@"\bthe offensive glass\b", " offensive rebounds "),
        (@"\b(?:could|can)(?:nt| not|not) miss\b", " best field goal percentage "), (@"\b(?:could|can)(?:nt| not|not) (?:hit (?:anything|a shot)|make a shot|buy a (?:bucket|shot))\b", " worst field goal percentage "),
        (@"\bcough(?:s|ed|ing)? up the (?:ball|rock)(?! (?:the )?(?:most|least))\b", " most turnovers "),
        (@"\bhall of fame(?:rs?)?\b", " fame "), // not a player named Hall
        (@"\bdid it all\b|\bdoing it all\b", " best performances "), (@"\bshar(?:es?|ing) the (?:ball|rock)(?: the)?(?: (?:best|most|well))?\b", " most assists "),
        (@"\bbuckets\b", " points "),
        // One stat against nothing: "without a three", "without making a three"
        (@"\b(?:without|not) (?:(?:making|hitting|a|any|single) )+(?:three|3|threes|3s)(?:[- ]?pointers?)?\b(?! (?:points?|rebounds?|assists?))", " no threes made "),
        (@"\bfoul(?:s|ed|ing)? out(?: the)? most\b", " most games with at least 6 fouls "), (@"\bfoul(?:s|ed|ing)? out\b", " at least 6 fouls "),
        // Shooting lines
        ($@"\b(?:the )?50{Break}40{Break}90\b(?: (?:shooting|splits?|club|players?|guys|lines?))*(?: (seasons?))?", " averaging at least 50% from the field ~ at least 40% from three ~ at least 90% from the line ~ $1 "),
        (@"(?<=from the line ~) seasons?\b", " in a season "),
        // Two or three numbers: "20/10 guys", "20 20 games"
        ($@"(?<!\d{Break})\b(\d{{2}})[/ -](\d{{1,2}})[/ -](\d{{1,2}}) (?:guys|players|seasons?|averages)\b", " players averaging $1 points ~ $2 rebounds ~ $3 assists "),
        ($@"(?<!\d{Break})\b(\d{{2}})[/ -](\d{{1,2}}) (?:guys|players|seasons?|averages)\b", " players averaging $1 points ~ $2 rebounds "),
        (@"(?<!(?:last|past|previous|top|than|over|under|least|most) )\b(\d{2}) (\d{2}) (?=games?\b)", " $1/$2 "),
        (@"\b(\d{2})\+[ /~]+(\d{1,2})\+[ /~]+(\d{1,2})\+(?=$| games?\b)", " at least $1 points ~ at least $2 rebounds ~ at least $3 assists "), (@"\b(\d{2})\+[ /~]+(\d{1,2})\+(?=$| games?\b)", " at least $1 points ~ at least $2 rebounds "),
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
        (@"\b(?:turn(?:s|ed|ing)? (?:it|the (?:ball|rock)) over|cough(?:s|ed|ing)? (?:it|the (?:ball|rock)) up|cough(?:s|ed|ing)? up the (?:ball|rock))(?: the)? (most|least)\b", " $1 turnovers "), (@"\bturn(?:s|ed|ing)? (?:it|the ball) over\b", " turnovers "),
        (@"\b(?:takes?|taking|took|shoots?|attempts?|attempted|jacks? up)(?: the)? (most|fewest|least) (?:threes|3s|(?:three|3)[- ]?pointers?)\b", " $1 three point attempts "),
        (@"\b(?:takes?|taking|took|shoots?|attempts?|attempted)(?: the)? (most|fewest|least) (?:free throws|fts)\b", " $1 free throw attempts "), (@"\b(?:gets?|got|getting|goes|go) to the (?:line|stripe)(?: the)? (most|least)\b", " $1 free throw attempts "),
        (@"\bshot(?: the)? (best|worst)\b", " $1 field goal percentage in a game "),
        (@"\bmost efficient(?: scorers?| players?| shooters?)?\b", " best true shooting leaders "), (@"\bleast efficient(?: scorers?| players?| shooters?)?\b|\bmost inefficient(?: scorers?| players?| shooters?)?\b", " worst true shooting leaders "),
        (@"\biron ?m[ae]n\b", " "), (@"\bmost (?:games played|games all time)\b|\bplay(?:s|ed)?(?: in)? the most games\b", " most total {GAMES} "),
        // Teams and results
        (@"\b(?:the )?(?:best|top) (home|road|away) (?:teams?|records?)\b", " teams with the most $1 wins "), (@"\b(?:the )?worst (home|road|away) (?:teams?|records?)\b", " teams with the most $1 losses "),
        (@"\b(?:the )?(best|top|worst) (?:(?:regular season|win[- ]loss|overall) )?records?\b", " most record$1 "), (@"\brecord(?:best|top)\b", " wins "), (@"\brecordworst\b", " losses "),
        (@"\b(?:biggest|largest) (?:wins?|victor(?:y|ies)|margins?(?: of victory)?)\b", " teams that won with the highest plus minus in a game "),
        (@"\b(?:biggest|worst|heaviest) (?:loss(?:es)?|defeats?)\b", " teams that lost with the lowest plus minus in a game "),
        (@"\b(?:best|top) (?:defen[sc]es?|defensive teams?)\b", " teams allowing the fewest points "), (@"\bworst (?:defen[sc]es?|defensive teams?)\b", " teams allowing the most points "),
        (@"\b(?:best|top) (?:offen[sc]es?|offensive teams?)\b", " highest scoring teams "), (@"\bworst (?:offen[sc]es?|offensive teams?)\b", " lowest scoring teams "),
        (@"\b(?:games? )?decided by\b", " teams that won by "), (@"\bclosest games?\b", " teams that won by at most 5 with the lowest plus minus in a game "), (@"\b(?:close|tight) games?\b|\bnail[- ]?biters?\b", " teams that won by at most 5 "),
        (@"\bblow ?outs?(?: (?:wins?|games?))?\b", " teams that won by at least 20 "),
        // Who stands out
        (@"\brookie of the year(?: (?:race|ladder|candidates?|favou?rites?))?\b|\broty\b", " best rookies "),
        (@"\bmvps?(?: (?:ladder|race|candidates?|favou?rites?|frontrunners?|contenders?|rankings?))?\b", " best players "),
        (@"\b(?:monster|huge|insane|crazy|massive|elite|standout|incredible|amazing) (games?|nights?|performances?|outings?)\b", " best $1 "), (@"\bstat[- ]?stuff(?:ers?|ing)\b|\bcarried\b", " best performances "),
        (@"\b(?:whos |who is )?(?:hot|hottest|on fire|on a heater|in form)(?: players?)?(?: right now| lately| recently)?\b", " best players lately "),
        (@"\b(?:right now|currently|at the moment|these days|as of now)\b", " "),
        (@"\bcompar(?:e|ed|ing|ison)(?: (?:of|between))?\b", " averaging "),
        // When
        (@"\b(?:yesterday|last night)(?: ~)? (?:or|and) (?:today|tonight)\b|\b(?:today|tonight)(?: ~)? (?:or|and) (?:yesterday|last night)\b", " last 1 days "),
        (@"\b(?:christmas|xmas)(?: (?:day|games?))*\b", " 25 december "), (@"\bnew years?(?: day)\b", " 1 january "),
        (@"\btwice\b|\bmore than once\b", " 2 times "),
    }.Select(p => (R(p.Item1), p.Item2)).ToArray();

    private static readonly Regex Lately = R(@"\b(?:lately|recently|of late)\b"), OtherPeriod = R(@"\b(?:last|past|this|since|in) (?:the )?(?:\d|night|week|month|season|year|few)");
    private static readonly Regex ShortSeason = R(@"\b((?:19|20)\d{2}) (\d{2})\b"), BareYear = R(@"(?<!\b(?:in|since|after|from|during|and|to|through|until|between|january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec|\d|st|nd|rd|th) )(?<![-/\d])\b((?:19|20)\d{2})\b(?![-/%]| (?:nba |points?|pts|rebounds?|boards|assists?|dimes|steals?|blocks?|threes|three|3|turnovers?|minutes|fouls|field|free|shots|made|season|regular|playoff|postseason|to |and |or |career|total))");

    // Shorthand for the playoffs, and famous games.
    private static readonly (Regex Pattern, string Plain)[] PlayoffWords = new (string, string)[]
    {
        (@"\bwcf\b", " western conference finals "), (@"\becf\b", " eastern conference finals "), (@"\bwcsf\b", " western conference semifinals "), (@"\becsf\b", " eastern conference semifinals "),
        (@"\b(?:the )?semis\b", " semifinals "), (@"\b(?:conference |conf )?quarter[- ]?finals\b", " first round "),
        (@"\b(?:the )?flu game\b", " 1997 finals game 5 "),
        (@"\b(?:the )?(?:nba )?finals mvps?\b", " best players in the finals "),
        (@"\bwho won the (?:nba )?(?:title|championship|chip|ring)\b", " who won the finals "), (@"\bnba champions?\b", " who won the finals "),
        (@"\b(?:last|previous) (?=(?:nba )?(?:finals|playoffs?|post[- ]?season|conference finals)\b(?! (?:games?|\d)))", " last season "),
        (@"\blast years? (?=(?:nba )?(?:finals|playoffs?|post[- ]?season|(?:eastern |western )?conference finals)\b)", " last season "),
        (@"\b(best|greatest) careers?\b", " $1 players all time "),
        (@"\b(?:individual|single|statistical) (?=(?:\w+ )?(?:seasons?|series|games?|performances?)\b)", " "),
        (@"\bmvp seasons?\b", " award seasons "), (@"\bmvps?(?=[- ](?:winners?|winning)\b)", " award "),
    }.Select(p => (R(p.Item1), p.Item2)).ToArray();

    /// <summary>"2016 WCF" as "2016 western conference finals", before anything else is read.</summary>
    public static string Playoffs(string t)
    {
        foreach (var (pattern, plain) in PlayoffWords) t = pattern.Replace(t, plain);
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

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
        "there these those their which while would could should about after before since every other another really little great scoreless brick bricks bricking buckets bucket cooked cooking torched feasting hustle hustles unstoppable").Split(' '));

    /// <summary>What a word nobody could place may have been meant as, the likeliest first.</summary>
    private static readonly string[] Everyday = ("time game games this last most with points season week month year night all ever from over under than more less best worst least high higher highest low lower lowest " +
        "three threes steals blocks assists rebounds turnovers fouls minutes shots team teams player players home away road wins losses won lost against when where which what have least only without " +
        "scored score made make averaging average average career playoffs finals center centers guard guards forward forwards rookie rookies triple double doubles streak today tonight yesterday " +
        "between past first record records shooting percentage free throws throw field goal goals dunks boards dimes quarter quarters half overtime clutch bench starters defenders defensive youngest oldest tallest seasons weeks months years nights").Split(' ').Distinct().ToArray();

    /// <summary>Ordinary words a letter away from one of those, which are what they say.</summary>
    private static readonly HashSet<string> NotSlips = new(("fame came name same tame lame dame gave gate gain gale case cast cost host lose loose ghost fast vast east west coast must mist just lest rest test nest pest zest belt bet tie tile tide tine dime lime mime tim " +
        "near dear bear fear gear hear pear rear tear wear yearn weak seek meek peek hone hope hole dome come some rome toad rode tear teem term beam seam steam wine wing wind wise pins fins sins bins " +
        "mouth moth thus thin thing think wish wash form frog even oven cover lover mat mate mare more mode male maze fight light right might sight tight knight eight paint paints joint joints prints pints reason treason " +
        "scare store shore snore sore steels stealth deals meals clock flock black blacks trees tree soul four fool foal shoes shows slots spots moat mist worse worth word work boss toss loss carrier enter steak ripple trouble " +
        "ream steam lead leaf slow blow flow law row now how love live lift list fist gist mast bash lash hash hall ball call fall tall wall ill old ail aim art arm are age ages ago add any ask end era few got get had has her his hot " +
        "nice night nasty pass paste post rate race rare ride rise rose roll rule run runs sad saw say sea set she sit six ten tie tip toe ton too top toy try two use van war was way who why win yes yet you young your real deal heat meat seat beat neat " +
        "hero heroes star stars stat start starts smart crazy wild big bigger small huge cold ice fire hard soft part park past pace peak pick king kings kill killer dunk drunk dunked never fever clever hands hand light lights nick nicks ability dominant dominate role bald bold gold hold told sold").Split(' '));

    /// <summary>Two or three words that belong together, so that one slip among them is plain even when the slip is somebody's name.</summary>
    private static readonly (string A, string B)[] Together = [.. ("all time|this season|last season|this week|last week|this month|last month|this year|last year|last night|per game|career high|season high|regular season|" +
        "triple double|triple doubles|double double|double doubles|free throw|free throws|most points|least points|most games").Split('|').Select(p => p.Split(' ')).Select(p => (p[0], p[1]))];

    /// <summary>Puts right "all ime" and "lst season". <paramref name="keep"/> says which pairs of words are part of somebody's full name.</summary>
    public static string SpellTogether(string t, Func<string, bool> isWord, Func<string, string, bool> keep)
    {
        var words = t.Split(' ');
        for (var i = 0; i + 1 < words.Length; i++)
            foreach (var (a, b) in Together)
            {
                if (words[i] == a && Slipped(words[i + 1], b) && (i + 2 >= words.Length || !keep(words[i + 1], words[i + 2]))) words[i + 1] = b;
                else if (words[i + 1] == b && Slipped(words[i], a) && (i == 0 || !keep(words[i - 1], words[i]))) words[i] = a;
            }
        return string.Join(' ', words);

        bool Slipped(string word, string meant) => word.Length > 1 && word != meant && word.All(char.IsAsciiLetterLower)
            && !Real.Contains(word) && !Common.Contains(word) && !NotSlips.Contains(word) && !Everyday.Contains(word) && !isWord(word) && Slips(word, meant) == 1;
    }

    /// <summary>What an unplaced word may have been meant as: everyday words a slip away, or two of them run together.</summary>
    public static IEnumerable<string> Meant(string word)
    {
        if (word.Length < 3 || !word.All(char.IsAsciiLetterLower) || Real.Contains(word) || NotSlips.Contains(word)) return [];
        var allowed = word.Length >= 8 ? 2 : 1;
        var joined = Enumerable.Range(3, Math.Max(0, word.Length - 5)).Where(i => Everyday.Contains(word[..i]) && Everyday.Contains(word[i..])).Select(i => word[..i] + " " + word[i..]);
        return joined.Concat(Everyday.Concat(Common).Distinct().Select((w, i) => (w, i, slips: Slips(word, w))).Where(x => x.w.Length > 3 && x.slips <= allowed || x.w.Length == 3 && x.w[0] == word[0] && x.slips == 1)
            .OrderBy(x => x.slips).ThenBy(x => x.w[0] == word[0] ? 0 : 1).ThenBy(x => x.i).Select(x => x.w)).Take(4);
    }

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
