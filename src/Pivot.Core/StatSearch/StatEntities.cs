using System.Text.RegularExpressions;
using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.StatSearch;

/// <summary>
/// The player and team names a question can mention. Built once per search from the database. Full names are found first;
/// a lone first or last name only once the rest of the sentence is read, so "green" or "young" isn't taken too eagerly.
/// </summary>
internal sealed class StatEntities
{
    private const string Gap = " ~ ";
    private static readonly Regex Word = new("[a-z0-9]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly HashSet<string> Suffixes = ["jr", "sr", "ii", "iii", "iv", "v"];

    private static readonly Dictionary<string, string> TeamAliases = new()
    {
        ["sixers"] = "76ers", ["blazers"] = "trail blazers", ["cavs"] = "cavaliers", ["mavs"] = "mavericks", ["wolves"] = "timberwolves",
        ["t wolves"] = "timberwolves", ["dubs"] = "warriors", ["clips"] = "clippers", ["nugs"] = "nuggets", ["pels"] = "pelicans",
        ["grizz"] = "grizzlies", ["okc"] = "thunder", ["gsw"] = "warriors", ["philly"] = "76ers", ["nola"] = "pelicans", ["sonics"] = "supersonics",
    };

    private static readonly Dictionary<string, string> PlayerAliases = new()
    {
        ["sga"] = "shai gilgeous alexander", ["wemby"] = "victor wembanyama", ["kd"] = "kevin durant", ["steph"] = "stephen curry",
        ["bron"] = "lebron james", ["kat"] = "karl anthony towns", ["pg13"] = "paul george", ["cp3"] = "chris paul", ["ant man"] = "anthony edwards",
        ["greek freak"] = "giannis antetokounmpo", ["the joker"] = "nikola jokic", ["dame"] = "damian lillard", ["melo"] = "carmelo anthony",
        ["tmac"] = "tracy mcgrady", ["mj"] = "michael jordan", ["shaq"] = "shaquille oneal",
        ["ad"] = "anthony davis", ["ant"] = "anthony edwards", ["jt"] = "jayson tatum", ["kg"] = "kevin garnett", ["vc"] = "vince carter",
        ["d wade"] = "dwyane wade", ["dwade"] = "dwyane wade", ["russ"] = "russell westbrook", ["the beard"] = "james harden", ["king james"] = "lebron james",
        ["black mamba"] = "kobe bryant", ["chef curry"] = "stephen curry", ["joker"] = "nikola jokic", ["jdub"] = "jalen williams", ["dlo"] = "dangelo russell",
    };

    private readonly PivotDb _db;
    private readonly int _latestYear;
    private readonly Dictionary<string, List<Player>> _full = new();
    private readonly Dictionary<string, List<Player>> _single = new();
    private readonly Dictionary<string, NamedId> _teams = new();
    private readonly Dictionary<string, string> _abbreviations = new(); // "BOS" → "celtics"

    public StatEntities(PivotDb db)
    {
        _db = db;
        var all = db.GetAllPlayers();
        _latestYear = all.Count == 0 ? 0 : all.Max(p => p.ToYear);
        foreach (var p in all)
        {
            var words = Words(p.Name);
            if (words.Count == 0) continue;
            Add(_full, string.Join(' ', words), p);
            if (words.Count > 2 && Suffixes.Contains(words[^1]))
            {
                words.RemoveAt(words.Count - 1);
                Add(_full, string.Join(' ', words), p);
            }
            foreach (var w in words.Distinct()) if (w.Length > 2) Add(_single, w, p);
        }

        // Oldest first, so a name or city that moved (Hornets, Charlotte) ends up with the team that uses it now.
        var rows = db.GetTeamNames().OrderBy(t => t.Season, StringComparer.Ordinal).ToList();
        var latest = rows.GroupBy(t => t.TeamId).ToDictionary(g => g.Key, g => TeamNames.Display(g.Last()));
        foreach (var t in rows)
        {
            var name = Words(TeamNames.Display(t));
            if (name.Count < 2) continue;
            var team = new NamedId(t.TeamId, latest[t.TeamId]);
            var nick = name.Count > 2 && name[^2] == "trail" ? 2 : 1;
            var nickname = string.Join(' ', name.Skip(name.Count - nick));
            _teams[string.Join(' ', name)] = team;
            _teams[nickname] = team;
            if (t.Abbreviation.Length == 3) _abbreviations[t.Abbreviation] = nickname;
            var city = string.Join(' ', name.Take(name.Count - nick));
            if (city is not ("los angeles" or "la")) _teams[city] = team; // two teams play there
        }
        foreach (var (alias, nickname) in TeamAliases)
            if (_teams.TryGetValue(nickname, out var t)) _teams.TryAdd(alias, t);
    }

    private static void Add(Dictionary<string, List<Player>> map, string key, Player p) =>
        (map.TryGetValue(key, out var list) ? list : map[key] = []).Add(p);

    /// <summary>A name's words as they appear in prepared text: no accents, apostrophes or full stops, hyphens split.</summary>
    private static List<string> Words(string name) =>
        Word.Matches(PivotDb.Fold(name)!.Replace("'", "").Replace("\u2019", "").Replace(".", "")).Select(m => m.Value).ToList();

    /// <summary>Team abbreviations typed in capitals ("BOS") become the team's nickname; in lower case "was" and "den" are words.</summary>
    public string ExpandAbbreviations(string text)
    {
        if (!text.Any(char.IsLower)) return text;
        return Regex.Replace(text, @"\b[A-Z]{3}\b", m => _abbreviations.TryGetValue(m.Value, out var nickname) ? nickname : m.Value,
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>Puts right small typing slips in names and stats, e.g. "leborn" or "asists".</summary>
    public string Spell(string text, ISet<string> ordinary)
    {
        var teamWords = _teams.Keys.SelectMany(k => k.Split(' ')).ToHashSet();
        text = StatWordings.SpellTogether(text, ordinary.Contains, (a, b) => _full.Keys.Any(k => $" {k} ".Contains($" {a} {b} ", StringComparison.Ordinal)));
        return StatWordings.Spell(text, w => ordinary.Contains(w) || _single.ContainsKey(w) || teamWords.Contains(w) || PlayerAliases.ContainsKey(w) || TeamAliases.ContainsKey(w),
            _single.Where(x => x.Value.Any(p => p.ToYear >= _latestYear)).Select(x => x.Key).Concat(teamWords).Distinct());
    }

    /// <summary>What a word nobody could place may have been as part of a name: "koby" before "bryant", "step" for "steph".</summary>
    public IEnumerable<string> MeantName(string word, string? before, string? after)
    {
        if (word.Length < 3) yield break;
        var allowed = word.Length >= 7 ? 2 : 1;
        var full = new List<(string Word, List<Player> Players)>();
        foreach (var (key, players) in _full)
        {
            var names = key.Split(' ');
            for (var i = 0; i < names.Length; i++)
                if ((i > 0 && names[i - 1] == before || i + 1 < names.Length && names[i + 1] == after) && StatWordings.Slips(word, names[i]) <= allowed) full.Add((names[i], players));
        }
        if (full.Count > 0)
        {
            var best = Best(full.SelectMany(f => f.Players).DistinctBy(p => p.PlayerId).ToList());
            yield return full.First(f => f.Players.Any(p => p.PlayerId == best.Id)).Word;
        }
        foreach (var nickname in _teams.Keys)
            if (nickname.Length >= 5 && !nickname.Contains(' ') && StatWordings.Slips(word, nickname) == 1) yield return nickname; // "nicks"
        foreach (var alias in PlayerAliases.Keys)
            if (alias.Length >= 5 && !alias.Contains(' ') && alias[0] == word[0] && StatWordings.Slips(word, alias) == 1) yield return alias;
    }

    /// <summary>Takes full player names and well-known nicknames out of the text.</summary>
    public List<NamedId> TakePlayers(ref string text)
    {
        foreach (var (alias, name) in PlayerAliases)
            text = Regex.Replace(text, $@"\b{alias}\b", name, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return Take(ref text, 2, 5, key => _full.TryGetValue(key, out var list) ? Best(list) : null);
    }

    private const int KnownByOneName = 1000;

    /// <summary>
    /// Takes single first or last names out of what is left, skipping ordinary words. A retired player with few points
    /// needs a full name: "on the glass" isn't about Gerald Glass.
    /// </summary>
    public List<NamedId> TakeSingleNames(ref string text, ISet<string> ordinary) =>
        Take(ref text, 1, 1, key => !ordinary.Contains(key) && _single.TryGetValue(key, out var list) && IsKnown(list)
            ? key == "jordan" && _full.TryGetValue("michael jordan", out var michael) ? Best(michael) : Best(list)
            : null);

    private bool IsKnown(List<Player> players) => players.Any(p => p.ToYear >= _latestYear)
        || _db.GetCareerPoints(players.Select(p => p.PlayerId).ToList()).Values.Any(points => points >= KnownByOneName);

    /// <summary>Takes team names out of the text, each with the words just before it, which say whose side it is on.</summary>
    public List<(NamedId Team, string Before)> TakeTeams(ref string text)
    {
        var found = new List<(NamedId, string)>();
        for (var length = 4; length >= 1; length--)
        {
            var words = Word.Matches(text).ToList();
            for (var i = words.Count - length; i >= 0; i--)
            {
                if (Phrase(text, words, i, length) is not { } key || !_teams.TryGetValue(key, out var team)) continue;
                var (start, end) = (words[i].Index, words[i + length - 1].Index + words[i + length - 1].Length);
                found.Add((team, text[..start].TrimEnd()));
                text = text[..start] + Gap + text[end..];
                words = Word.Matches(text).ToList();
                i = Math.Min(i, words.Count - length + 1);
            }
        }
        return found;
    }

    private static List<NamedId> Take(ref string text, int shortest, int longest, Func<string, NamedId?> find)
    {
        var found = new List<NamedId>();
        for (var length = longest; length >= shortest; length--)
        {
            var words = Word.Matches(text).ToList();
            for (var i = 0; i + length <= words.Count; i++)
            {
                if (Phrase(text, words, i, length) is not { } key || find(key) is not { } hit) continue;
                if (found.All(f => f.Id != hit.Id)) found.Add(hit);
                var end = words[i + length - 1].Index + words[i + length - 1].Length;
                text = text[..words[i].Index] + Gap + text[end..];
                words = Word.Matches(text).ToList();
                i--;
            }
        }
        return found;
    }

    /// <summary>The words joined by single spaces, or null when something other than a space or hyphen separates them.</summary>
    private static string? Phrase(string text, List<Match> words, int start, int length)
    {
        for (var i = start; i < start + length - 1; i++)
        {
            var from = words[i].Index + words[i].Length;
            if (text[from..words[i + 1].Index].Any(c => c is not (' ' or '-'))) return null;
        }
        return string.Join(' ', words.Skip(start).Take(length).Select(w => w.Value));
    }

    /// <summary>
    /// Of the players sharing a name, the one with the most career points; those still playing count for more, so "Young"
    /// is today's star rather than a longer career that has ended.
    /// </summary>
    private NamedId Best(List<Player> players)
    {
        var best = players[0];
        if (players.Count > 1)
        {
            var points = _db.GetCareerPoints(players.Select(p => p.PlayerId).ToList());
            best = players.OrderByDescending(p => points.GetValueOrDefault(p.PlayerId) * (p.ToYear >= _latestYear ? 3 : 1)).ThenByDescending(p => p.ToYear).First();
        }
        return new NamedId(best.PlayerId, best.Name);
    }
}
