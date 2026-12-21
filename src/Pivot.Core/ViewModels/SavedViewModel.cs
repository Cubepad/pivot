using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;

namespace Pivot.Core.ViewModels;

public record SavedItem(long Id, string Name, string PlayersText, string Mode, DateTimeOffset CreatedAt)
{
    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() => $"{Name}, {PlayersText}";
}

/// <summary>The list of saved comparisons, newest first.</summary>
public partial class SavedViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;

    public ObservableCollection<SavedItem> Items { get; } = new();

    public SavedViewModel(Func<PivotDb> openDb) => _openDb = openDb;

    public void Load()
    {
        IReadOnlyList<SavedItem> items;
        using (var db = _openDb()) items = ReadItems(db);
        Items.Clear();
        foreach (var i in items) Items.Add(i);
    }

    /// <summary>The saved comparisons, newest first, at most <paramref name="limit"/> of them.</summary>
    public static IReadOnlyList<SavedItem> ReadItems(PivotDb db, int limit = int.MaxValue)
    {
        var items = new List<SavedItem>();
        foreach (var s in db.GetSavedComparisons().Take(limit))
        {
            var names = s.PlayerIds.Select(id => db.GetPlayer(id)?.Name).Where(n => n != null);
            items.Add(new SavedItem(s.Id, s.Name, string.Join(", ", names), s.Mode, s.CreatedAt));
        }
        return items;
    }

    public void Delete(long id)
    {
        using (var db = _openDb()) db.DeleteSavedComparison(id);
        Load();
    }
}
