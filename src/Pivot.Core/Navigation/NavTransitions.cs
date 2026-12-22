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
            "Player" or "TeamCompare" or "StatSearch" => NavTransition.DrillIn,
            "Team" or "Game" => NavTransition.None, // these fade their own background in, unscaled, and slide the content over it
            _ => NavTransition.Entrance, // the rail pages, Settings, and anything unknown
        };
    }
}
