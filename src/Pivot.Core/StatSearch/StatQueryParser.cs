using System.Globalization;
using System.Text.RegularExpressions;
using Pivot.Core.Data;

namespace Pivot.Core.StatSearch;

/// <summary>
/// Turns a question in plain English ("players that scored under 30 points with over 70% true shooting this month") into
/// a <see cref="StatQuery"/>. It works by taking out, in order, the names, the period, the stats with their numbers, and
/// the words that say how to list them; whatever is left and isn't filler is reported as not understood.
/// </summary>
public static class StatQueryParser
{
    public const int MaxText = 300;
    private const string Gap = " ~ ";

    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Stat wordings, longest and most specific first. A token is the key in braces.
    private static readonly (Regex Pattern, string Token)[] StatWords = new (string, string)[]
    {
        (@"triple[- ]doubles?", "{TD}"), (@"double[- ]doubles?", "{DD}"),
        (@"\b(?:offensive|off) ratings?\b|\bo(?:ff)?[- ]?rtg\b", "{OFF_RTG}"), (@"\b(?:defensive|def) ratings?\b|\bd(?:ef)?[- ]?rtg\b", "{DEF_RTG}"), (@"\bnet ratings?\b|\bnet ?rtg\b", "{NET_RTG}"),
        (@"\busage(?: (?:rates?|percentages?|pct|%))?|\busg\b ?%?", "{USG%}"),
        (@"\blegendary\b", "<ge> 12 {SCORE}"), (@"\bperfect (?:10s?|tens?|scores?)\b", "<ge> 10 {SCORE}"),
        (@"\b(?:performance|pivot) (?:scores?|ratings?)\b|\bratings?\b|\brated\b", " {SCORE} "),
        (@"true[- ]shooting(?: (?:percentages?|pct|%))?|\bts ?%|\bts\b", "{TS%}"),
        (@"effective (?:field goals?|fg|shooting)(?: (?:percentages?|pct|%))?|\befg ?%?", "{EFG%}"),
        (@"assists?[- ]to[- ]turnovers?(?: ratio)?|\bast/to\b|assists per turnover", "{AST/TO}"),
        (@"\b(?:three|3)[- ]?(?:points?|pointers?|pt|p)?[- ]*(?:(?:shooting )?(?:percentages?|pct)|shoot(?:ing|ers?)\b)|\b3p ?%|\b3pt ?%", "{3P%}"),
        (@"(?:field goals?|fg)[- ]*(?:percentages?|pct)|\bfg ?%|\bshooting percentages?", "{FG%}"),
        (@"(?:free throws?|\bft)[- ]*(?:(?:shooting )?(?:percentages?|pct)|shoot(?:ing|ers?)\b)|\bft ?%", "{FT%}"),
        (@"\b(?:three|3)[- ]?(?:point(?:er)?s?|pt)? ?(?:attempts?|attempted)|threes attempted|\b3pas?\b", "{FG3A}"),
        (@"(?:field goals?|shots?|fg)[- ]*(?:attempts?|attempted)|\bfgas?\b", "{FGA}"),
        (@"(?:free throws?|ft)[- ]*(?:attempts?|attempted)|\bftas?\b", "{FTA}"),
        (@"(?:from|on) (?:three|3|deep|downtown|(?:beyond|behind) the arc)(?:s| point range|-point range)?\b", "{3P?}"),
        (@"\b(?:three|3)[- ]?(?:pointers?|point(?!s)|pt(?!s))(?: shots?| field goals?)?(?: made)?|\b(?:threes|triples|3s)(?: made)?\b|\b(?:fg3m|3pms?)\b", "{FG3M}"),
        (@"from (?:the )?(?:line|stripe|free throw line)|on free throws", "{FT%}"),
        (@"from (?:the )?(?:field|floor)", "{FG%}"),
        (@"free throws?(?: made)?|\bftms?\b", "{FTM}"),
        (@"field goals?(?: made)?|made shots|\bfgms?\b", "{FGM}"),
        (@"offensive (?:rebounds?|boards?)|\borebs?\b", "{OREB}"), (@"defensive (?:rebounds?|boards?)|\bdrebs?\b", "{DREB}"),
        (@"plus[-/ ]minus|\+/-", "{PLUS_MINUS}"),
        (@"\bppg\b", "{PTS} averaging"), (@"\brpg\b", "{REB} averaging"), (@"\bapg\b", "{AST} averaging"),
        (@"\bspg\b", "{STL} averaging"), (@"\bbpg\b", "{BLK} averaging"), (@"\bmpg\b", "{MIN} averaging"),
        (@"\bscorers?\b", "{PTS} leaders"), (@"\brebounders?\b", "{REB} leaders"), (@"\b(?:passers?|playmakers?)\b", "{AST} leaders"),
        (@"\bshot[- ]?blockers?\b", "{BLK} leaders"),
        (@"\b(?:opponent|opposing|opp) (?:points?|pts)\b|\bpoints (?:allowed|conceded|against)\b", "{OPP_PTS}"),
        (@"\bpoints?\b|\bpts?\b", "{PTS}"), (@"\brebounds?\b|\brebs?\b|\bboards?\b|\bon the glass\b", "{REB}"),
        (@"\bassists?\b|\basts?\b|\bdimes?\b", "{AST}"), (@"\bsteals?\b|\bstls?\b", "{STL}"),
        (@"\bblocks?\b|\bblocked shots\b|\bblks?\b", "{BLK}"), (@"\bturn[- ]?overs?\b|\btovs?\b", "{TOV}"),
        (@"\b(?:personal )?fouls?\b", "{PF}"), (@"\bminutes?\b|(?<=\d )mins?\b", "{MIN}"), (@"\bshots?\b", "{FGA}"),
    }.Select(p => (R(p.Item1), p.Item2)).ToArray();

    private static readonly (Regex Pattern, string Token)[] OpWords = new (string, string)[]
    {
        (@"\b(?:no|not|nothing) (?:less|fewer|lower|under) than\b|\bat least\b|\b(?:a )?min(?:imum)?(?: of)?(?= ?\d)|>=|\bnot under\b", "<ge>"),
        (@"\b(?:no|not) (?:more|higher|greater|over) than\b|\bat most\b|\bup to\b|\b(?:a )?max(?:imum)?(?: of)?(?= ?\d)|<=|\bnot over\b", "<le>"),
        (@"\b(?:more|greater|better|higher|bigger) than\b|\bover\b|\babove\b|\bexceed(?:s|ed|ing)?\b|\bnorth of\b|\bbeyond\b|>", "<gt>"),
        (@"\b(?:less|fewer|lower|worse|smaller) than\b|\bunder\b|\bbelow\b|\bsouth of\b|<(?![a-z]{2}>)", "<lt>"),
        (@"\bexactly\b|\bequal to\b|=", "<eq>"),
    }.Select(p => (R(p.Item1), p.Item2)).ToArray();

