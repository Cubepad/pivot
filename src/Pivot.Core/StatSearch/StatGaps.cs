using System.Text.RegularExpressions;

namespace Pivot.Core.StatSearch;

/// <summary>What people ask for that Pivot's data can't answer, with the reason, so a question is never quietly half answered.</summary>
internal static class StatGaps
{
    private static readonly (Regex Words, string Why)[] All = new (string, string)[]
    {
        ("buzzer", "Pivot can search the clutch, the last five minutes of close games, but not single shots."),
        ("quarters?|half|halves", "Pivot can search one quarter or half of a game at a time."),
        ("overtime|ot", "Pivot can search what players did in overtime, but not list the games that went to it."),
        ("bench|starters?|starting|started|starts|reserves?|subs?|substitutes?|sixth", "Pivot doesn't know who started for most games."),
        ("young|younger|youngest|old|older|oldest|age|aged|teenagers?|teens?", "Pivot can't search by age."),
        ("tall|taller|tallest|short|shorter|shortest|height|weight|heaviest|european|canadian|american|french|serbian|australian|german|spanish|greek|international|foreign|" +
            "country|countries|college|drafted|undrafted|draft|lottery|pick|picks|handed|lefty|lefties", "Pivot can't mix height, country, college or the draft with game stats."),
        ("comebacks?|deficits?", "Pivot doesn't keep how the lead changed in a searchable form."),
        ("improved|improvement|improving|sophomores?|straight|consecutive", "A search can't compare one season with the one before."),
        ("stretch|stretches|months", "Pivot compares games, series and seasons, not months or stretches of games."),
        ("defensive|defenders?|defender|defense|defence|lockdown", "There is no single stat for defence. Try defensive rating, steals or blocks."),
        ("allstar|star|stars", "Pivot can list the All-Stars, but not mix them with game stats or tell when the break was."),
        ("36|possessions?|per100", "Pivot has stats per game, not per 36 minutes. Offensive and defensive rating are per 100 possessions."),
        ("dunks?|dunked|layups?|midrange|paint|corner|assisted|unassisted|fastbreak|deflections?|charges?|screens?", "Box scores don't say what kind of play it was."),
        ("fame|hof|retired", "Pivot can list who is in the Hall of Fame, but not mix that with game stats."),
        ("awards?|dpoy|allnba", "Pivot can list who won awards, but not mix that with game stats."),
        ("injur(?:ed|y|ies)", "Pivot can't search injuries. Home, teams and players show who is hurt."),
        ("salary|salaries|paid|contracts?|coach(?:es)?|refs?|referees?", "Pivot only has games and their stats."),
    }.Select(x => (new Regex($"^(?:{x.Item1})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), x.Item2)).ToArray();

    public const string Age = "Pivot can't search by age.";

    /// <summary>Why the word can't be answered, or null when nothing here knows it.</summary>
    public static string? Why(string word) => All.Where(x => x.Words.IsMatch(word)).Select(x => x.Why).FirstOrDefault();
}
