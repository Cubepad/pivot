using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Teams;

namespace Pivot.Core.Search;

public abstract record SearchResult;

/// <summary>A franchise under the name that matched: the current name, or a historical one with the last season that used it.</summary>
public sealed record TeamResult(int TeamId, string Season, string Name, string Abbreviation) : SearchResult;

/// <summary>A game with the teams' ids and its season, so the shell can draw both logos.</summary>
public sealed record GameResult(string GameId, DateOnly Date, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status,
    int AwayTeamId = 0, int HomeTeamId = 0, string Season = "") : SearchResult;

/// <summary>A day that has games, for the Games page.</summary>
public sealed record DayResult(DateOnly Date, int GameCount) : SearchResult;

public sealed record PlayerResult(Player Player) : SearchResult;

public sealed record SearchGroup(string Title, IReadOnlyList<SearchResult> Items);

/// <summary>
/// Global search over teams (by abbreviation, name, nickname or city), games (two teams' last meetings, or a day) and players.
/// Never throws on odd text; database errors are the caller's to handle.
/// </summary>
public static class SearchService
{
    private const int MaxTeams = 3, MaxGames = 5, MaxPlayers = 6, MaxText = 100;

    // City short forms that are neither an abbreviation nor a whole-word prefix of the city.
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["la"] = "los angeles", ["ny"] = "new york", ["gs"] = "golden state", ["sa"] = "san antonio",
        ["no"] = "new orleans", ["nola"] = "new orleans", ["okc"] = "oklahoma city",
    };

    private static readonly Regex Separators = new(@"\s*(?:@|-|\bvs\.?(?=\s|$)|\bv(?=\s|$)|\bat\b)\s*",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Numeric = new(@"^([0-9]{1,2})/([0-9]{1,2})(?:/([0-9]{4}))?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex DayMonth = new(@"^([0-9]{1,2})\s+([a-z]{3,9})\.?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex MonthDay = new(@"^([a-z]{3,9})\.?\s+([0-9]{1,2})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static IReadOnlyList<SearchGroup> Search(PivotDb db, string text, DateOnly today, SeasonEra era = SeasonEra.All)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length > MaxText) trimmed = trimmed[..MaxText].Trim();
        if (trimmed.Length < 2) return Array.Empty<SearchGroup>();

        var folded = Fold(trimmed);
        var franchises = Franchises(db.GetTeamNames());
        var groups = new List<SearchGroup>();

        var teams = MatchTeams(franchises, folded).Take(MaxTeams).Select(m => (SearchResult)m.Result).ToList();
        if (teams.Count > 0) groups.Add(new SearchGroup("Teams", teams));

        var games = new List<SearchResult>();
        if (ParseDate(folded, today) is { } date && db.GetGamesOn(date).Count is > 0 and var count)
            games.Add(new DayResult(date, count));
        games.AddRange(Meetings(db, franchises, folded, today));
        if (games.Count > 0) groups.Add(new SearchGroup("Games", games.Take(MaxGames).ToList()));

        var players = db.SearchPlayers(trimmed, MaxPlayers, era);
        if (players.Count > 0) groups.Add(new SearchGroup("Players", players.Select(p => (SearchResult)new PlayerResult(p)).ToList()));
        return groups;
    }

    // ---- Teams ----

    private sealed record Franchise(int TeamId, IReadOnlyList<TeamSeason> Rows); // Rows oldest first

    private sealed record Match(TeamResult Result, int Rank);

    private static List<Franchise> Franchises(IReadOnlyList<TeamSeason> rows) =>
        rows.GroupBy(r => r.TeamId).Select(g => new Franchise(g.Key, g.OrderBy(r => r.Season, StringComparer.Ordinal).ToList())).ToList();

    /// <summary>One result per franchise, best first: abbreviation, then the current name, then a historical name.</summary>
    private static List<Match> MatchTeams(List<Franchise> franchises, string q)
    {
        var queries = new List<string> { q };
        foreach (var (key, city) in Aliases)
        {
            if (q == key) queries.Add(city);
            else if (q.StartsWith(key + " ", StringComparison.Ordinal)) queries.Add(city + q[key.Length..]);
        }

        var matches = new List<Match>();
        foreach (var f in franchises)
        {
            var current = f.Rows[^1];
            for (var i = f.Rows.Count - 1; i >= 0; i--) // the latest season that matches under whichever name it had
            {
                var row = f.Rows[i];
                var display = TeamNames.Display(row);
                var abbr = string.Equals(Fold(row.Abbreviation), q, StringComparison.Ordinal);
                var kind = NameMatchKind(Fold(display), queries);
                if (!abbr && kind < 0) continue;
                var rank = ReferenceEquals(row, current) || SameName(row, current)
                    ? (abbr ? 0 : 10 + kind)
                    : 20 + (abbr ? 0 : kind);
                matches.Add(new Match(new TeamResult(row.TeamId, row.Season, display, row.Abbreviation), rank));
                break;
            }
        }
        return matches.OrderBy(m => m.Rank).ThenBy(m => m.Result.Name, StringComparer.Ordinal).ToList();
    }

    private static bool SameName(TeamSeason a, TeamSeason b) => TeamNames.Display(a) == TeamNames.Display(b) && a.Abbreviation == b.Abbreviation;

    /// <summary>0 when the name starts with a query, 1 when a later word does (nickname or city), -1 for no match.</summary>
    private static int NameMatchKind(string name, List<string> queries)
    {
        var best = -1;
        foreach (var q in queries)
        {
            if (name.StartsWith(q, StringComparison.Ordinal)) return 0;
            for (var i = 1; i < name.Length; i++)
                if (name[i - 1] == ' ' && name[i] != ' ' && string.CompareOrdinal(name, i, q, 0, q.Length) == 0) best = 1;
        }
        return best;
    }

    // ---- Games between two teams ----

    private static IEnumerable<GameResult> Meetings(PivotDb db, List<Franchise> franchises, string folded, DateOnly today)
    {
        // A whole phrase that names one team ("los angeles lakers") is not two teams.
        if (MatchTeams(franchises, folded).Count == 1) return Array.Empty<GameResult>();
        foreach (var (left, right) in Splits(folded))
        {
            var a = Resolve(franchises, left);
            var b = Resolve(franchises, right);
            if (a.Count == 0 || b.Count == 0) continue;
            // An ambiguous side ("LA") lists the meetings of each pairing, merged.
            var games = a.SelectMany(x => b.Where(y => y != x).SelectMany(y => db.GetGamesBetween(x, y, 60)))
                .GroupBy(g => g.GameId).Select(g => g.First())
                // Games still to come would push the real meetings out of the five.
                .Where(g => g.Date <= today)
                .OrderByDescending(g => g.Date).ThenByDescending(g => g.GameId, StringComparer.Ordinal)
                .Take(MaxGames)
                .Select(g => new GameResult(g.GameId, g.Date, g.AwayAbbr, g.AwayPts, g.HomeAbbr, g.HomePts,
                    GameStatusText.Played(g) ? "Final" : GameStatusText.Unplayed(g, TimeZoneInfo.Local, CultureInfo.CurrentCulture),
                    g.AwayTeamId, g.HomeTeamId, g.Season))
                .ToList();
            if (games.Count > 0) return games;
        }
        return Array.Empty<GameResult>();
    }

    /// <summary>The ways to cut the text into two team names: at an explicit separator, else at every space.</summary>
    private static IEnumerable<(string, string)> Splits(string folded)
    {
        var parts = Separators.Split(folded).Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        if (parts.Length == 2) yield return (parts[0], parts[1]);
        if (parts.Length != 1) yield break;
        var words = parts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 2 or > 8) yield break;
        for (var k = 1; k < words.Length; k++) yield return (string.Join(' ', words[..k]), string.Join(' ', words[k..]));
    }

    /// <summary>The franchise a phrase names; the best group when it holds at most two (like "LA"); none when it is vaguer.</summary>
    private static List<int> Resolve(List<Franchise> franchises, string phrase)
    {
        var matches = MatchTeams(franchises, phrase);
        if (matches.Count == 0) return [];
        var tier = matches[0].Rank / 10;
        var top = matches.TakeWhile(m => m.Rank / 10 == tier).ToList();
        if (top.Count > 2) return [];
        // Two franchises only for an alias or abbreviation ("LA", "NY"); a prefix of a longer name ("los") is too vague.
        if (top.Count == 2 && tier != 0 && !IsAlias(phrase)) return [];
        return top.Select(m => m.Result.TeamId).ToList();
    }

    private static bool IsAlias(string q) =>
        Aliases.Keys.Any(key => q == key || q.StartsWith(key + " ", StringComparison.Ordinal));

    // ---- Dates ----

    private static DateOnly? ParseDate(string q, DateOnly today)
    {
        switch (q)
        {
            case "today": return today;
            case "yesterday": return today.AddDays(-1);
            case "tomorrow": return today.AddDays(1);
        }
        if (q.Length == 10 && DateOnly.TryParseExact(q, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;

        if (Numeric.Match(q) is { Success: true } n)
        {
            var month = int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(n.Groups[2].Value, CultureInfo.InvariantCulture);
            return n.Groups[3].Success
                ? Make(int.Parse(n.Groups[3].Value, CultureInfo.InvariantCulture), month, day)
                : MostRecent(month, day, today);
        }
        if (DayMonth.Match(q) is { Success: true } dm && MonthNumber(dm.Groups[2].Value) is { } m1)
            return MostRecent(m1, int.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture), today);
        if (MonthDay.Match(q) is { Success: true } md && MonthNumber(md.Groups[1].Value) is { } m2)
            return MostRecent(m2, int.Parse(md.Groups[2].Value, CultureInfo.InvariantCulture), today);
        return null;
    }

    private static DateOnly? Make(int year, int month, int day) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateOnly(year, month, day)
            : null;

    /// <summary>The latest year in which the day falls no later than a week from today (so a leap day still finds its year).</summary>
    private static DateOnly? MostRecent(int month, int day, DateOnly today)
    {
        var limit = today.AddDays(7);
        for (var year = limit.Year; year >= limit.Year - 8; year--)
            if (Make(year, month, day) is { } d && d <= limit) return d;
        return null;
    }

    private static int? MonthNumber(string word)
    {
        var names = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames;
        for (var i = 0; i < 12; i++)
            if (names[i].StartsWith(word, StringComparison.OrdinalIgnoreCase) || (word == "sept" && i == 8)) return i + 1;
        return null;
    }

    /// <summary>Lower case without accents.</summary>
    private static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Trim();
    }
}
