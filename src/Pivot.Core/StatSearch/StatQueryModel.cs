using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pivot.Core.Data;

namespace Pivot.Core.StatSearch;

/// <summary>Whether the PC's language model can be used.</summary>
public enum LocalModelState { Unavailable, NeedsSetup, Ready }

/// <summary>A small language model running on this PC. Nothing typed leaves the computer.</summary>
public interface ILocalModel
{
    LocalModelState State { get; }

    /// <summary>Has Windows fetch the model; true when it is ready afterwards. Only called when the user asks for it.</summary>
    Task<bool> SetUpAsync(CancellationToken ct);

    /// <summary>Loads the model ahead of the first question, if it is ready. Returns at once and never throws.</summary>
    void Prepare();

    /// <summary>The model's answer as JSON matching <paramref name="schema"/>, or null when it gave none.</summary>
    Task<string?> AskAsync(string prompt, string schema, CancellationToken ct);
}

/// <summary>
/// Uses the on-device model for wordings <see cref="StatQueryParser"/> can't read. The model never writes a query: it fills
/// in a small form, the form is written out as a plain sentence the parser knows, and the parser reads that. So a wrong
/// answer can only ever become an ordinary, visible set of filters.
/// </summary>
public static class StatQueryModel
{
    // Names the model sees → words the parser reads.
    private static readonly Dictionary<string, string> Stats = new()
    {
        ["points"] = "points", ["rebounds"] = "rebounds", ["offensive_rebounds"] = "offensive rebounds", ["defensive_rebounds"] = "defensive rebounds",
        ["assists"] = "assists", ["steals"] = "steals", ["blocks"] = "blocks", ["turnovers"] = "turnovers", ["fouls"] = "fouls", ["minutes"] = "minutes",
        ["threes_made"] = "threes made", ["threes_attempted"] = "threes attempted", ["free_throws_made"] = "free throws made",
        ["free_throws_attempted"] = "free throw attempts", ["shots_made"] = "field goals made", ["shots_attempted"] = "field goal attempts",
        ["field_goal_percent"] = "field goal percentage", ["three_point_percent"] = "three point percentage", ["free_throw_percent"] = "free throw percentage",
        ["true_shooting_percent"] = "true shooting", ["effective_field_goal_percent"] = "effective field goal percentage",
        ["plus_minus"] = "plus minus", ["points_allowed"] = "points allowed", ["performance_score"] = "performance score",
    };

    private static readonly HashSet<string> PlaceWords = ["host", "hosting", "hosted", "arena", "crowd", "building", "visiting", "visitors", "travelling", "traveling", "trip", "hostile"];
    private static readonly HashSet<string> ResultWords = ["defeat", "defeated", "beaten", "blowout", "blowouts", "upset", "triumph", "victorious", "clutch", "fell", "short"];

    private static readonly Dictionary<string, string> Comparisons = new()
    {
        ["at_least"] = "at least", ["more_than"] = "more than", ["at_most"] = "at most", ["less_than"] = "less than", ["exactly"] = "exactly",
    };

    public static string Schema { get; } = BuildSchema();

    private static string BuildSchema()
    {
        static string Names(IEnumerable<string> names) => string.Join(",", names.Select(n => $"\"{n}\""));
        return """
            {"type":"object","additionalProperties":false,
            "required":["subject","list","conditions","special","period","playoffs_only","player","team","opponent","place","result","sort_by","sort_order"],
            "properties":{
            "subject":{"type":"string","enum":["players","teams"]},
            "list":{"type":"string","enum":["single_games","averages","totals","number_of_games"]},
            "conditions":{"type":"array","maxItems":5,"items":{"type":"object","additionalProperties":false,"required":["stat","comparison","value"],
            "properties":{"stat":{"type":"string","enum":[%STATS%]},"comparison":{"type":"string","enum":[%OPS%]},"value":{"type":"number"}}}},
            "special":{"type":"string","enum":["none","triple_double","double_double"]},
            "period":{"type":"string"},"playoffs_only":{"type":"boolean"},
            "player":{"type":"string"},"team":{"type":"string"},"opponent":{"type":"string"},
            "place":{"type":"string","enum":["any","home","away"]},"result":{"type":"string","enum":["any","win","loss"]},
            "sort_by":{"type":"string","enum":["none",%STATS%]},"sort_order":{"type":"string","enum":["highest_first","lowest_first"]}}}
            """.Replace("%STATS%", Names(Stats.Keys)).Replace("%OPS%", Names(Comparisons.Keys)).Replace("\r", "").Replace("\n", "");
    }