    internal static readonly Dictionary<string, int> NumberWords = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15,
        ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40,
        ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90, ["hundred"] = 100,
    };

    /// <summary>Words that carry no meaning of their own here. Anything else left over is reported.</summary>
    internal static readonly HashSet<string> Filler = new((
        "a an the of among in on for with and to by from at as that who whom which whose what where when how have has had having do does did done is are was were be been " +
        "being their his her him them they he she it its this these those there then than but also while per each every all any some only just me i my we us you " +
        "player players team teams game games guy guys man men someone anyone everybody everyone people nba league basketball season seasons year month week day night " +
        "performance performances outing outings stat stats statistic statistics line lines number numbers result results list lists show find get give search look looking up see tell " +
        "want need please can could would should scored scores scoring score make makes made making hit hits hitting record records recorded recording grab grabs grabbed " +
        "grabbing put puts putting posted post posts posting dish dished dropped drop drops shot shoot shoots shooting had play plays played playing go went going got getting " +
        "finish finished finishing total combined much many most more least top best highest high higher leading leader leaders biggest largest lowest fewest worst low bottom " +
        "greatest finest average averages averaged averaging mean rate ratio time times during within over under so far least either both own career " +
        "sorted sort order ordered ranked rank ranking recently ones one if still ever while still vs against efficient efficiently percent percentage pct shooter shooters collected tallied notched " +
        "take takes taking took attempting will ive im id lets us nights matchup matchups meeting meetings met meet faced face machine machines whos off happened happen everything keep keeps kept te teh hte").Split(' '));

    private const string Num = @"(-?\d+(?:\.\d+)?|\.\d+) ?(%)?";
    private const string Op = "<(ge|gt|le|lt|eq)>";
    private const string Stat = @"\{([A-Z0-9_%/?]+)\}";
    private const string Of = @"(?: (?:of|total|in|for|his|their|a|the|combined|made|or))* ?";

    private static readonly Regex Between = R($@"(?:\bbetween |\bfrom )(?:{Num}) ?(?:-|to|and) ?{Num} ?{Stat}|{Num} ?(?:-|\bto\b) ?{Num} ?{Stat}");
    private static readonly Regex StatBetween = R($@"{Stat}(?: (?:is|was|of))? between {Num} (?:and|to) {Num}");
    private static readonly Regex NumOrMore = R($@"{Num} ?(?:\+|plus\b|or (?:more|better|above|higher|over)\b)");
    private static readonly Regex StatOrMore = R($@"{Num}[- ]*{Stat}(?: games?)? ?(?:or|and|\+) ?(?:(more|better|above|higher|over|greater|up)|less|fewer|under|below|lower)\b(?! ?(?:<..> ?)?[\d{{])");
    private static readonly Regex NumOrLess = R($@"{Num} ?or (?:less|fewer|under|below|lower|worse)\b");
    private static readonly Regex OpNumStat = R($@"{Op} ?{Num}{Of}{Stat}");
    private static readonly Regex StatOpNum = R($@"{Stat}(?: (?:is|was|were|are|of|at|percentage))* ?{Op} ?{Num}");
    private static readonly Regex NumStat = R($@"{Num}[- ]*(?:of |in )?{Stat}");
    private static readonly Regex StatNum = R($@"{Stat} (?:of |at |is |was )?{Num}");
    private static readonly Regex NoStat = R($@"\b(?:no|zero|0|without (?:a |any |committing (?:a |any )?)?)[- ]*{Stat}");
    private static readonly Regex VerbOpNum = R($@"\b(scored?|scores|scoring|shot|shoots?|shooting|allow(?:ed|ing|s)?|average[sd]?|averaging)(?: (?:at|was|is))? ?(?:{Op})? ?{Num}(?! ?(?:games?|{Stat}))");
    private static readonly Regex GamesNum = R($@"(?:{Op} ?)?{Num}[- ](?:different )?games?\b");
    private static readonly Regex LineNums = R(@"\b(\d{1,2})[-/](\d{1,2})(?:[-/](\d{1,2}))?(?: (?:games?|lines?|performances?|nights?))|\b(\d{2}) and (\d{2})(?: and (\d{1,2}))? (?:games?|lines?|performances?|nights?)");
    private static readonly Regex MarginNum = R($@"\b(won|wins?|winning|lost|loss(?:es)?|losing|los[et]s?|beat|beating)(?: (?:to|against))?(?: ~)*(?: games?)? by ?(?:{Op})? ?{Num}(?: ?(?:{Stat}))?");
    private static readonly Regex Allowed = R($@"\b(?:allow(?:s|ed|ing)?|gave up|give up|giving up|conced(?:e|ed|es|ing)|(?:held|holding|hold) (?:their |the )?(?:opponents?|teams?)(?: to)?)((?: ?{Op})? ?{Num} ?)\{{PTS\}}");
    private static readonly Regex AllowedBare = R(@"\b(?:allow(?:s|ed|ing)?|gave up|conced(?:e|ed|es|ing)|held (?:their |the )?(?:opponents?|teams?)(?: to)?)\b(.*?)\{PTS\}");

    private const string HighWords = "most|highest|best|top|leading|biggest|largest|greatest|max|maximum";
    private const string LowWords = "fewest|lowest|least|worst|smallest|bottom";
    private static readonly Regex TopNumber = R(@"\b(top|best|first|highest|bottom|worst|lowest) (\d{1,3})\b(?! ?%)");
    private static readonly Regex Superlative = R($@"\b({HighWords}|{LowWords})(?: (?:in|by|the|total|number|of|single|game|average|averages|per|made))*[ ~]*{Stat}");
    private static readonly Regex LeadersIn = R($@"\b(?:lead(?:s|ers?|ing)?|led|ranked|rank|sorted|sort|ordered|order)(?:[ ~]+(?:in|by|the|league|nba|for))*[ ~]*{Stat}|{Stat} (?:lead|leaders?)\b");
    private static readonly Regex BareStat = R(Stat);
    private static readonly Regex LoneLimit = R($@"{Op} ?{Num}(?! ?(?:{Stat}|games?|times?))");
    private static readonly Regex LeftOver = R(@"[a-z0-9%.+]+|<[a-z]{2}>");

    private static readonly Regex SingleGame = R(@"\bin (?:a|one|any) (?:single )?games?\b|\bsingle[- ]games?\b|\bgames?\b|\bperformances?\b|\boutings?\b|\bnights?\b");
    private static readonly Regex HowMany = R(@"\bhow many\b");
    private static readonly Regex Averaging = R(@"\baverag(?:e|es|ed|ing)\b|\bper game\b|(?<!\bin )\ba game\b|\bmean\b");
    private static readonly Regex Totals = R(@"\btotals?\b|\bin total\b|\bcombined\b");
    private static readonly Regex Playoffs = R(@"\b(?:in |during )?(?:the )?(?:playoffs?|post[- ]?seasons?)\b(?: games?)?");
    private static readonly Regex Regular = R(@"\b(?:in |during )?(?:the )?regular[- ]seasons?\b(?: games?)?");
    private static readonly Regex SeasonOf = R(@"(?<!\b(?:last|past|top) )(\d+(?:\.\d+)? ?%?[- ]*\{[A-Z0-9_%]+\})[- ]*seasons?\b");
    private static readonly Regex PlayoffGame = R(@"\b(?:an?|one|single) (?:playoffs?|post[- ]?season|regular[- ]season|(?:nba |conference )?finals?|home|road|away) game\b|\bplayoff game\b");
    // Positions, and playoff rounds from the latest to the first.
    private static readonly (Regex Pattern, string Position)[] Positions =
    [
        (R(@"\b(?:point |shooting |combo )?guards?\b"), "G"), (R(@"\b(?:power |small |stretch )?forwards?\b"), "F"), (R(@"\b(?:centers?|centres?|bigs|big m[ae]n)\b"), "C"),
    ];
    private static readonly (Regex Pattern, int Round)[] Rounds =
    [
        (R(@"\b(?:in |during )?(?:the )?(?:(?:conference|conf|east(?:ern)?|west(?:ern)?) )+finals\b(?: (?:games?|series))?"), 3),
        (R(@"\b(?:in |during )?(?:the )?(?:(?:conference|conf|east(?:ern)?|west(?:ern)?) )*semi[- ]?finals\b(?: (?:games?|series))?|\b(?:in |during )?(?:the )?(?:second|2nd) round\b"), 2),
        (R(@"\b(?:in |during )?(?:the )?(?:first|1st|opening) round\b"), 1),
        (R(@"(?<!\bcup )\b(?:in |during )?(?:the |an? )?(?:nba )?finals\b(?: (?:games?|series))?"), 4),
    ];
    private static readonly Regex ByDate = R(@"\b(?:the )?(?:(last|latest|most recent)|(first)) (?:time|occasion)\b|\b(?:the )?(latest|most recent) (?=(?:~ )*(?:games?|\d|\{))|\b(?:the )?last (?=\{[TD]D\}|\d{2} ?\+?[- ]*\{[A-Z0-9_]+\}[- ]*game\b)|(?<=\}) last$");
    // "Last game", "last raptors win", "when did they last beat": one game, for whoever is named. "Last 5 games" is a period.
    private static readonly Regex LastOne = R(@"\b(?:the |his |her |their )?(?:last|latest|most recent) (?=(?:(?:~|home|road|away|playoffs?|post[- ]?season|regular[- ]season|nba|(?:conference )?finals) )*"
        + @"(?:games?|matchups?|meetings?|wins?|won|victory|loss|lost|loses?|defeat|defeated|beat|beaten|play|played|meet|met|faced?|\{[TD]D\})(?: |$))");
    private static readonly Regex AgeLimit = R(@"\bplayers? (?:<..>|aged) ?(1[89]|2\d|3\d|4\d)\b(?= (?:averag|with|who|that|scor|and older|and under|years))|\b<..> (?:the age of |age )(\d{2})\b");
    private static readonly Regex ShootingPlayers = R(@"\b(?:players?|guys|rookies|anyone|anybody|who is|whos|who are) shooting\b");
    private static readonly Regex AtHome = R(@"\b(?:at|in) home\b|\bhome (?=games?\b|wins?\b|loss)|\bhome\b");
    private static readonly Regex OnRoad = R(@"\bon the road\b|\baway(?: from home)?\b|\broad\b");
    private static readonly Regex Winning = R(@"\b(?:in |and |during )?(?:a )?(?:wins?|won|winning|victor(?:y|ies)|beat|beats|beating|defeated(?! by))\b");
    private static readonly Regex Losing = R(@"\b(?:in |and |during )?(?:a )?(?:loss(?:es)?|lost|losing|loses?|defeats?|(?:beaten|defeated) by)\b");
    private static readonly Regex RookieWord = R(@"\brookies?\b|\bfirst[- ]year players?\b");
    private static readonly Regex Against = R(@"(?:\b(?:against|versus|vs|v|facing|beat|beating|beats|beaten by|defeated(?: by)?|faced?|met|meet|play(?:ed)?|to|at|playing)|<gt>)(?: the)?$");
    // "Raptors knicks", and "between the raptors and knicks" where a meeting is asked for: one against the other.
    private static readonly Regex SideBySide = R(@"~[\s/-]*~");
    private static readonly Regex TeamAndTeam = R(@"(?:\bbetween\s+(?:the\s+)?)?~\s+and\s+(?:the\s+)?~");
    private static readonly Regex Meeting = R(@"\bbetween\b|\b(?:last|latest|recent|first)\b.*\b(?:games?|time|met|meet|play(?:ed)?|faced?|matchups?|meetings?)\b|\b(?:games?|matchups?|meetings?)\b.*\b(?:last|latest|recent)\b|\b(?:matchups?|meetings?)\b");
    private static readonly Regex WhichWon = R(@"\bwho (?:has |have |did )?(?:won|wins?|beat)\b");

    private static readonly Regex MostAfter = R($@"({Stat})(?: the)? most\b(?! *(?:\{{|games?|times?))");
    private static readonly Regex StatAgainstStat = R($@"\b(more|fewer|less) {Stat} than {Stat}");
    private static readonly Regex EveryCategory = R(@"(?:<ge> ?)?(\d+)(?: ?\+)? (?:in|of|across) (?:every|all|each)(?: \w+)? (?:categor(?:y|ies)|stats?)\b");
    private static readonly Regex DoubleFigures = R(@"\bdouble[- ](?:digits?|figures?)(?:(?: |~|\band\b|\bin\b|\bfor\b)*\{[A-Z0-9_%]+\})+");
    private static readonly Regex Times = R(@"(?<!\b(?:top|best|last|first|past|worst) )(?:<g[et]> ?)?\b(\d{1,2})(?: ?\+| or more)?(?: (times)\b| +(?=\{[TD]D\}|(?:<g[et]> ?)?\d+ ?\+?[- ]*\{[A-Z0-9_%]+\}[- ]*(?:<ge> )?games?\b))");
    private static readonly Regex StatNumList = R(@"(?<![\d%+] ?)(?:\{[A-Z0-9_%]+\} \d+ ?%?(?: and| ~)* ?){2,}(?!\{)");
    private static readonly Regex Best = R(@"\b(best|top|greatest|finest|biggest|worst)\b(?:[ ~]+(?:rookies?(?= )|individual|single|overall|all|around|nba|player(?= )|rated))*[ ~]+(players?|rookies?|performers?|guys?|performances?|games?|nights?|outings?|showings?|teams?)\b");

    // Games in a row. How long comes before the word: "5 straight games", "a 10 game winning streak", "3 in a row".
    private static readonly Regex StreakLength = R(@"(?:<g[et]> ?)?\b(\d{1,3})(?: ?\+)?(?:(?=(?: games?)? (?:straight|consecutive)\b)|[- ]game(?=(?: [a-z]+)? (?:win(?:ning)? |los(?:ing|s) )?(?:streaks?|skids?)\b)|(?: (?:games?|times?|nights?|(wins?|loss(?:es)?)))? (?=in a row\b))");
    private static readonly Regex StreakWord = R(@"\b(?:streaks?|straight|consecutive(?:ly)?|in a row|back[- ]to[- ]back(?= (?:games?|\d|\{)))\b");
    private static readonly Regex Skid = R(@"\bskids?\b");
    private static readonly Regex StillGoing = R(@"\b(?:active|current|ongoing|live|still going|still alive)\b");
    private static readonly Regex AStat = R(@"(?<!\bwithout )\b(?:an?|at least one|<ge> one) \{(PTS|REB|OREB|DREB|AST|STL|BLK|TOV|PF|FGM|FG3M|FTM)\}");
    private static readonly Regex DoubleDigits = R(@"\bdouble[- ](?:digits?|figures?)(?:[- ](?:scoring|\{PTS\}))?(?= (?:streaks?|games?)\b)");

    // ---- What each row stands for: a season, a playoff run or a playoff series rather than a game ----
    private const string Standout = "best|greatest|finest|top|worst|highest|lowest|most|least|fewest|biggest|largest";
    // "Best NBA seasons", "seasons averaging 30": seasons are what is asked for. "The season", "this season" and "2016 season" say when.
    private static readonly Regex SeasonsAsked = R(@"(?<!\b(?:last|past|previous|recent|next|few|all|regular|over|in|for)[ -](?:\d+ |few )?)(?<!\b(?:19|20)\d{2}(?:-\d{2,4})? )\bseasons\b(?! (?:high|low))|\bseasons? (?=(?:with|where|when)\b)(?<!\b(?:this|last|the|current|past|previous|regular|\d) seasons? )");
    private static readonly Regex StandoutSeason = R($@"\b((?:{Standout})\b(?: (?!seasons?\b|games?\b|performances?\b)\S+){{0,5}}) (?<!\b(?:this|last|the|current|past|previous|regular|per|a|an|any|one|each|every|of|\d{{4}}|\d{{4}}-\d\d)[ -])season\b(?! (?:high|low))");
    private static readonly Regex SeasonStats = R(@"\bseason (?:averages?|stats?|statistics|numbers|totals?|lines?)\b");
    private static readonly Regex CareerWord = R(@"\bcareers?\b(?! (?:high|low))");
    private static readonly Regex PlayoffRun = R(@"\b(?:(playoffs?|post[- ]?season|finals|title|championship) runs?)\b");
    private static readonly Regex StandoutPlayoffs = R(@"\b(?:best|greatest|finest|top|worst)(?: (?:nba|individual|single|\d+|~))* (?:(?:conference |conf |east(?:ern)? |west(?:ern)? )*(?:semi[- ]?)?finals|playoffs?|post[- ]?seasons?)\b(?=$| (?:~|by|ever|of|in|all|since|averages?|for|this|last)\b| ~)");
    private static readonly Regex SeriesWord = R(@"\b(?:in )?(?:(?:a|any|one) )?(?:single )?(?:(playoffs?|post[- ]?season) )?series\b(?: (averages?|stats))?");
    private static readonly Regex OneSeries = R(@"\b(?:in|during|over) (?:a|any|one) (?:\S+ ){0,3}series\b|\bseries averages?\b");
    // Which playoff game. Not "20 points per game 5 rebounds per game".
    private const string StatAfter = "(?! ?(?:%|\\+|\\.\\d|-|plus\\b|or (?:more|better|fewer|less)\\b|times?\\b|straight\\b|consecutive\\b|games?\\b))";
    private static readonly Regex SeriesGameWord = R($@"(?<!\b(?:per|a|an|each|every|single|one|last|this|same) )\b(?:games?|gm|g) ?([1-7]|one|two|three|four|five|six|seven)(?:s|es|th)?\b{StatAfter}"
        + $@"|(?<=\b(?:in|during|of) (?:a|any|every|each|the) )games? ?([1-7]|one|two|three|four|five|six|seven)(?:s|es)?\b{StatAfter}(?! ?(?:points?|pts|rebounds?|boards|assists?|dimes|steals?|blocks?|turnovers?|fouls?|minutes|threes?|three|3|field|free|shots)\b)");
    private static readonly Regex DecidingGame = R(@"\bwinner[- ]takes?[- ]all(?: games?)?\b|\b(?:deciding|decisive) games?\b|\bseries deciders?\b|\bdeciders?\b");
    private static readonly Regex EliminationGame = R(@"\b(?:when |while |in )?(?:(?:facing|avoiding|staving off|on the brink of|brink of) )?elimination(?: games?)?\b|\bmust[- ]win(?: games?)?\b|\bdo[- ]or[- ]die(?: games?)?\b|\bbacks? (?:against|to) the wall\b|\bseason on the line\b");
    private static readonly Regex CloseoutGame = R(@"\bclos(?:e|ing)[- ]?outs?(?: (?:games?|the series|a series))?\b");
    private static readonly Regex ClinchingGame = R(@"\b(?:(?:series|title|championship)[- ])?clinch(?:ing|ers?|ed|es)?(?: (?:games?|(?:the|a) (?:series|title|championship)|wins?))*\b");
    private static readonly Regex WinTotal = R(@"(?<!\bby )(?:<(g[et])> ?)?\b(\d{1,2})[- ](wins?|losses|loss)\b(?! (?:in a row|streak))|\b(won|win|winning|lost|lose|losing) (?:<(g[et])> ?)?(\d{1,2}) games\b(?! in a row)");
    private static readonly Regex WhoWon = R(@"\bwho (?:has |have )?won\b|\bwinners?(?: of)?\b|\bchampions?\b");
    private static readonly Regex SeasonsInARow = R(@"\b(?:\d+|two|three|four|five|six|seven|eight|nine|ten) (?:straight|consecutive) (?:seasons|years)\b");
    private static readonly Regex BestMonth = R(@"\b(best|greatest|worst) month\b");
    private static readonly Regex RookieSeason = R(@"\brookies? (?:seasons?|years?|campaign|stats|averages?|numbers)\b|\bfirst (?:season|year)\b");
    private static readonly Regex LastGameOf = R(@"\b(?:last|final) game (?=(?:of|in) )");
    private static readonly Regex Defensive = R(@"\b(?:defensive|defen[sc]es?|defending)\b");
    private static readonly Regex CupWord = R(@"\b(?:(?:the|nba|emirates) )*(?:cup|in[- ]season tournament)\b(?: (finals?|championship|title game|semi[- ]?finals?|quarter[- ]?finals?)\b)?(?: (?:games?|knockouts?|group stage)\b)?");
    private static readonly Regex Versus = R(@"\b(?:vs|versus|against|v|facing)\b");

    public static StatParse Parse(PivotDb db, string text, DateOnly today)
    {
        var entities = new StatEntities(db);
        var t = Prepare(entities.ExpandAbbreviations(text ?? ""));
        var read = Read(db, entities, t, today);

        // Words nobody could place may be typing slips. A correction stands only when the question reads better with it.
        foreach (var word in read.Unread.Except(read.Impossible).Take(3).ToList())
        {
            if (Regex.Match(t, $@"(?:([a-z]+) )?\b{Regex.Escape(word)}\b(?: ([a-z]+))?") is not { Success: true } at) continue;
            foreach (var meant in entities.MeantName(word, at.Groups[1].Value, at.Groups[2].Value).Concat(StatWordings.Meant(word)).Distinct())
            {
                var corrected = Regex.Replace(t, $@"\b{Regex.Escape(word)}\b", meant);
                var better = Read(db, entities, corrected, today);
                // A word Pivot can say why it has no data for is better than one it doesn't know.
                if (better.Unread.Except(better.Impossible).Count() >= read.Unread.Except(read.Impossible).Count()) continue;
                (t, read) = (corrected, better);
                break;
            }
        }
        return read;
    }

    private static StatParse Read(PivotDb db, StatEntities entities, string t, DateOnly today)
    {
        // ---- Which playoff game: before the names, as "seven" is also a Steven typed badly ----
        int? cupRound = null;
        var cup = false;
        t = CupWord.Replace(t, m =>
        {
            cup = true;
            cupRound = m.Groups[1].Value is { Length: > 0 } stage ? stage[0] == 's' ? 3 : stage[0] == 'q' ? 2 : 4 : cupRound;
            return " ";
        });
        var seasonsInARow = SeasonsInARow.IsMatch(t);
        t = StatWordings.Playoffs(SeasonsInARow.Replace(t, " seasons "));
        int? seriesGame = null;
        t = SeriesGameWord.Replace(t, m =>
        {
            var word = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            seriesGame = NumberWords.TryGetValue(word, out var n) ? n : (int)Value(word);
            return " game ";
        }, 1);
        StatStakes? stakes = Cut(ref t, DecidingGame) ? StatStakes.Deciding : Cut(ref t, EliminationGame) ? StatStakes.Elimination : Cut(ref t, CloseoutGame) ? StatStakes.Closeout : null;
        var clinched = Cut(ref t, ClinchingGame);
        if (clinched) stakes ??= StatStakes.Closeout;
        var ofSeries = seriesGame is not null || stakes is not null;
        t = Regex.Replace(t, @"\s+", " ").Trim();
        var clutch = StatFeeds.TakeClutch(ref t);
        var part = StatParts.Take(ref t);

        // ---- Names ----
        t = entities.Spell(t, Filler);
        var players = entities.TakePlayers(ref t);
        t = StatWordings.Plain(t, today);
        var shootingPlayers = ShootingPlayers.IsMatch(t);
        string? position = null;
        foreach (var (pattern, code) in Positions)
            if (position is null && Cut(ref t, pattern)) position = code;
        t = Swap(t, StatWords.Take(2)); // "double-double" before "double" can be anything else
        t = Swap(t, OpWords); // so "over the Celtics" can be told from "over 30"
        NamedId? team = null, opponent = null;
        bool? home = null;
        var playersOfTeam = false; // "best season by a Laker"
        var unopposed = new List<(NamedId Team, string Before)>();
        foreach (var (found, before) in entities.TakeTeams(ref t))
        {
            if (Against.Match(before) is { Success: true } a)
            {
                opponent ??= found;
                if (a.Value.StartsWith("at", StringComparison.Ordinal)) home = false;
            }
            else
            {
                team ??= found;
                unopposed.Add((found, before));
                playersOfTeam |= Regex.IsMatch(before, @"\b(?:by|for|in|with)(?: (?:an?|any|the))?$");
            }
        }
        t = Regex.Replace(t, @"(?:<gt>)(?= ~)", " won "); // a win "over" the team just taken
        var paired = false;
        if (opponent is null && unopposed.Count == 2 && unopposed[0].Team.Id != unopposed[1].Team.Id)
        {
            paired = SideBySide.IsMatch(t);
            if (!paired && Meeting.IsMatch(t)) paired = Cut(ref t, TeamAndTeam);
            if (paired)
            {
                var inOrder = unopposed.OrderBy(x => x.Before.Length).ToList(); // they are found from the end of the question
                (team, opponent) = (inOrder[0].Team, inOrder[1].Team);
            }
        }
        if (team is not null && opponent is not null && players.Count == 0) Cut(ref t, WhichWon); // the list says who

        // ---- When ----
        t = t.Replace("career high", " most ~ in a game ~ all time ").Replace("season high", " most ~ in a game ");
        t = Swap(t, StatWords); // before the number words: "three pointers"
        var scoreNamed = t.Contains("{SCORE}", StringComparison.Ordinal);
        t = Regex.Replace(t, @"(\d ?%) shooting\b(?! \{)", "$1 {FG%} "); // "20 points on 80% shooting"
        t = MostAfter.Replace(t, "most $1"); // "who fouls the most"
        t = SeasonOf.Replace(t, " averaging $1 ~ in a season "); // "30 point seasons"
        // "Over 50% from three with 5 attempts": attempts at the shot already named.
        t = Regex.Replace(t, @"\battempts?\b", t.Contains("{3P", StringComparison.Ordinal) || t.Contains("{FG3M}", StringComparison.Ordinal) ? "{FG3A}"
            : t.Contains("{FT", StringComparison.Ordinal) ? "{FTA}" : "{FGA}");
        t = Numbers(t);
        int? inARow = null;
        t = Skid.Replace(t, "losing streak");
        t = StreakLength.Replace(t, m =>
        {
            inARow = Math.Max(2, (int)Value(m.Groups[1].Value) + (m.Value.StartsWith("<gt>", StringComparison.Ordinal) ? 1 : 0));
            return $" {m.Groups[2].Value} ";
        }, 1);
        var streak = inARow is not null || StreakWord.IsMatch(t);
        var active = false;
        if (streak)
        {
            active = Cut(ref t, StillGoing);
            t = DoubleDigits.Replace(t, "10 {PTS}");
            t = AStat.Replace(t, "<ge> 1 {$1}"); // "straight games with a block"
            t = Regex.Replace(t, @"\ba 3\b(?! ?\{)", "<ge> 1 {FG3M}"); // "with a three"
            t = Regex.Replace(StreakWord.Replace(t, " "), @"\b(?:longest|long|biggest|current)\b", " ");
            t = Regex.Replace(t, @"\s+", " ");
        }
        var newest = true;
        string? sort = null;
        t = ByDate.Replace(t, m =>
        {
            newest = !m.Groups[2].Success;
            sort = StatNames.Date;
            return " ";
        }, 1);
        if (sort is null && Cut(ref t, LastGameOf)) sort = StatNames.Date;
        if (sort is null && !streak && Regex.IsMatch(t, @"\b(?:last|latest|recent)\b"))
        {
            var ahead = t; // names of one word are only taken further on
            if ((entities.TakeSingleNames(ref ahead, Filler).Count > 0 || players.Count > 0 || team is not null || opponent is not null) && LastOne.IsMatch(ahead))
            {
                sort = StatNames.Date;
                t = new Regex(@"\b(?:last|latest|most recent)\b").Replace(t, " ", 1);
            }
        }
        // Seasons, playoff runs and series asked for as such.
        t = BestMonth.Replace(t, " $1 months ");
        var rookieSeason = RookieSeason.IsMatch(t);
        var unit = false;
        if (Regex.IsMatch(t, @"\bseason by season\b")) { t = Regex.Replace(t, @"\bseason by season\b", " "); unit = true; }
        unit |= Cut(ref t, SeasonsAsked);
        t = StandoutSeason.Replace(t, m => { unit = true; return m.Groups[1].Value + " "; });
        var bySeries = OneSeries.IsMatch(t) || Regex.IsMatch(t, @"\bseries\b") && Regex.IsMatch(t, $@"\b(?:{Standout})\b");
        var ofPlayoffs = SeriesWord.IsMatch(t);
        t = SeriesWord.Replace(t, m => m.Groups[1].Success || m.Groups[2].Success ? $" {m.Groups[1].Value} {m.Groups[2].Value} " : " ");
        if (!bySeries) unit |= StandoutPlayoffs.IsMatch(t);
        t = PlayoffRun.Replace(t, m => { unit = true; return m.Groups[1].Value == "finals" ? " finals " : " playoffs "; });
        unit |= bySeries;
        var career = CareerWord.IsMatch(t);
        var seasonStats = SeasonStats.IsMatch(t);
        t = Regex.Replace(t, @"\s+", " ");
        var period = StatPeriods.Take(ref t, today, out var bySeason);
        var periodGiven = period is not null;
        var oneSeason = bySeason; // "in a season"
        bySeason = (bySeason || unit) && !bySeries;
        var onePlayoffGame = PlayoffGame.IsMatch(t);
        int? round = null;
        string? side = null;
        foreach (var (pattern, number) in Rounds)
            if (round is null && pattern.Match(t) is { Success: true } named)
            {
                round = number;
                if (number is 2 or 3) side = named.Value.Contains("east", StringComparison.Ordinal) ? "East" : named.Value.Contains("west", StringComparison.Ordinal) ? "West" : null;
                Cut(ref t, pattern);
            }
        if (bySeries && round == 4) (bySeries, bySeason) = (false, true); // one a season
        var whoWon = round == 4 && Cut(ref t, WhoWon);
        string? type = Cut(ref t, Playoffs) || round is not null || ofSeries || ofPlayoffs ? SeasonTypes.Playoffs : Cut(ref t, Regular) ? SeasonTypes.Regular : null;

        // ---- Limits ----
        var conditions = new List<StatCondition>();
        int? minGames = null;
        var teamsHinted = false;
        void Add(string stat, string op, double value, bool percent)
        {
            if (Condition(stat, op, value, percent) is not { } c) return;
            if (!conditions.Any(x => x.Stat == c.Stat && x.Op == c.Op && x.Than is null)) conditions.Add(c);
        }

        var notDone = new List<string>();
        var missing = new List<string>();
        if (seasonsInARow)
        {
            notDone.Add("straight seasons");
            missing.Add(StatGaps.Why("straight")!);
        }
        t = AgeLimit.Replace(t, m =>
        {
            notDone.Add($"age {(m.Groups[1].Success ? m.Groups[1] : m.Groups[2]).Value}");
            missing.Add(StatGaps.Age);
            return " players ";
        });
        t = StatAgainstStat.Replace(t, m =>
        {
            var (a, b) = (m.Groups[2].Value, m.Groups[3].Value);
            if (StatNames.IsKnown(a) && StatNames.IsKnown(b) && a != b) conditions.Add(new(a, m.Groups[1].Value == "more" ? StatOp.Over : StatOp.Under, 0, Than: b));
            return Gap;
        });
        t = EveryCategory.Replace(t, m =>
        {
            foreach (var stat in new[] { "PTS", "REB", "AST", "STL", "BLK" }) Add(stat, "ge", Value(m.Groups[1].Value), false);
            return Gap;
        });
        t = DoubleFigures.Replace(t, m =>
        {
            foreach (Match stat in BareStat.Matches(m.Value)) Add(stat.Groups[1].Value, "ge", 10, false);
            return Gap;
        });
        t = StatOrMore.Replace(t, m => $" <{(m.Groups[4].Success ? "ge" : "le")}> {m.Groups[1].Value}{m.Groups[2].Value} {{{m.Groups[3].Value}}} "); // "60 point or higher games"
        // "Three 40 point games", "10 or more triple doubles", "30 points 3 times": how often.
        t = Times.Replace(t, m => { minGames = Math.Max(1, (int)Value(m.Groups[1].Value)); return m.Groups[2].Success ? " " : Gap; }, 1);
        t = Regex.Replace(t, @"\{TD\}", _ => { Add(StatNames.Doubles, "ge", 3, false); return Gap; });
        t = Regex.Replace(t, @"\{DD\}", _ => { Add(StatNames.Doubles, "ge", 2, false); return Gap; });
        if (cup) (type, round, side) = (SeasonTypes.Cup, cupRound, null);
        bool? won = clinched || whoWon ? true : null;
        t = NumOrMore.Replace(t, m => $" <ge> {m.Groups[1].Value}{m.Groups[2].Value} ");
        t = NumOrLess.Replace(t, m => $" <le> {m.Groups[1].Value}{m.Groups[2].Value} ");
        t = Regex.Replace(t, @"(<..>) +(?:<ge>|<le>) +(?=\d)", "$1 "); // "at least 30+"
        t = Regex.Replace(t, @"\s+", " ");
        // "70 win seasons", "teams that won at least 60 games"
        var winTotal = 0;
        if (players.Count == 0)
            t = WinTotal.Replace(t, m =>
            {
                var (op, number, word) = m.Groups[2].Success ? (m.Groups[1], m.Groups[2], m.Groups[3]) : (m.Groups[5], m.Groups[6], m.Groups[4]);
                winTotal = (int)Value(number.Value) + (op.Value == "gt" ? 1 : 0);
                won = word.Value.StartsWith('w');
                teamsHinted = true;
                return Gap;
            }, 1);
        t = MarginNum.Replace(t, m =>
        {
            var loss = m.Groups[1].Value.StartsWith("lo", StringComparison.Ordinal);
            won = !loss;
            teamsHinted = true;
            var value = Value(m.Groups[3].Value);
            var op = m.Groups[2].Success ? m.Groups[2].Value : "ge";
            if (loss) (value, op) = (-value, op switch { "ge" => "le", "gt" => "lt", "le" => "ge", "lt" => "gt", _ => op });
            Add("PLUS_MINUS", op, value, false);
            return Gap;
        });
        t = Allowed.Replace(t, m => { teamsHinted = true; return $" {m.Groups[1].Value}{{OPP_PTS}}"; });
        t = AllowedBare.Replace(t, m => { teamsHinted = true; return $" {m.Groups[1].Value}{{OPP_PTS}}"; }, 1);
        t = LineNums.Replace(t, m =>
        {
            var at = m.Groups[1].Success ? 1 : 4;
            foreach (var (stat, i) in new[] { ("PTS", 0), ("REB", 1), ("AST", 2) })
                if (m.Groups[at + i].Success) Add(stat, "ge", Value(m.Groups[at + i].Value), false);
            return Gap + "games ";
        });
        t = StatBetween.Replace(t, m => Range(m.Groups[1], m.Groups[2], m.Groups[3], m.Groups[4], m.Groups[5]));
        t = Between.Replace(t, m => m.Groups[5].Success
            ? Range(m.Groups[5], m.Groups[1], m.Groups[2], m.Groups[3], m.Groups[4])
            : Range(m.Groups[10], m.Groups[6], m.Groups[7], m.Groups[8], m.Groups[9]));
        string Range(Group stat, Group low, Group lowPct, Group high, Group highPct)
        {
            var percent = lowPct.Success || highPct.Success;
            var (a, b) = (Value(low.Value), Value(high.Value));
            Add(stat.Value, "ge", Math.Min(a, b), percent);
            Add(stat.Value, "le", Math.Max(a, b), percent);
            return Gap;
        }

        if (winTotal > 0) minGames = winTotal;

        t = NoStat.Replace(t, m => { Add(m.Groups[1].Value, "eq", 0, false); return Gap; });
        t = StatNumList.Replace(t, m => StatNum.Replace(m.Value, x => $"{{{x.Groups[1].Value}}} <ge> {x.Groups[2].Value}{x.Groups[3].Value}")); // "points 30 rebounds 10"
        // "points over 30, rebounds over 10" reads stat first; "over 30 points and 10 rebounds" number first.
        var firstStat = BareStat.Match(t);
        var firstOp = Regex.Match(t, Op);
        var statFirst = StatOpNum.Match(t) is { Success: true } s && s.Index == firstStat.Index && firstOp.Success && firstStat.Index < firstOp.Index
            && !Regex.IsMatch(t[..firstStat.Index], @"[\d%] ?$")
            && !Regex.IsMatch(t, $@"<..> ?{Num}{Of}{Stat}[^\d{{]*$"); // "by true shooting, at least 20 points"
        string StatThenNumber(string x) => StatOpNum.Replace(x, m => { Add(m.Groups[1].Value, m.Groups[2].Value, Value(m.Groups[3].Value), m.Groups[4].Success); return Gap; });
        if (statFirst) t = StatThenNumber(t);
        t = OpNumStat.Replace(t, m => { Add(m.Groups[4].Value, m.Groups[1].Value, Value(m.Groups[2].Value), m.Groups[3].Success); return Gap; });
        t = StatThenNumber(t);
        var limit = StatQuery.DefaultLimit;
        t = TopNumber.Replace(t, m => { limit = Math.Clamp((int)Value(m.Groups[2].Value), 1, StatQuery.DefaultLimit); return m.Groups[1].Value; }, 1);
        t = GamesNum.Replace(t, m =>
        {
            if (m.Groups[3].Success) return m.Value;
            minGames = Math.Max(1, (int)Value(m.Groups[2].Value) + (m.Groups[1].Value == "gt" ? 1 : 0));
            return Gap;
        }, 1);
        t = NumStat.Replace(t, m => { Add(m.Groups[3].Value, "ge", Value(m.Groups[1].Value), m.Groups[2].Success); return Gap; });
        t = StatNum.Replace(t, m => { Add(m.Groups[1].Value, "ge", Value(m.Groups[2].Value), m.Groups[3].Success); return Gap; });
        t = VerbOpNum.Replace(t, m =>
        {
            var percent = m.Groups[4].Success;
            var verb = m.Groups[1].Value;
            var average = verb.StartsWith("av", StringComparison.Ordinal);
            var stat = verb.StartsWith("al", StringComparison.Ordinal) ? StatNames.OppPts : percent || verb.StartsWith("sh", StringComparison.Ordinal) ? "FG%" : "PTS";
            if (stat == StatNames.OppPts) teamsHinted = true;
            Add(stat, m.Groups[2].Success ? m.Groups[2].Value : "ge", Value(m.Groups[3].Value), percent);
            return average ? " averaging " : Gap;
        });

        // ---- Order and kind of list ----
        bool descending = newest, superlative = false, leaders = false, amount = false; // amount: "most", which adds up
        if (sort == StatNames.Date) { /* newest or oldest first, whatever else is named */ }
        else if (Superlative.Match(t) is { Success: true } sup)
        {
            sort = SortKey(sup.Groups[2].Value);
            descending = !Regex.IsMatch(sup.Groups[1].Value, $"^(?:{LowWords})$");
            // The best turnover or foul count is the lowest.
            if (sort is not null && Stats.StatKeys.LowerIsBetter(sort) && sup.Groups[1].Value is "best" or "worst") descending = !descending;
            superlative = true;
            amount = sup.Groups[1].Value is "most" or "fewest" or "least";
            leaders = Regex.IsMatch(t, Stat + " leaders?");
            t = t[..sup.Index] + Gap + t[(sup.Index + sup.Length)..];
        }
        else if (LeadersIn.Match(t) is { Success: true } lead)
        {
            sort = SortKey(lead.Groups[1].Success ? lead.Groups[1].Value : lead.Groups[2].Value);
            leaders = !Regex.IsMatch(lead.Value, "^(?:sort|order|rank)");
            superlative = leaders;
            t = t[..lead.Index] + Gap + t[(lead.Index + lead.Length)..];
        }
        else if (Regex.Match(t, @"\b(highest|top|best|most|leading|lowest|worst)[- ]scoring\b") is { Success: true } scoring)
        {
            (sort, superlative, descending) = ("PTS", true, !Regex.IsMatch(scoring.Groups[1].Value, $"^(?:{LowWords})$"));
            leaders = !SingleGame.IsMatch(t) && (position is not null || Regex.IsMatch(t, @"\b(?:players?|rookies?)\b"));
        }
        else if (Regex.Match(t, @"\b(best|highest|top|worst|lowest)[- ]shooting\b") is { Success: true } shooting)
        {
            (sort, superlative, descending) = ("FG%", true, !Regex.IsMatch(shooting.Groups[1].Value, $"^(?:{LowWords})$"));
        }
        else if (Regex.IsMatch(t, @"\bscoring leaders?\b|\bleading scoring\b")) (sort, superlative, leaders) = ("PTS", true, true);
        // "Best players", "top performances": by performance score, or by the stat named elsewhere ("top players in steals").
        if (!superlative && Best.Match(t) is { Success: true } best)
        {
            var worst = Regex.IsMatch(best.Groups[1].Value, $"^(?:{LowWords})$");
            var group = !Regex.IsMatch(best.Groups[2].Value, "^(?:perf.*ances?|games?|nights?|outings?|showings?)$");
            var named = BareStat.Match(t) is { Success: true } stat ? SortKey(stat.Groups[1].Value) : null;
            if (sort is null && (named is null || group))
            {
                sort = named ?? (best.Groups[2].Value.StartsWith("team", StringComparison.Ordinal) ? "PLUS_MINUS" : StatNames.Score);
                descending = worst == Stats.StatKeys.LowerIsBetter(sort);
                (superlative, leaders) = (true, group && !best.Groups[2].Value.StartsWith("team", StringComparison.Ordinal));
            }
        }
        // "Best seasons by a center": by performance score, or by whatever stat is named.
        if (unit && !superlative && winTotal == 0 && conditions.All(c => c.Stat != StatNames.Doubles) && Regex.Match(t, @"\b(best|greatest|finest|top|worst)\b") is { Success: true } standout)
        {
            sort ??= BareStat.Match(t) is { Success: true } stat ? SortKey(stat.Groups[1].Value) : null;
            var ofTeams = players.Count == 0 && !playersOfTeam && position is null && !RookieWord.IsMatch(t) && (team is not null || Regex.IsMatch(t, @"\bteams?\b")) && !Regex.IsMatch(t, @"\bplayers?\b");
            teamsHinted |= ofTeams;
            sort ??= !ofTeams ? StatNames.Score : Cut(ref t, Defensive) ? StatNames.OppPts : "PLUS_MINUS";
            descending = (standout.Value == "worst") == (Stats.StatKeys.LowerIsBetter(sort) || sort == StatNames.OppPts);
            superlative = true;
        }
        // "Blocking everything, 7 or more": a number on its own belongs to the only stat named.
        if (conditions.Count == 0 && BareStat.Matches(t) is { Count: 1 } single && LoneLimit.Matches(t) is { Count: 1 } lone)
        {
            Add(single[0].Groups[1].Value, lone[0].Groups[1].Value, Value(lone[0].Groups[2].Value), lone[0].Groups[3].Success);
            if (conditions.Count > 0) t = t[..lone[0].Index] + Gap + t[(lone[0].Index + lone[0].Length)..];
        }
        if (part is not null && (sort == StatNames.Score || conditions.Any(c => c.Stat == StatNames.Score) || t.Contains("{SCORE}", StringComparison.Ordinal)))
        {
            // "Best 4th quarters" means the most points. Only a score asked for by name goes unanswered.
            if (scoreNamed)
            {
                notDone.Add("performance score");
                missing.Add("Pivot has performance scores for whole games only.");
            }
            conditions.RemoveAll(c => c.Stat == StatNames.Score);
            t = t.Replace("{SCORE}", Gap);
            if (sort == StatNames.Score) sort = "PTS";
        }
        var sortGiven = sort is not null; // a stat merely mentioned isn't an order
        t = BareStat.Replace(t, m => { sort ??= SortKey(m.Groups[1].Value); return Gap; });

        var averaging = Cut(ref t, Averaging);
        var totals = Cut(ref t, Totals);
        var howMany = Cut(ref t, HowMany);
        var rookies = Cut(ref t, RookieWord) || rookieSeason && players.Count > 0;
        if (Cut(ref t, OnRoad)) home = false;
        else if (Cut(ref t, AtHome)) home = true;
        if (whoWon) { }
        else if (Cut(ref t, Winning)) won ??= true;
        else if (Cut(ref t, Losing)) won ??= false;
        var most = !superlative && Regex.IsMatch(t, @"\bmost\b");
        if (!superlative && Regex.IsMatch(t, @"\bfewest\b")) (most, descending) = (true, false);
        var singleGame = onePlayoffGame || ofSeries || SingleGame.IsMatch(t);

        t = Regex.Replace(t, @"\bthe ball\b", " "); // not LaMelo
        players.AddRange(entities.TakeSingleNames(ref t, Filler).Where(p => players.All(x => x.Id != p.Id)));

        // "LeBron Lakers Celtics": the teams aren't playing each other so much as saying which of his games.
        if (paired && players.Count > 0) (team, opponent) = (unopposed[0].Team, null);

        // "Steph lighting up the Celtics": a team the player was never on can only be the opponent.
        if (players.Count > 0 && team is { } other && opponent is null && !players.Any(p => db.PlayedFor(p.Id, other.Id))) (team, opponent) = (null, other);

        // "Kobe 81": the points of a named player's game.
        if (players.Count == 1 && conditions.Count == 0 && sort is null)
            t = Regex.Replace(t, @"(?<![\d.<>] ?)\b([2-9]\d|100)\b(?! ?[%\d])", m => { Add("PTS", "ge", Value(m.Value), false); return Gap; });

        // "Curry vs LeBron": the games they played against each other, when there are any.
        // Whole seasons, not the calendar years they fall in: "seasons from 2015 to 2018".
        if ((bySeason || bySeries) && period is { From: { Month: 1, Day: 1 } opens, To: { Month: 12, Day: 31 } closes } && opens.Year != closes.Year) period = StatPeriods.SeasonsBetween(opens.Year, closes.Year);
        var several = period is { FirstSeason: { } opening, LastSeason: { } closing } && opening != closing && (period.Only is not null || period.Label.Contains(" to ", StringComparison.Ordinal));
        var faceOff = players.Count > 1 && !several && opponent is null && Versus.IsMatch(t) && Met(db, players);

        if (streak)
        {
            // A streak of nothing in particular is one of wins, and wins are a team's unless a player is named.
            if (conditions.Count == 0 && sort is null) won ??= true;
            if (conditions.Count == 0) teamsHinted = true;
            minGames = inARow ?? minGames;
        }

        if (whoWon || won is not null && conditions.Count == 0 && most && (unit || oneSeason)) teamsHinted = true;
        if (unit && team is not null && !playersOfTeam && position is null && sort is null or "PLUS_MINUS") teamsHinted = true;
        var saysTeams = Regex.IsMatch(t, @"\bteams?\b") && !Regex.IsMatch(t, @"\bplayers?\b|\bwho\b") && players.Count == 0;
        var saysPlayers = players.Count > 0 || rookies || position is not null || leaders || Regex.IsMatch(t, @"\bplayers?\b|\bwho\b|\banyone\b|\bsomeone\b|\bguys?\b");
        if (whoWon || winTotal > 0) saysPlayers = players.Count > 0;
        var teams = saysTeams || !saysPlayers && (teamsHinted
            || team is not null && conditions.Count == 0 && sort is null or StatNames.Date
            || conditions.Any(c => c.Stat == "PTS" && c.Op != StatOp.Under && c.Op != StatOp.AtMost && c.Value < 250 && c.Value >= part switch
            {
                null => 75, StatPart.Overtime => 25, StatPart.FirstHalf or StatPart.SecondHalf or StatPart.AnyHalf => 56, _ => 38, // more than any player ever had
            }));

        // Numbers no player reaches in one game can only be totals.
        var beyondOneGame = conditions.Any(c => c.Value > c.Stat switch
        {
            "PTS" => teams ? 250 : 100, "REB" => teams ? 90 : 55, "AST" => teams ? 60 : 30, "FG3M" => teams ? 40 : 16, "STL" => teams ? 30 : 12,
            "BLK" => teams ? 30 : 18, _ => double.PositiveInfinity,
        });
        if (averaging && conditions.RemoveAll(c => c is { Stat: StatNames.Doubles, Value: 3 }) > 0) // averaging a triple-double
            foreach (var stat in new[] { "PTS", "REB", "AST" }) Add(stat, "ge", 10, false);
        // "Best three point percentage, min 5 attempts" and "players shooting 40% from three" are about more than one game.
        var volumeOnly = conditions.Count > 0 && conditions.All(c => c.Stat is "FGA" or "FG3A" or "FTA");
        var ofRates = !singleGame && !teams && players.Count == 0 && (volumeOnly && superlative && sort is not null && StatNames.IsRate(sort)
            || shootingPlayers && conditions.Any(c => StatNames.IsPercent(c.Stat)) && conditions.All(c => StatNames.IsPercent(c.Stat) || c.Stat is "FGA" or "FG3A" or "FTA"));
        var doubles = conditions.Any(c => c.Stat == StatNames.Doubles);
        streak &= conditions.Count > 0 || won is not null;
        // "Curry 2016 season", "LeBron this season", "Kobe career stats": who and which season, and nothing about games.
        var summary = !unit && !streak && !singleGame && conditions.Count == 0 && sort is null && !superlative && !most && !howMany && !ofSeries && round is null && type != SeasonTypes.Playoffs
            && opponent is null && home is null && won is null && minGames is null && (players.Count > 0 || team is not null)
            && (period is { FirstSeason: { } from, LastGames: null } && from == period.LastSeason || several || period is { From: { Month: 1, Day: 1 } d1, To: { Month: 12, Day: 31 } d2 } && d1.Year == d2.Year || career || seasonStats || rookieSeason);
        if (summary && rookieSeason) period ??= StatPeriod.AllTime;
        if (summary && period is null) (unit, bySeason) = (true, true); // "Kobe season averages"
        if (teams && sort == StatNames.Score) sort = "PLUS_MINUS"; // teams have no performance score
        var show =
            streak ? StatShow.Streaks
            : winTotal > 0 || whoWon && conditions.Count == 0 && sort is null ? StatShow.Counts
            : summary ? totals ? StatShow.Totals : StatShow.Averages
            : unit && (doubles || conditions.Count > 0 && singleGame || won is not null && most && sort is null) ? StatShow.Counts
            : unit ? totals || beyondOneGame || amount && !averaging && !StatNames.IsRate(sort!) ? StatShow.Totals : StatShow.Averages
            : faceOff && conditions.Count == 0 && sort is null && !singleGame ? StatShow.Averages
            : totals || beyondOneGame ? StatShow.Totals
            : sort == StatNames.Date ? StatShow.Games
            : (averaging || ofRates) && !doubles ? StatShow.Averages
            : leaders && conditions.Count > 0 && !singleGame && minGames is null && !doubles ? StatShow.Averages
            : players.Count > 1 && conditions.Count == 0 && sort is null && !singleGame && period is null ? StatShow.Averages
            : conditions.Count > 0 && (minGames is not null || most && !howMany) ? StatShow.Counts
            : (won is not null || home is not null) && most && conditions.Count == 0 && sort is null ? StatShow.Counts
            : conditions.Count > 0 && !superlative && sort is null ? StatShow.Games
            : superlative && conditions.Count == 0 && !singleGame ? leaders || teams || sort is not null && StatNames.IsRate(sort) ? StatShow.Averages : StatShow.Totals
            : bySeason && conditions.Count == 0 ? StatShow.Averages
            : minGames is not null ? StatShow.Averages
            : StatShow.Games;
        if (show == StatShow.Totals && conditions.Any(c => c.Stat == StatNames.Doubles)) show = StatShow.Counts;
        if (period is { From: not null } && period.From == period.To) show = StatShow.Games;

        // ---- Defaults ----
        // Seasons one by one without saying which is best: in order.
        if (unit && sort is null && show == StatShow.Averages && conditions.Count == 0 && (players.Count > 0 || team is not null)) (sort, descending) = (StatNames.Date, true);
        // "In 1987" is the season that ended then, when it is about whole seasons.
        if (period is { From: { Month: 1, Day: 1 } january, To: { Month: 12, Day: 31 } december } && january.Year == december.Year
            && show is StatShow.Averages or StatShow.Totals or StatShow.Counts && period is not null && type is null or SeasonTypes.Regular && (unit || bySeason || show != StatShow.Counts))
            period = StatPeriod.Season(Seasons.Format(january.Year - 1));
        // Several seasons named are meant one by one, in order.
        if (several && show is (StatShow.Averages or StatShow.Totals or StatShow.Counts))
        {
            bySeason = !bySeries;
            if ((sort is null || sort == StatNames.Date && unit) && show == StatShow.Averages && conditions.Count == 0 && players.Count + (team is null ? 0 : 1) > 0) (sort, descending) = (StatNames.Date, false);
        }
        if (winTotal > 0)
        {
            bySeason = true;
            type ??= SeasonTypes.Regular;
            if (winTotal >= 50) period ??= StatPeriod.AllTime;
        }
        if (type is null && bySeason && show == StatShow.Counts) type = SeasonTypes.Regular; // "most wins in a season", "most triple-doubles in a season"
        // The best there ever was "in a playoff game", or in the Cup.
        if (onePlayoffGame && (most || superlative) && conditions.Count == 0 || cup) period ??= StatPeriod.AllTime;
        if (type == SeasonTypes.Playoffs && players.Count > 0) period ??= StatPeriod.AllTime; // "LeBron playoff averages"
        if (unit || ofSeries || faceOff || career && players.Count > 0) period ??= StatPeriod.AllTime;
        if (whoWon) period ??= DefaultPeriod(db, today, SeasonTypes.Playoffs, []);
        // One player's or team's series, game by game.
        if (sort is null && conditions.Count == 0 && show == StatShow.Games && (round is not null || ofPlayoffs || type == SeasonTypes.Playoffs) && seriesGame is null && (players.Count > 0 || team is not null)
            && period is { FirstSeason: { } year } && (year == period.LastSeason || several)) (sort, descending) = (StatNames.Date, false);
        // "The last time" and numbers no one season holds look back over everything.
        if (sort == StatNames.Date || show == StatShow.Totals && !teams && conditions.Any(c => c.Than is null && c.Value >= c.Stat switch
        {
            "PTS" => 3000, "REB" => 1500, "AST" => 1000, "FG3M" => 400, "STL" => 250, "BLK" => 350, "MIN" => 3600, _ => double.PositiveInfinity,
        })) period ??= StatPeriod.AllTime;
        // Tens are so rare that "legendary performances" means ever, not this season.
        if (conditions.Any(c => c is { Stat: StatNames.Score, Op: StatOp.AtLeast, Value: >= 10 })) period ??= StatPeriod.AllTime;
        // The Finals come once a year: a question about them means all of them, unless it asks who was best.
        if (round is not null && (show != StatShow.Averages || players.Count > 0)) period ??= StatPeriod.AllTime;
        period ??= DefaultPeriod(db, today, type, players);
        if (period is { LastGames: not null, FirstSeason: null } && opponent is null && DefaultPeriod(db, today, type, players) is { FirstSeason: { } only })
            period = period with { FirstSeason = only, LastSeason = only };
        if (type is null && !faceOff && show is StatShow.Averages or StatShow.Totals or StatShow.Streaks) type = SeasonTypes.Regular;
        var meaningful = conditions.Count > 0 || sort is not null || players.Count > 0 || team is not null || opponent is not null
            || won is not null || home is not null || rookies || minGames is not null || position is not null || round is not null || ofSeries || unit;

        var unread = LeftOver.Matches(t).Select(m => m.Value)
            .Select(w => w switch { "<gt>" => "over", "<lt>" => "under", "<ge>" => "at least", "<le>" => "at most", "<eq>" => "exactly", _ => w })
            .Where(w => !Filler.Contains(w) && w.Length > 0 && w != ".").Concat(notDone).Distinct().ToList();

        // Nothing but a day or a round: its best performances.
        if (sort is null && conditions.Count == 0 && show == StatShow.Games && unread.Count == 0 && !teams && players.Count == 0 && team is null && opponent is null
            && won is null && home is null && (part is not null || periodGiven || round is not null || ofSeries || position is not null))
        {
            sort = part is null ? StatNames.Score : "PTS";
            meaningful = true;
        }
        missing.AddRange(unread.Select(StatGaps.Why).OfType<string>());
        meaningful |= clutch;
        var query = new StatQuery
        {
            Clutch = clutch,
            Teams = teams, Show = show, Conditions = conditions, Period = period, SeasonType = type, Players = teams ? [] : players,
            Part = part, Team = team, Opponent = opponent, Home = home, Won = won, Rookies = rookies && !teams, BySeason = bySeason,
            Position = teams ? null : position, Round = round, Side = side, SeriesGame = seriesGame, Stakes = stakes, FaceOff = faceOff && !teams, BySeries = bySeries,
            MinGames = minGames, Limit = limit, Descending = descending || show == StatShow.Streaks, Active = active && show == StatShow.Streaks,
            Sort = show == StatShow.Streaks ? StatNames.Games : sort ?? (show == StatShow.Counts ? StatNames.Games : DefaultSort(conditions)),
        };
        if (StatFeeds.Of(query) is not null)
        {
            var gone = new List<string>();
            query = StatFeeds.Fit(query, leaders || averaging || sort is null, DefaultPeriod(db, today, type, players), gone, missing);
            if (query.Sort == StatNames.DefRating && !superlative) query = query with { Descending = false }; // the best first
            notDone.AddRange(gone);
            unread.AddRange(gone.Except(unread).ToList());
        }
        return new StatParse(WithVolume(query), unread, meaningful, periodGiven)
        {
            Missing = missing.Distinct().ToList(), Impossible = unread.Where(w => notDone.Contains(w) || StatGaps.Why(w) is not null).ToList(),
            Puzzling = !meaningful && missing.Count == 0 || unread.Except(notDone).Any(w => StatGaps.Why(w) is null), SortGiven = sortGiven,
        };
    }

    /// <summary>
    /// A shooting percentage alone is won by whoever took one shot. When nothing else limits the list, adds a visible
    /// minimum number of attempts, which the results page lets the user remove.
    /// </summary>
    internal static StatQuery WithVolume(StatQuery q)
    {
        if (q.Players.Count > 0 || q.Teams || q.Show is StatShow.Totals or StatShow.Counts or StatShow.Streaks) return q;
        if (StatFeeds.Of(q) == SeasonFeeds.SeasonFeed.Ratings)
            return q.Conditions.Any(c => c.Stat == "MIN") ? q : q with { Conditions = [.. q.Conditions, new StatCondition("MIN", StatOp.AtLeast, StatFeeds.LeastMinutes, Implied: true)] };
        var percent = StatNames.IsPercent(q.Sort) ? q.Sort : q.Conditions.FirstOrDefault(c => StatNames.IsPercent(c.Stat))?.Stat;
        if (percent is null || q.Conditions.Any(c => !StatNames.IsPercent(c.Stat))) return q;
        var game = q.Show == StatShow.Games;
        var (stat, least) = percent switch
        {
            "3P%" => ("FG3A", game ? 5 : 3), "FT%" => ("FTA", game ? 5 : 2), _ => ("FGA", game ? 10 : 6),
        };
        if (q.Part is not null) least = Math.Max(1, least / 2); // a quarter has fewer
        return q with { Conditions = [.. q.Conditions, new StatCondition(stat, StatOp.AtLeast, q.Clutch ? stat == "FGA" ? 1 : 0.5 : least, Implied: true)] };
    }

    /// <summary>Whether any two of the players were ever on opposite sides.</summary>
    private static bool Met(PivotDb db, List<NamedId> players) => db.Query(
        "SELECT 1 FROM player_game_lines a JOIN player_game_lines b ON b.game_id = a.game_id AND b.team_id <> a.team_id AND b.min IS NOT 0 " +
        "WHERE a.player_id = $a AND a.min IS NOT 0 AND b.player_id = $b LIMIT 1", [("$a", players[0].Id), ("$b", players[1].Id)], r => r.GetInt32(0)).Count > 0;

    private static string DefaultSort(List<StatCondition> conditions)
    {
        if (conditions.Count == 0 || conditions.Any(c => c.Stat == "PTS")) return "PTS";
        var first = conditions[0];
        return first.Stat == StatNames.Doubles || first.Op is StatOp.Under or StatOp.AtMost or StatOp.Exactly ? "PTS" : first.Stat;
    }

    /// <summary>
    /// No period means this season. For the playoffs before this season's have begun, last season; for named players who
    /// haven't played this season, their whole careers.
    /// </summary>
    private static StatPeriod DefaultPeriod(PivotDb db, DateOnly today, string? type, List<NamedId> players)
    {
        var current = Seasons.Current(today);
        if (players.Count > 0 && !players.All(p => db.PlayedInSeason(p.Id, current))) return StatPeriod.AllTime;
        if (type == SeasonTypes.Playoffs && today.Month is >= 10 or <= 3)
            return StatPeriod.Season(Seasons.All(today).Skip(1).FirstOrDefault() ?? current, "Last season");
        return StatPeriod.Season(current, "This season");
    }

    private static StatCondition? Condition(string stat, string op, double value, bool percent)
    {
        stat = stat switch
        {
            "3P?" => percent || value > 14 ? "3P%" : "FG3M",
            "FG3M" when percent => "3P%", "FTM" when percent => "FT%", "FGM" or "FGA" when percent => "FG%",
            _ => stat,
        };
        if (!StatNames.IsKnown(stat)) return null;
        if (stat != "PLUS_MINUS") value = Math.Abs(value); // the hyphen of "mid-30", not a minus
        if (StatNames.IsPercent(stat) && value > 1) value /= 100;
        return new StatCondition(stat, op switch
        {
            "ge" => StatOp.AtLeast, "gt" => StatOp.Over, "le" => StatOp.AtMost, "lt" => StatOp.Under, _ => StatOp.Exactly,
        }, Math.Round(value, 4));
    }

    private static string? SortKey(string stat) => stat == "3P?" ? "3P%" : StatNames.IsKnown(stat) ? stat : null;

    private static double Value(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Lower case, no accents, apostrophes or sentence punctuation; commas become breaks.</summary>
    internal static string Prepare(string text)
    {
        if (text.Length > MaxText) text = text[..MaxText];
        var t = PivotDb.Fold(text)!.Replace('\u2019', '\'').Replace('\u2212', '-').Replace('\u2013', '-').Replace('\u2014', ' ').Replace("\u2265", ">=").Replace("\u2264", "<=");
        t = Regex.Replace(t, @"[{}~]", " ");
        t = Regex.Replace(t, @"(?<=[a-z])'s\b|(?<=s)'(?= |$)", "");
        t = t.Replace("'", "");
        t = Regex.Replace(t, @"(?<=\d),(?=\d{3}\b)", "");
        t = Regex.Replace(t, @"(?<=\d)(?=(?:points?|pts|reb|ast|assist|board|stl|blk|steal|block|min|game|turnover|threes?)[a-z]*\b)", " "); // "30points"
        t = Regex.Replace(t, @"(?<=\d) ?(?:percent|per cent|pct)\b", "%");
        t = Regex.Replace(t, @"(?<=\b[a-z])\.(?=[a-z]\b|\s|$)", ""); // P.J.
        t = Regex.Replace(t, @"\.(?!\d)", " ");
        t = Regex.Replace(t, @"[,;:!?""()&]", m => m.Value == "&" ? " and " : Gap);
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    private static string Swap(string t, IEnumerable<(Regex Pattern, string Token)> words)
    {
        // Tokens already in place are left alone: only the text between them is searched.
        foreach (var (pattern, token) in words)
            t = string.Concat(Regex.Split(t, @"(\{[^}]*\}|<[a-z]{2}>)").Select(part =>
                part.StartsWith('{') || Regex.IsMatch(part, "^<[a-z]{2}>$") ? part : pattern.Replace(part, " " + token + " ")));
        return Regex.Replace(t, @"\s+", " ");
    }

    private static string Numbers(string t)
    {
        t = Regex.Replace(t, @"\b(twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)[- ](one|two|three|four|five|six|seven|eight|nine)\b",
            m => (NumberWords[m.Groups[1].Value] + NumberWords[m.Groups[2].Value]).ToString(CultureInfo.InvariantCulture));
        return Regex.Replace(t, @"\b[a-z]+\b", m => m.Value != "one" && NumberWords.TryGetValue(m.Value, out var n) ? n.ToString(CultureInfo.InvariantCulture) : m.Value);
    }

    /// <summary>The numbers a question mentions, in digits or words, and its words. For checking what the model claims.</summary>
    internal static (HashSet<double> Numbers, HashSet<string> Words) Mentions(string question)
    {
        var t = Numbers(Prepare(question));
        return (Regex.Matches(t, @"\d+(?:\.\d+)?|\.\d+").Select(m => Value(m.Value)).ToHashSet(),
            Regex.Matches(t, "[a-z]+").Select(m => m.Value).ToHashSet());
    }

    private static bool Cut(ref string t, Regex pattern)
    {
        var result = pattern.Replace(t, Gap);
        var changed = result != t;
        t = result;
        return changed;
    }
}
