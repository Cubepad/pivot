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

    /// <summary>The first line of the model's answer, or null when it gave none.</summary>
    Task<string?> AskAsync(string prompt, CancellationToken ct);
}

/// <summary>
/// Uses the on-device model for wordings <see cref="StatQueryParser"/> can't read. The model never writes a query: it puts
/// the question in plainer words, and the parser reads those. So a wrong answer can only ever become an ordinary, visible
/// set of filters. Putting a question another way is also what a small model does best, and takes it a second or two.
/// </summary>
public static class StatQueryModel
{
    private static readonly HashSet<string> PlaceWords = ["host", "hosting", "hosted", "arena", "crowd", "building", "visiting", "visitors", "travelling", "traveling", "trip", "hostile"];
    private static readonly HashSet<string> ResultWords = ["defeat", "defeated", "beaten", "blowout", "blowouts", "upset", "triumph", "victorious", "clutch", "fell", "short"];
    private static readonly HashSet<string> PartWords = ["quarter", "quarters", "period", "periods", "half", "halves", "halftime", "overtime", "ot", "stanza", "frame"];
    private static readonly HashSet<string> NoneWords = ["no", "zero", "without", "never", "0", "none", "single", "scoreless", "clean", "perfect"];

    public static string Prompt(string question)
    {
        // Quotes and line breaks can't end the question early.
        var safe = Regex.Replace(question, @"[\s""]+", " ").Trim();
        if (safe.Length > StatQueryParser.MaxText) safe = safe[..StatQueryParser.MaxText];
        return $"""
            Reword questions for an NBA statistics search. Use only plain stat words: points, rebounds, assists, steals, blocks, turnovers, fouls, minutes, threes made, three point attempts, three point percentage, field goal percentage, free throws made, free throw percentage, true shooting, plus minus, performance score, triple doubles, double doubles, wins, losses.
            Keep every name, number and date exactly as written. Never add a number that is not in the question. Write one short line. If it is not about NBA stats, write: none

            Question: guys who went off for forty on the road yesterday
            Reworded: players with at least 40 points in away games yesterday
            Question: who is the best paint protector right now
            Reworded: players with the most blocks per game this season
            Question: whos been splashing from downtown lately
            Reworded: players with the most threes made in the last 2 weeks
            Question: jokic nights where he couldnt hit anything
            Reworded: jokic games with the lowest field goal percentage
            Question: sloppiest teams with the rock
            Reworded: teams with the most turnovers per game
            Question: which squads get torched every night
            Reworded: teams with the most points allowed per game
            Question: who bullied the lakers inside this year, 20 boards or better
            Reworded: players with at least 20 rebounds against the lakers this season
            Question: who had the greatest year anybody ever had
            Reworded: best seasons of all time
            Question: what is the capital of france
            Reworded: none
            Question: {safe}
            Reworded:
            """;
    }

    private static bool IsEcho(string line) => line.StartsWith("Question:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether what the model has written so far holds the whole reworded line.</summary>
    public static bool IsDone(string text) => text.Split('\n').SkipLast(1).Any(x => x.Trim().Length > 0 && !IsEcho(x.Trim()));

    /// <summary>The reworded question, or null when the model gave none.</summary>
    public static string? Sentence(string answer)
    {
        // Now and then it repeats the question first.
        var line = answer.Split('\n').Select(x => x.Trim().Trim('"', '.', ' ')).FirstOrDefault(x => x.Length > 0 && !IsEcho(x)) ?? "";
        if (line.StartsWith("Reworded:", StringComparison.OrdinalIgnoreCase)) line = line["Reworded:".Length..].Trim();
        return line.Length is 0 or > StatQueryParser.MaxText || line.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : line;
    }

    /// <summary>
    /// What the model adds to what the parser read. Anything the parser read itself stays; the model only fills the gaps,
    /// and only with what the question supports, since a small model likes to fill in every box. Null when the model had
    /// nothing usable.
    /// </summary>
    public static StatQuery? Merge(PivotDb db, string question, StatParse read, string answer, DateOnly today)
    {
        if (Sentence(answer) is not { } sentence) return null;
        var model = StatQueryParser.Parse(db, sentence, today);
        if (!model.Meaningful) return null;
        model = model with { Query = Supported(question, read, model.Query) };
        if (!read.Meaningful && !model.SortGiven && model.Query is { Conditions.Count: 0, Players.Count: 0, Team: null, Opponent: null }) return null;
        if (!read.Meaningful)
        {
            var whole = model.Query with { Part = read.Query.Part ?? model.Query.Part, Clutch = read.Query.Clutch };
            return read.PeriodGiven ? whole with { Period = read.Query.Period } : whole;
        }

        var (a, b) = (read.Query, model.Query);
        var own = a.Conditions.Where(c => !c.Implied).ToList();
        var added = b.Conditions.Where(c => !c.Implied && own.All(x => x.Stat != c.Stat)).ToList();
        // With no limit or order of its own, the question only named who or when: how to list them is the model's to say.
        var open = own.Count == 0 && !read.SortGiven;
        if (open && (model.SortGiven || added.Count > 0))
            a = a with { Sort = b.Sort, Descending = b.Descending, Show = b.Show, BySeason = b.BySeason, BySeries = b.BySeries, MinGames = a.MinGames ?? b.MinGames };
        // An answer about another stat than the one that was plainly read misread the question: none of it is used.
        if (!open && model.SortGiven && b.Sort != a.Sort) return null;
        var merged = a with
        {
            Part = a.Part ?? b.Part,
            Position = a.Position ?? b.Position,
            Round = a.Round ?? b.Round,
            Side = a.Round is null ? b.Side : a.Side,
            Stakes = a.Stakes ?? b.Stakes,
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
        // Stats the parser saw. A limit on any other is the model's own idea.
        var named = read.Query.Conditions.Where(c => !c.Implied).Select(c => c.Stat).ToHashSet();
        if (read.Meaningful && read.Query.Sort != "PTS" && StatNames.IsKnown(read.Query.Sort) && read.Query.Sort is not (StatNames.Games or StatNames.Score)) named.Add(read.Query.Sort);
        bool Fits(StatCondition c)
        {
            if (c.Implied) return false;
            if (c is { Op: StatOp.AtLeast or StatOp.Over, Value: <= 0 } && c.Stat != "PLUS_MINUS") return false; // says nothing
            if (c.Than is not null) return true;
            if (c is { Op: StatOp.Exactly, Value: 0 }) return words.Overlaps(NoneWords) || numbers.Contains(0);
            var value = Math.Abs(StatNames.IsPercent(c.Stat) ? c.Value * 100 : c.Value);
            if (c.Stat != StatNames.Doubles && named.Count > 0 && !named.Contains(c.Stat)) return false;
            return c.Stat == StatNames.Doubles || numbers.Any(n => Math.Abs(n - value) < 0.01);
        }
        return q with
        {
            Conditions = q.Conditions.Where(Fits).ToList(),
            Players = q.Players.Where(p => Mentioned(p.Name)).ToList(),
            Team = q.Team is { } t && Mentioned(t.Name) ? t : null,
            Opponent = q.Opponent is { } o && Mentioned(o.Name) ? o : null,
            Home = words.Overlaps(PlaceWords) ? q.Home : null,
            Won = words.Overlaps(ResultWords) ? q.Won : null,
            Part = words.Overlaps(PartWords) ? q.Part : null,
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
