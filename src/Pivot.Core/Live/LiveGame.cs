namespace Pivot.Core.Live;

/// <summary>
/// One of our games as the live scoreboard has it right now: under way, or just over and not synced yet. Shown only, never
/// stored: results and stats come from NBA.com's sync. <paramref name="Text"/> is where the game stands ("Q3 4:21",
/// "Half-time", "Final"); <paramref name="EventId"/> is ESPN's id for the game.
/// </summary>
public sealed record LiveGame(string GameId, bool IsFinal, int AwayPts, int HomePts, string Text, string EventId = "");