    public static string Prompt(string question, DateOnly today)
    {
        // Quotes and line breaks can't end the question early.
        var safe = Regex.Replace(question, @"[\s""]+", " ").Trim();
        if (safe.Length > StatQueryParser.MaxText) safe = safe[..StatQueryParser.MaxText];
        return $$"""
            Fill in a search form for an NBA statistics app from the question. Only include what the question says. Do not answer the question.
            Percentages are written like 70 for 70%. Use an empty string for a period, player, team or opponent that is not mentioned.
            period is one of: today, yesterday, this week, last week, this month, last month, this season, last season, all time, last N days, last N games, in MONTH YEAR, since YEAR, YYYY-YY.
            list is single_games unless the question asks for averages, totals, or who did something the most times.
            Basketball slang: dimes = assists, boards = rebounds, from deep = three pointers, dropped 40 = at least 40 points, efficient = true_shooting_percent at least 60, a clean game = 0 turnovers.
            Today is {{today.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}}.

            Question: "guys who went off for forty yesterday on the road"
            {"subject":"players","list":"single_games","conditions":[{"stat":"points","comparison":"at_least","value":40}],"special":"none","period":"yesterday","playoffs_only":false,"player":"","team":"","opponent":"","place":"away","result":"any","sort_by":"points","sort_order":"highest_first"}
            Question: "{{safe}}"
            """;
    }

