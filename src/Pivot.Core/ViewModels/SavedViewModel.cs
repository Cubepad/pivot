using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;

namespace Pivot.Core.ViewModels;

public record SavedItem(long Id, string Name, string PlayersText, string Mode, DateTimeOffset CreatedAt);

/// <summary>The list of saved comparisons, newest first.</summary>
public partial class SavedViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;

    public ObservableCollection<SavedItem> Items { get; } = new();

    public SavedViewModel(Func<PivotDb> openDb) => _openDb = openDb;

    public void Load()
    {
        var items = new List<SavedItem>();
        using (var db = _openDb())
        {
            foreach (var s in db.GetSavedComparisons())
            {
                var names = s.PlayerIds.Select(id => db.GetPlayer(id)?.Name).Where(n => n != null);
                items.Add(new SavedItem(s.Id, s.Name, string.Join(", ", names), s.Mode, s.CreatedAt));
            }
        }
        Items.Clear();
        foreach (var i in items) Items.Add(i);
    }

    public void Delete(long id)
    {
        using (var db = _openDb()) db.DeleteSavedComparison(id);
        Load();
    }
}
