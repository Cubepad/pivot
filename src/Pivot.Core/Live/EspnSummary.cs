using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Shots;

namespace Pivot.Core.Live;

/// <summary>A player's line in a game that is on. Minutes are whole ones; the ids of the game and player are left empty.</summary>
/// <param name="Position">"G", "F" or "C"; empty when unknown.</param>
/// <param name="Id">ESPN's id, which <see cref="LiveShot"/> goes by.</param>
/// <param name="OnCourt">One of the five playing right now; false for everyone once the game is over.</param>
public sealed record LivePlayer(string Name, bool Starter, string Position, PlayerGameLine Line, string Id = "", bool OnCourt = false);

/// <summary>A shot in a game that is on, by ESPN's id of the player; the one in <see cref="Shot"/> is left empty.</summary>
public sealed record LiveShot(string PlayerId, Shot Shot);

/// <summary>A play of a game that is on, by ESPN's ids of the players; those in <see cref="Play"/> are left empty.</summary>
public sealed record LivePlay(IReadOnlyList<string> PlayerIds, GamePlay Play);

/// <summary>A game as ESPN has it right now.</summary>
/// <param name="Flow">The score so far, with how far the game has got; null before the first basket.</param>
/// <param name="Chances">Null for a game from before 2017-18, and before the first plays.</param>
public sealed record LiveBox(ScoreboardGame Score, IReadOnlyList<LivePlayer> Players, GameFlow? Flow, IReadOnlyList<LiveShot> Shots, IReadOnlyList<LivePlay> Plays,
    WinChances? Chances = null);