    /// <summary>The form written out for the parser, or null when it isn't valid or says nothing.</summary>
    internal static string? Sentence(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var f = doc.RootElement;
            if (f.ValueKind != JsonValueKind.Object) return null;
            string Text(string name) => f.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            // Free text is a name or a period: letters, digits and a few marks, and never a second question.
            string Free(string name) => Text(name) is var s && s.Length <= 40 && s.ToLowerInvariant() is not ("none" or "any" or "n/a" or "null")
                ? Regex.Replace(s, @"[^\p{L}\p{Nd}\-'. ]", " ").Trim() : "";

            var parts = new List<string>();
            if (f.TryGetProperty("conditions", out var conditions) && conditions.ValueKind == JsonValueKind.Array)
                foreach (var c in conditions.EnumerateArray().Take(5))
                {
                    if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("stat", out var s) || !c.TryGetProperty("comparison", out var o)
                        || !c.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number) continue;
                    if (!Stats.TryGetValue(s.GetString() ?? "", out var stat) || !Comparisons.TryGetValue(o.GetString() ?? "", out var op)) continue;
                    var value = v.GetDouble();
                    if (!double.IsFinite(value) || Math.Abs(value) > 5000) continue;
                    var percent = s.GetString()!.EndsWith("_percent", StringComparison.Ordinal);
                    if (percent && value is > 0 and <= 1) value *= 100;
                    parts.Add($"{op} {value.ToString("0.##", CultureInfo.InvariantCulture)}{(percent ? "%" : "")} {stat}");
                }
            if (Text("special") is "triple_double" or "double_double") parts.Add(Text("special").Replace('_', ' '));

            var list = Text("list");
            var text = new StringBuilder(Text("subject") == "teams" ? "teams" : "players");
            if (list == "averages") text.Append(" averaging");
            else if (list == "totals") text.Append(" in total");
            else if (list == "number_of_games" && parts.Count > 0) text.Append(" with the most games");
            foreach (var part in parts) text.Append(", ").Append(part);
            if (Free("player") is { Length: > 0 } player) text.Append(", ").Append(player);
            if (Free("team") is { Length: > 0 } team) text.Append(", ").Append(team);
            if (Free("opponent") is { Length: > 0 } opponent) text.Append(", against ").Append(opponent);
            if (Text("place") is "home" or "away") text.Append(Text("place") == "home" ? ", at home" : ", on the road");
            if (Text("result") is "win" or "loss") text.Append(Text("result") == "win" ? ", in a win" : ", in a loss");
            if (Free("period") is { Length: > 0 } period) text.Append(", ").Append(period);
            if (f.TryGetProperty("playoffs_only", out var playoffs) && playoffs.ValueKind == JsonValueKind.True) text.Append(", in the playoffs");
            if (list != "number_of_games" && Stats.TryGetValue(Text("sort_by"), out var sort)) text.Append(", sorted by ").Append(sort);
            return text.ToString();
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>
    /// What the model adds to what the parser read. Anything the parser read itself stays; the model only fills the gaps,
    /// and only with what the question supports, since a small model likes to fill in every box. Null when the model had
    /// nothing usable.
    /// </summary>
    public static StatQuery? Merge(PivotDb db, string question, StatParse read, string json, DateOnly today)
    {
        if (Sentence(json) is not { } sentence) return null;
        var model = StatQueryParser.Parse(db, sentence, today);
        if (!model.Meaningful) return null;
        model = model with { Query = Supported(question, read, model.Query) };
        if (!read.Meaningful && model.Query is { Conditions.Count: 0, Players.Count: 0, Team: null, Opponent: null } && model.Query.Sort == "PTS") return null;
        if (!read.Meaningful) return read.PeriodGiven ? model.Query with { Period = read.Query.Period } : model.Query;

        var (a, b) = (read.Query, model.Query);
        var own = a.Conditions.Where(c => !c.Implied).ToList();
        var added = b.Conditions.Where(c => !c.Implied && own.All(x => x.Stat != c.Stat)).ToList();
        var merged = a with
        {
            Conditions = [.. own, .. added],
            Period = read.PeriodGiven || !model.PeriodGiven ? a.Period : b.Period,
            SeasonType = a.SeasonType ?? b.SeasonType,
            Players = a.Players.Count > 0 || a.Teams ? a.Players : b.Players,
            Team = a.Team ?? (b.Team?.Id == a.Opponent?.Id ? null : b.Team),
            Opponent = a.Opponent ?? (b.Opponent?.Id == a.Team?.Id ? null : b.Opponent),
            Home = a.Home ?? b.Home,
            Won = a.Won ?? b.Won,
        };
        return StatQueryParser.WithVolume(merged);
    }

    /// <summary>The model's query without what the question gives no reason for.</summary>
    private static StatQuery Supported(string question, StatParse read, StatQuery q)
    {
        var (numbers, words) = StatQueryParser.Mentions(question);
        // Stats the parser saw. A limit on one of them can be the model's own idea of "a monster night on the glass".
        var named = read.Query.Conditions.Where(c => !c.Implied).Select(c => c.Stat).ToHashSet();
        if (read.Meaningful && (read.Query.Sort != "PTS" || words.Overlaps(["points", "pts", "scoring", "scored", "score"]))) named.Add(read.Query.Sort);
        bool Fits(StatCondition c)
        {
            if (c.Implied) return false;
            if (c is { Op: StatOp.AtLeast or StatOp.Over, Value: <= 0 } && c.Stat != "PLUS_MINUS") return false; // says nothing
            var value = Math.Abs(StatNames.IsPercent(c.Stat) ? c.Value * 100 : c.Value);
            if (c.Stat == StatNames.Doubles || c is { Op: StatOp.Exactly, Value: 0 } || numbers.Any(n => Math.Abs(n - value) < 0.01)) return true;
            return named.Count == 0 || named.Contains(c.Stat);
        }
        return q with
        {
            Conditions = q.Conditions.Where(Fits).ToList(),
            Players = q.Players.Where(p => Mentioned(p.Name)).ToList(),
            Team = q.Team is { } t && Mentioned(t.Name) ? t : null,
            Opponent = q.Opponent is { } o && Mentioned(o.Name) ? o : null,
            Home = words.Overlaps(PlaceWords) ? q.Home : null,
            Won = words.Overlaps(ResultWords) ? q.Won : null,
        };

        // A word of the name appears, give or take a typing slip.
        bool Mentioned(string name) => Regex.Matches(PivotDb.Fold(name)!, "[a-z]{3,}")
            .Any(part => words.Any(w => w.Length > 2 && Distance(w, part.Value) <= (part.Length >= 6 ? 2 : part.Length >= 4 ? 1 : 0)));
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var next = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = row[j];
                row[j] = next;
            }
        }
        return row[b.Length];
    }
}
