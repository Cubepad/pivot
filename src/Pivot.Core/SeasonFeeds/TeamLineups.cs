using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.SeasonFeeds;

/// <summary>Which five-man groups a list starts with.</summary>
public enum LineupOrder { MostUsed, Best, Worst }

public sealed record LineupPlayer(int PlayerId, string Name, string LastName);

/// <summary>Five players together, those with the most minutes in the season first.</summary>
public sealed record LineupRow(IReadOnlyList<LineupPlayer> Players, Lineup Line)
{
    public string Names => string.Join(" · ", Players.Select(p => p.LastName));
}

/// <summary>The team with a player on the court and off it.</summary>
public sealed record OnOffRow(LineupPlayer Player, OnOffLine Line);

/// <summary>What a team's page shows of its lineups in one season.</summary>
/// <param name="Lineups">Every stored group, the most used first.</param>
/// <param name="OnOff">Regulars only, the one the team is best with first.</param>
public sealed record TeamLineups(IReadOnlyList<LineupRow> Lineups, IReadOnlyList<OnOffRow> OnOff)
{
    /// <summary>Groups that shared the court for less than this, by the most used group's minutes, say little about how good they are.</summary>
    private const double Share = 0.15, LeastMinutes = 10;
    /// <summary>A player with less of the team's time than this isn't listed under on/off.</summary>
    private const double Regular = 0.1;

    public bool IsEmpty => Lineups.Count == 0 && OnOff.Count == 0;

    /// <summary>Minutes a group needs to be called one of the best or worst.</summary>
    public int Least => Lineups.Count == 0 ? 0 : (int)Math.Max(LeastMinutes, Math.Round(Lineups[0].Line.Minutes * Share));

    /// <summary>The groups in the order asked for; the best and worst are only of those with <see cref="Least"/> minutes.</summary>
    public IReadOnlyList<LineupRow> In(LineupOrder order) => order switch
    {
        LineupOrder.Best => Lineups.Where(l => l.Line.Minutes >= Least).OrderByDescending(l => l.Line.Net).ThenByDescending(l => l.Line.Minutes).ToList(),
        LineupOrder.Worst => Lineups.Where(l => l.Line.Minutes >= Least).OrderBy(l => l.Line.Net).ThenByDescending(l => l.Line.Minutes).ToList(),
        _ => Lineups,
    };

    public static TeamLineups Read(PivotDb db, int teamId, string season, string seasonType)
    {
        var lineups = db.GetLineups(teamId, season, seasonType);
        var onOff = db.GetOnOff(teamId, season, seasonType);
        var minutes = onOff.ToDictionary(o => o.PlayerId, o => o.OnMinutes);
        var players = new Dictionary<int, LineupPlayer>();
        LineupPlayer Player(int id)
        {
            if (players.TryGetValue(id, out var known)) return known;
            var name = db.GetPlayer(id)?.Name ?? "Unknown player";
            return players[id] = new LineupPlayer(id, name, LastName(name));
        }
        return new TeamLineups(
            lineups.Select(l => new LineupRow(l.Players.OrderByDescending(id => minutes.GetValueOrDefault(id)).ThenBy(id => id).Select(Player).ToList(), l)).ToList(),
            onOff.Where(o => o.OnMinutes >= Regular * (o.OnMinutes + o.OffMinutes) && o.OffMinutes > 0).OrderByDescending(o => o.Swing).ThenByDescending(o => o.OnMinutes)
                .Select(o => new OnOffRow(Player(o.PlayerId), o)).ToList());
    }

    /// <summary>"Jaren Jackson Jr." → "Jackson Jr.".</summary>
    internal static string LastName(string name) => name.Split(' ', 2) is [_, var rest] ? rest : name;

    /// <summary>"+5.2", "−3.1", "0.0".</summary>
    public static string Signed(double value)
    {
        var v = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        return v == 0 ? "0.0" : (v > 0 ? "+" : "\u2212") + Math.Abs(v).ToString("0.0", CultureInfo.InvariantCulture);
    }
}
