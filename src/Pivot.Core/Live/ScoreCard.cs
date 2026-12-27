using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Live;

/// <summary>One team in the score popup. <paramref name="Pts"/> is null before tip-off, <paramref name="Leader"/> its top scorer so far.</summary>
public sealed record ScoreTeam(int TeamId, string Abbr, string Name, int? Pts, bool Lost, TopPlayer? Leader)
{
    /// <summary>"24 pts · 7 reb · 8 ast", without what isn't known.</summary>
    public string LeaderLine => Leader is not { } p ? "" : string.Join(" \u00b7 ",
        new[] { $"{p.Pts} pts", p.Reb is { } reb ? $"{reb} reb" : null, p.Ast is { } ast ? $"{ast} ast" : null }.OfType<string>());
}

/// <summary>What the score popup shows of a game.</summary>
/// <param name="Status">"Q3 4:21", "Final", or "Tip-off 20:00".</param>
/// <param name="IsLive">Being played, with a score that is up to date.</param>
/// <param name="IsOver">Played to the end, or postponed: nothing more will change today.</param>
public sealed record ScoreCard(string GameId, string Season, string Status, bool IsLive, bool IsOver, ScoreTeam Away, ScoreTeam Home)
{
    /// <summary>The points each team has gained since <paramref name="before"/>, the look at the same live game before this one. None after
    /// a score that had been out of date, or as the first one is seen; below zero when it was corrected.</summary>
    public (int Away, int Home) Gained(ScoreCard? before) => before is { IsLive: true } && before.GameId == GameId
        ? (Away.Pts - before.Away.Pts ?? 0, Home.Pts - before.Home.Pts ?? 0) : default;

    /// <summary>The game as its view model has it now; null for a game that isn't known.</summary>
    public static ScoreCard? From(GameViewModel vm)
    {
        if (vm.Game is not { } g) return null;
        var live = vm.Live; // only for a game without a result
        var (away, home) = (g.AwayPts ?? live?.AwayPts, g.HomePts ?? live?.HomePts);
        var over = GameStatusText.Played(g) || live is { IsFinal: true };
        var status = vm.SubText.Split(" \u00b7 ")[^1]; // the last part of the page's line
        if (live is null && ScorePopups.IsToCome(g)) status = "Tip-off " + status;
        if (vm.LiveIsStale) status += " \u00b7 out of date";

        ScoreTeam Team(int index, int id, string abbr, string name, int? pts, int? other) =>
            new(id, abbr, name, pts, over && pts < other, vm.TopPlayers.ElementAtOrDefault(index)?.FirstOrDefault());
        return new ScoreCard(g.GameId, g.Season, status, live is { IsFinal: false } && !vm.LiveIsStale,
            over || g.Status is GameStatus.Final or GameStatus.Postponed,
            Team(0, g.AwayTeamId, g.AwayAbbr, g.AwayName, away, home), Team(1, g.HomeTeamId, g.HomeAbbr, g.HomeName, home, away));
    }
}

/// <summary>One game in the popup's menu.</summary>
public sealed record ScoreChoice(string GameId, string Teams, string Status);

/// <summary>Which games the score popup is for.</summary>
public static class ScorePopups
{
    /// <summary>The day whose games are on, or were last: it changes at about five in the morning Eastern time, after the last game.
    /// Games carry their Eastern day.</summary>
    public static DateOnly Day(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime.AddHours(-10));

    /// <summary>Whether a card offers the popup: a game that is on, or one still to come today.</summary>
    public static bool CanFollow(GameListItem g, DateTimeOffset now) => !g.Played && (g.Live != null || g.TipOff.Length > 0 && g.Date == Day(now));

    /// <inheritdoc cref="CanFollow(GameListItem, DateTimeOffset)"/>
    public static bool CanFollow(GameSummary g, LiveGame? live, DateTimeOffset now) =>
        !GameStatusText.Played(g) && (live != null || IsToCome(g) && g.Date == Day(now));

    /// <summary>On the schedule with a time, and not known to have started.</summary>
    internal static bool IsToCome(GameSummary g) =>
        !GameStatusText.Played(g) && g.StartUtc != null && g.Status is not (null or GameStatus.Live or GameStatus.Final or GameStatus.Postponed);

    /// <summary>The day's games by tip-off, with their scores so far.</summary>
    public static IReadOnlyList<ScoreChoice> Choices(PivotDb db, IReadOnlyDictionary<string, LiveGame> live, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture) =>
        Day(db, now).Select(g => Choice(g, live, zone, culture)).ToList();

    internal static IEnumerable<GameSummary> Day(PivotDb db, DateTimeOffset now) =>
        db.GetGamesOn(Day(now)).OrderBy(g => g.StartUtc ?? DateTimeOffset.MaxValue).ThenBy(g => g.GameId, StringComparer.Ordinal);

    internal static ScoreChoice Choice(GameSummary g, IReadOnlyDictionary<string, LiveGame> live, TimeZoneInfo zone, CultureInfo culture)
    {
        var played = GameStatusText.Played(g);
        var on = played ? null : live.GetValueOrDefault(g.GameId);
        var (away, home) = (g.AwayPts ?? on?.AwayPts, g.HomePts ?? on?.HomePts);
        var teams = away is null || home is null ? $"{g.AwayAbbr} \u2013 {g.HomeAbbr}" : $"{g.AwayAbbr} {away} \u2013 {g.HomeAbbr} {home}";
        return new ScoreChoice(g.GameId, teams, played ? "Final" : on?.Text ?? GameStatusText.Unplayed(g, zone, culture));
    }
}
