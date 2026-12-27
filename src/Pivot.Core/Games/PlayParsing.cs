using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pivot.Core.Data;

namespace Pivot.Core.Games;

/// <summary>
/// Reads NBA.com's playbyplayv3 as plays in plain words: "MISS Collins 25' 3PT Jump Shot" becomes "Collins misses 25' 3PT jump shot".
/// The player who acted comes with an id. Others (assists, who came on) are only named in the text, without accents and with an initial
/// when teammates share a name, so they are found by how their own plays write them.
/// </summary>
public static partial class PlayParsing
{
    private const int FirstTeamId = 1610612000;

    [GeneratedRegex(@"^PT(\d+)M(\d+)(?:\.\d+)?S$")]
    private static partial Regex ClockText();

    [GeneratedRegex(@"\(([^()]+?) \d+ AST\)")]
    private static partial Regex Assist();

    [GeneratedRegex(@"^SUB: (.+) FOR (.+)$")]
    private static partial Regex Substitution();

    [GeneratedRegex(@"^Jump Ball (.+?) vs\. (.+?): Tip to (.*)$")]
    private static partial Regex JumpBall();

    [GeneratedRegex(@"Off:(\d+)")]
    private static partial Regex Offensive();

    [GeneratedRegex(@"\s*\([^()]*\)")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private sealed record Row(int Period, int Remaining, int TeamId, int PlayerId, string Name, string Type, string SubType, string Text, int? Home, int? Away, int Index);

    /// <summary>The plays in game order; null when the response isn't one we know, which says nothing about the game.</summary>
    public static IReadOnlyList<GamePlay>? FromV3(JsonElement root)
    {
        if (Rows(root) is not { } rows) return null;
        var names = new Names(rows);
        var plays = new List<GamePlay>();
        var offensive = new Dictionary<int, int>();
        int home = 0, away = 0;
        foreach (var r in rows)
        {
            if (r is { Home: { } h, Away: { } a }) (home, away) = (h, a);
            var players = new List<int>();
            if (r.PlayerId > 0) players.Add(r.PlayerId);
            var text = Words(r, names, players, offensive);
            if (text.Length == 0) continue;
            plays.Add(new GamePlay(r.Period, r.Remaining, r.TeamId, text, Scores(r.Type, r.Text), home, away, players.Distinct().ToArray()));
        }
        return plays;
    }

    /// <summary>The text counts a player's offensive rebounds: this is one when the count went up.</summary>
    private static bool IsOffensive(Row r, Dictionary<int, int> offensive)
    {
        var count = Offensive().Match(r.Text) is { Success: true } o ? int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var own = count > offensive.GetValueOrDefault(r.PlayerId);
        offensive[r.PlayerId] = count;
        return own;
    }

    private static List<Row>? Rows(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object
            || !game.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array) return null;

        return actions.EnumerateArray().Select(Read).OfType<Row>().OrderBy(r => r.Period).ThenByDescending(r => r.Remaining).ThenBy(r => r.Index).ToList();
    }

    private static bool Scores(string type, string text) =>
        type == "Made Shot" || type == "Free Throw" && !text.StartsWith("MISS", StringComparison.Ordinal);

