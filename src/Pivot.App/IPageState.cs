namespace Pivot.App;

/// <summary>
/// A page whose user choices (season, tab, sort, day) and vertical scroll offset should come back when Back or Forward returns to it.
/// Navigator saves the state just before navigating away and restores it right after Frame.Navigate returns,
/// that is after OnNavigatedTo and before Loaded. The scroll offset is applied later, once the page's content has a layout
/// (see <see cref="ScrollRestore"/>), which for asynchronously loaded pages is when their data has rendered.
/// </summary>
public interface IPageState
{
    /// <summary>The page's current choices, or null when there is nothing worth keeping.</summary>
    object? SaveState();

    /// <summary>Re-applies choices from <see cref="SaveState"/>. Values that no longer exist keep the page's default.</summary>
    void RestoreState(object state);
}