/// <summary>ESPN's summary of one game: score, box score and plays, seconds behind play. Nothing but the game's id is sent.</summary>
public static partial class EspnSummary
{
    private const string Url = "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/summary?event=";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Null for a game that hasn't started. Throws when ESPN can't be reached, refuses, or sends no JSON.</summary>
    public static async Task<LiveBox?> GetAsync(HttpClient http, string eventId, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        using var response = await http.GetAsync(Url + Uri.EscapeDataString(eventId), limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
        return Parse(doc.RootElement);
    }

    /// <summary>Odd data is left out; nothing here throws for it.</summary>
    public static LiveBox? Parse(JsonElement root)
    {
        if (EspnScoreboard.Property(root, "header") is not { } header) return null;
        var competition = EspnScoreboard.Items(header, "competitions").FirstOrDefault();
        var plays = EspnScoreboard.Items(root, "plays").ToList();
        // A finished game's status no longer has its period: the plays do.
        var period = plays.Select(Period).DefaultIfEmpty(0).Max();
        if (EspnScoreboard.Game(competition, competition, EspnScoreboard.Text(header, "id") ?? "", period) is not { } score) return null;

        var players = new List<LivePlayer>();
        if (EspnScoreboard.Property(root, "boxscore") is { } box)
            foreach (var team in EspnScoreboard.Items(box, "players"))
                players.AddRange(Players(team, !score.IsFinal));
        return new LiveBox(score, players, Flow(plays, score, EspnScoreboard.Property(competition, "status") ?? default), plays.Select(Shot).OfType<LiveShot>().ToList(),
            plays.Select(Play).OfType<LivePlay>().ToList(), Chances(root, plays));
    }

    /// <summary>ESPN has the home team's chance after each play, by the play's id.</summary>
    private static WinChances? Chances(JsonElement root, List<JsonElement> plays)
    {
        var all = EspnScoreboard.Items(root, "winprobability").ToList();
        if (all.Count == 0) return null;
        var times = new Dictionary<string, int>();
        foreach (var p in plays)
            if (EspnScoreboard.Text(p, "id") is { } id && Period(p) is >= 1 and <= 20 and var period && EspnScoreboard.Property(p, "clock") is { } clock
                && Seconds(EspnScoreboard.Text(clock, "displayValue")) is { } left && left <= Clock.PeriodLength(period))
                times[id] = Clock.Elapsed(period, left);
        return WinChances.Of(all.Select(w => (Id: EspnScoreboard.Text(w, "playId"), Home: EspnScoreboard.Number(w, "homeWinPercentage")))
            .Where(w => w.Home is not null).Select(w => (w.Id is not null && times.TryGetValue(w.Id, out var at) ? at : (int?)null, w.Home!.Value)).ToList());
    }

    /// <summary>
    /// A field goal try; null for any other play. ESPN has the place in whole feet, from the left sideline and from the hoop: within a foot
    /// of NBA.com's. A long miss as one of the first three quarters ends is left out, since it counts for the team and not the player.
    /// </summary>
    private static LiveShot? Shot(JsonElement play)
    {
        if (EspnScoreboard.Property(play, "shootingPlay") is not { ValueKind: JsonValueKind.True }
            || EspnScoreboard.Number(play, "pointsAttempted") is not { } worth || worth is not (2 or 3) // 1 is a free throw
            || EspnScoreboard.Property(play, "coordinate") is not { } place
            || EspnScoreboard.Number(place, "x") is not { } across || EspnScoreboard.Number(place, "y") is not { } up
            || across is < 0 or > 50 || up is < -6 or > 90
            || EspnScoreboard.Property(play, "clock") is not { } clock || Seconds(EspnScoreboard.Text(clock, "displayValue")) is not { } left
            || Period(play) is not (>= 1 and <= 20 and var period)
            || EspnScoreboard.Property(play, "team") is not { } team || EspnScoreboard.TeamId(EspnScoreboard.Text(team, "id")) is not { } teamId
            || EspnScoreboard.Property(EspnScoreboard.Items(play, "participants").FirstOrDefault(), "athlete") is not { } athlete
            || EspnScoreboard.Text(athlete, "id") is not { Length: > 0 } player) return null;
        var (x, y, three) = ((int)Math.Round(10 * (across - 25)), (int)Math.Round(10 * up), worth == 3);
        var made = EspnScoreboard.Property(play, "scoringPlay") is { ValueKind: JsonValueKind.True };
        if (three && !made && period <= 3 && left <= 3 && x * x + y * y >= 360 * 360) return null;
        return new LiveShot(player, new Shot(0, teamId, (short)x, (short)y, made, three, ShotZones.At(x, y, three), (byte)period, (short)left));
    }

    /// <summary>Null for a play without a text or a time.</summary>
    private static LivePlay? Play(JsonElement play)
    {
        if (EspnScoreboard.Text(play, "text") is not { } said || string.Join(' ', said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is not { Length: > 0 } text
            || Period(play) is not (>= 1 and <= 20 and var period)
            || EspnScoreboard.Property(play, "clock") is not { } clock || Seconds(EspnScoreboard.Text(clock, "displayValue")) is not { } left
            || EspnScoreboard.Number(play, "homeScore") is not { } home || EspnScoreboard.Number(play, "awayScore") is not { } away) return null;
        var team = EspnScoreboard.Property(play, "team") is { } t && EspnScoreboard.TeamId(EspnScoreboard.Text(t, "id")) is { } id ? id : 0;
        var players = EspnScoreboard.Items(play, "participants").Select(p => EspnScoreboard.Property(p, "athlete") is { } a ? EspnScoreboard.Text(a, "id") : null).OfType<string>().ToList();
        return new LivePlay(players, new GamePlay(period, left, team, text.Replace(" Full timeout", " timeout"), EspnScoreboard.Property(play, "scoringPlay") is { ValueKind: JsonValueKind.True }, (int)home, (int)away, []));
    }

    [GeneratedRegex("[^a-z ]")]
    private static partial Regex NotInKey();

    [GeneratedRegex(" (jr|sr|ii|iii|iv|v)$")]
    private static partial Regex Suffix();

    /// <summary>A name without what the two sources write differently: accents, points, hyphens and "Jr.".</summary>
    public static string NameKey(string name) =>
        Suffix().Replace(NotInKey().Replace(PivotDb.Fold(name)!.Replace('-', ' '), "").Trim(), "").Trim();

    private static int Period(JsonElement play) =>
        EspnScoreboard.Property(play, "period") is { } p && EspnScoreboard.Number(p, "number") is { } n ? (int)n : 0;

    /// <summary>"7:42", or "42.6" in the last minute, as whole seconds.</summary>
    internal static int? Seconds(string? clock)
    {
        if (clock is null) return null;
        var at = clock.IndexOf(':');
        var minutes = 0;
        if (at >= 0 && !int.TryParse(clock.AsSpan(0, at), NumberStyles.None, CultureInfo.InvariantCulture, out minutes)) return null;
        return double.TryParse(clock.AsSpan(at + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
            ? 60 * minutes + (int)seconds : null;
    }

    private static GameFlow? Flow(List<JsonElement> plays, ScoreboardGame now, JsonElement status)
    {
        var scores = new List<(int Period, int Remaining, int Home, int Away)>();
        foreach (var p in plays)
        {
            if (Period(p) is var period && period < 1 || EspnScoreboard.Property(p, "clock") is not { } clock
                || Seconds(EspnScoreboard.Text(clock, "displayValue")) is not { } left || left > Clock.PeriodLength(period)
                || EspnScoreboard.Number(p, "homeScore") is not { } home || EspnScoreboard.Number(p, "awayScore") is not { } away) continue;
            scores.Add((period, left, (int)home, (int)away));
        }
        // The score can be a basket ahead of the plays: add it, so the chart and the quarters agree with it.
        if (!now.IsFinal && EspnScoreboard.Number(status, "period") is { } current and >= 1 && Seconds(EspnScoreboard.Text(status, "displayClock")) is { } remaining
            && remaining <= Clock.PeriodLength((int)current))
            scores.Add(((int)current, remaining, now.HomePts, now.AwayPts));
        var flow = GameFlowParsing.FromScores(scores);
        return flow is null || now.IsFinal ? flow : flow with { Until = scores.Max(s => Clock.Elapsed(s.Period, s.Remaining)) };
    }

    private static IEnumerable<LivePlayer> Players(JsonElement team, bool isOn)
    {
        if (EspnScoreboard.Property(team, "team") is not { } t || EspnScoreboard.TeamId(EspnScoreboard.Text(t, "id")) is not { } teamId) yield break;
        var table = EspnScoreboard.Items(team, "statistics").FirstOrDefault();
        var names = EspnScoreboard.Items(table, "names").Select(n => n.ValueKind == JsonValueKind.String ? n.GetString()! : "").ToList();
        // ESPN's "active" is who is on the court, and stays with the last five after the final. Anything but five means it isn't known.
        static bool Active(JsonElement a) => EspnScoreboard.Property(a, "active") is { ValueKind: JsonValueKind.True };
        var athletes = EspnScoreboard.Items(table, "athletes").ToList();
        var knows = isOn && athletes.Count(Active) == 5;
        foreach (var a in athletes)
        {
            var stats = EspnScoreboard.Items(a, "stats").Select(s => s.ValueKind == JsonValueKind.String ? s.GetString()! : "").ToList();
            if (stats.Count == 0 || EspnScoreboard.Property(a, "didNotPlay") is { ValueKind: JsonValueKind.True }
                || EspnScoreboard.Property(a, "athlete") is not { } athlete || EspnScoreboard.Text(athlete, "displayName") is not { Length: > 0 } name) continue;
            string Cell(string stat) => names.IndexOf(stat) is var i && i >= 0 && i < stats.Count ? stats[i] : "";
            int? Count(string stat) => Whole(Cell(stat));
            (int? Made, int? Tried) Shots(string stat) => Cell(stat).Split('-') is [var made, var tried] ? (Whole(made), Whole(tried)) : (null, null);
            var (fg, threes, ft) = (Shots("FG"), Shots("3PT"), Shots("FT"));
            var position = EspnScoreboard.Property(athlete, "position") is { } p ? EspnScoreboard.Text(p, "abbreviation") ?? "" : "";
            yield return new LivePlayer(name, EspnScoreboard.Property(a, "starter") is { ValueKind: JsonValueKind.True },
                position.Length > 0 ? position[^1..] : "", // "PG" is a G too
                new PlayerGameLine("", 0, teamId, Count("MIN"), Count("PTS") ?? 0, Count("REB"), Count("OREB"), Count("DREB"), Count("AST"), Count("STL"),
                    Count("BLK"), Count("TO"), Count("PF"), fg.Made ?? 0, fg.Tried, threes.Made, threes.Tried, ft.Made ?? 0, ft.Tried, Count("+/-")), EspnScoreboard.Text(athlete, "id") ?? "", knows && Active(a));
        }
    }

    private static int? Whole(string text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
}
