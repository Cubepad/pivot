namespace Pivot.Core.Teams;

/// <summary>How a record is written everywhere in the app: "18–11", with the dash scores have too.</summary>
public static class WinLoss
{
    public static string Text(int wins, int losses) => $"{wins}–{losses}";

    /// <summary>One of NBA.com's, stored as "10-5".</summary>
    public static string Text(string stored) => stored.Replace('-', '–');
}
