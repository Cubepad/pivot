namespace Pivot.Core.Navigation;

/// <summary>The page transition a navigation uses.</summary>
public enum NavTransition { None, Entrance, DrillIn }

/// <summary>Which transition each kind of navigation gets, so every page animates the same way.</summary>
public static class NavTransitions
{
    /// <summary>Back and Forward (<paramref name="travel"/>) are suppressed; opening a detail page drills in; everything else enters.</summary>
    public static NavTransition For(string tag, bool travel)
    {
        if (travel) return NavTransition.None;
        return tag switch
        {
            "Player" or "Team" or "Game" or "TeamCompare" or "StatSearch" => NavTransition.DrillIn,
            _ => NavTransition.Entrance, // the rail pages, Settings, and anything unknown
        };
    }
}