    private static Row? Read(JsonElement a, int index)
    {
        if (a.ValueKind != JsonValueKind.Object || Number(a, "period") is not (> 0 and var period)) return null;
        var clock = ClockText().Match(Text(a, "clock"));
        if (!clock.Success) return null;
        var left = 60 * int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) + int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
        var (team, person) = (Number(a, "teamId") ?? 0, Number(a, "personId") ?? 0);
        if (person >= FirstTeamId) (team, person) = (team == 0 ? person : team, 0); // what a whole team does has the team for a person
        var (type, text) = (Text(a, "actionType"), Spaces().Replace(Text(a, "description"), " "));
        // Older games have 0-0 beside every play that isn't a basket.
        var scored = Scores(type, text);
        return new Row(period, left, team, person, Text(a, "playerName"), type, Text(a, "subType"), text,
            scored ? Number(a, "scoreHome") : null, scored ? Number(a, "scoreAway") : null, index);
    }

    /// <summary>The play in words; adds the others who took part to <paramref name="players"/>. Empty for one that says nothing.</summary>
    private static string Words(Row r, Names names, List<int> players, Dictionary<int, int> offensive)
    {
        string Other(string written, int team)
        {
            if (names.Find(written, team) is not { } id) return written;
            players.Add(id);
            return names.Of(id);
        }
        var who = r.PlayerId > 0 ? names.Of(r.PlayerId) : "";
        var kind = Lower(r.SubType);
        switch (r.Type)
        {
            case "Made Shot" or "Missed Shot" or "Free Throw" when who.Length > 0:
                var assist = Assist().Match(r.Text);
                var shot = r.Type == "Free Throw" ? kind : Lower(After(Brackets().Replace(r.Text, ""), names.Written(r.PlayerId))).Replace("layup shot", "layup").Replace("dunk shot", "dunk");
                return $"{who} {(r.Text.StartsWith("MISS", StringComparison.Ordinal) ? "misses" : "makes")} {shot}"
                    + (assist.Success ? $" ({Other(assist.Groups[1].Value, r.TeamId)} assist)" : "");
            case "Rebound" when who.Length > 0:
                return $"{who} {(IsOffensive(r, offensive) ? "offensive" : "defensive")} rebound";
            case "" when who.Length > 0 && r.Text.Contains("STEAL", StringComparison.Ordinal):
                return $"{who} steal";
            case "" when who.Length > 0 && r.Text.Contains("BLOCK", StringComparison.Ordinal):
                return $"{who} block";
            case "Turnover":
                kind = kind.Replace(" turnover", "").Replace(" - ", ", ");
                return $"{(who.Length > 0 ? who : Team(r.Text, " Turnover"))} turnover{(kind.Length > 0 ? ": " + kind : "")}";
            case "Foul" when who.Length > 0 && kind.Length > 0:
                return $"{who} {kind} foul";
            case "Substitution" when Substitution().Match(r.Text) is { Success: true } s:
                return $"{Other(s.Groups[1].Value, r.TeamId)} in for {(who.Length > 0 ? who : s.Groups[2].Value)}";
            case "Jump Ball" when JumpBall().Match(r.Text) is { Success: true } j:
                var tip = j.Groups[3].Value;
                return $"Jump ball: {(who.Length > 0 ? who : j.Groups[1].Value)} vs. {Other(j.Groups[2].Value, 0)}{(tip.Length > 0 ? $", tip to {Other(tip, 0)}" : "")}";
            case "Violation" when kind.Length > 0:
                return $"{(who.Length > 0 ? who : Team(r.Text, " Violation"))} violation: {kind}";
            case "Timeout":
                return Team(r.Text, " Timeout") + (r.SubType == "Coach Challenge" ? " coach's challenge" : " timeout");
            case "Ejection" when r.Text.Contains(" Ejection", StringComparison.Ordinal):
                return (who.Length > 0 ? who : Team(r.Text, " Ejection")) + " ejected";
            case "Heave" when r.Text.Contains(" Heave", StringComparison.Ordinal):
                return Team(r.Text, " Heave") + " miss a heave"; // counts for the team, not the player
            case "Rebound":
                return Team(r.Text, " Rebound") + " rebound";
            case "period":
                return $"{(r.SubType == "end" ? "End" : "Start")} of {Clock.PeriodLabel(r.Period)}";
            case "Instant Replay": // only says that there was one
                return "";
            default:
                return Brackets().Replace(r.Text, "").Trim();
        }
    }

    /// <summary>"Driving Layup" → "driving layup", but "3PT" stays.</summary>
    private static string Lower(string text) => text.Trim().ToLowerInvariant().Replace("3pt", "3PT");

    private static string After(string text, string name) => name.Length > 0 && text.IndexOf(name, StringComparison.Ordinal) is >= 0 and var at ? text[(at + name.Length)..]
        : text.StartsWith("MISS ", StringComparison.Ordinal) ? text[5..] : text;

    /// <summary>The team a play starts with: "TRAIL BLAZERS Timeout: …" → "Trail Blazers".</summary>
    private static string Team(string text, string end)
    {
        var at = text.IndexOf(end, StringComparison.Ordinal);
        var words = (at > 0 ? text[..at] : "Team").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => w == w.ToUpperInvariant() ? w[..1] + w[1..].ToLowerInvariant() : w));
    }

    private static string Text(JsonElement a, string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

    private static int? Number(JsonElement a, string name) => !a.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.Number ? v.TryGetInt32(out var n) ? n : null
        : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null;

    /// <summary>How the text writes each player, learned from the plays that are their own.</summary>
    private sealed class Names
    {
        private readonly Dictionary<int, string> _written = [];
        private readonly Dictionary<int, string> _shown = [];
        private readonly Dictionary<string, HashSet<(int Id, int Team)>> _ids = [];

        public Names(List<Row> rows)
        {
            foreach (var r in rows)
            {
                if (r.PlayerId <= 0 || r.TeamId == 0 || r.Name.Length == 0) continue;
                var plain = PivotDb.Unaccented(r.Name);
                var text = r.Type == "Substitution" && Substitution().Match(r.Text) is { Success: true } s ? s.Groups[2].Value
                    : r.Text.StartsWith("MISS ", StringComparison.Ordinal) ? r.Text[5..] : r.Text;
                // An initial ("Jal. Williams") is part of how they are written.
                var at = text.IndexOf(plain, StringComparison.Ordinal);
                var initial = at is > 0 and <= 6 && text[at - 1] == ' ' && text[at - 2] == '.' ? text[..at] : "";
                var shown = initial + r.Name;
                if (at < 0 || at > 0 && initial.Length == 0)
                {
                    // Written with another of their names: Yang Hansen's plays say Hansen, with Yang as his surname.
                    plain = r.Type == "Substitution" ? text : r.Type is "Rebound" or "Free Throw" ? text.Split(' ')[0] : "";
                    (initial, shown) = ("", plain);
                }
                if (plain.Length > 0 && !_written.ContainsKey(r.PlayerId))
                {
                    _written[r.PlayerId] = initial + plain;
                    _shown[r.PlayerId] = shown;
                    var key = initial + plain;
                    if (!_ids.TryGetValue(key, out var ids)) _ids[key] = ids = [];
                    ids.Add((r.PlayerId, r.TeamId));
                }
            }
            foreach (var r in rows) if (r.PlayerId > 0 && r.Name.Length > 0) _shown.TryAdd(r.PlayerId, r.Name);
        }

        public string Of(int id) => _shown.GetValueOrDefault(id, "");

        public string Written(int id) => _written.GetValueOrDefault(id, "");

        /// <summary>Null when nobody, or more than one player, is written like that.</summary>
        public int? Find(string written, int team)
        {
            var found = _ids.GetValueOrDefault(written.Trim())?.Where(p => team == 0 || p.Team == team).ToList();
            return found is [var one] ? one.Id : null;
        }
    }
}
