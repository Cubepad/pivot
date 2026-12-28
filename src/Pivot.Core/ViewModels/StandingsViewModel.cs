using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

public record StandingRowVm(
    int Rank, string Team, string Abbreviation, int Wins, int Losses, double WinPct,
    double GamesBack, string Home, string Road, string Last10, string Streak,
    StandingsZone Zone = StandingsZone.None, int TeamId = 0, string Season = "",
    IReadOnlyList<bool>? Results = null, bool Favourite = false)
{
    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() =>
        $"{Rank}, {Team}{(Favourite ? ", favourite" : "")}, {WinLoss.Text(Wins, Losses)}" + (Results is null ? "" : $", last 10 {Last10}");
}

/// <summary>Postseason zone a conference rank falls in, for row shading.</summary>
public enum StandingsZone { None, Playoff, PlayIn }

/// <summary>Display formatting for the standings table.</summary>
public static class StandingsFormat
{
    /// <summary>First season with the play-in tournament (seeds 7–10).</summary>
    public const string FirstPlayInSeason = "2020-21";
    /// <summary>First season with sixteen playoff teams. Before it the places are marked by who really played.</summary>
    public const string FirstSixteenTeams = "1983-84";
    /// <summary>The only season with a Central Division beside the Eastern and the Western.</summary>
    public const string CentralSeason = "1949-50";

    /// <summary>
    /// Conference views only: seeds 1–6 playoff and 7–10 play-in from 2020-21, seeds 1–8 playoff before.
    /// The league view has no zones.
    /// </summary>
    public static StandingsZone Zone(int rank, string view, string season)
    {
        if (view == "League" || rank < 1) return StandingsZone.None;
        if (string.CompareOrdinal(season, FirstPlayInSeason) >= 0)
            return rank <= 6 ? StandingsZone.Playoff : rank <= 10 ? StandingsZone.PlayIn : StandingsZone.None;
        return rank <= 8 ? StandingsZone.Playoff : StandingsZone.None;
    }

    /// <summary>One table row for a standings entry. <paramref name="view"/> is "East", "West" or "League".</summary>
    public static StandingRowVm Row(StandingRow s, TeamSeason? team, int rank, double gamesBack, string view, string season) =>
        new(rank, team?.Name ?? $"Team {s.TeamId}", team?.Abbreviation ?? "", s.Wins, s.Losses, s.WinPct, gamesBack,
            WinLoss.Text(s.Home), WinLoss.Text(s.Road), WinLoss.Text(s.Last10), s.Streak, Zone(rank, view, season), s.TeamId, season);

    /// <summary>NBA-style win percentage: ".750", "1.000".</summary>
    public static string Pct(double v)
    {
        var s = v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        return s.StartsWith("0.") ? s[1..] : s;
    }

    /// <summary>Games behind: "—" for the leader, otherwise one decimal.</summary>
    public static string GamesBack(double v) =>
        v == 0 ? "—" : v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Standings for one season, shown as East, West or the whole league, with sortable columns.</summary>
public partial class StandingsViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;

    public IReadOnlyList<string> SeasonOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlayIn), nameof(HasCentral))]
    public partial string SelectedSeason { get; set; }

    /// <summary>"East", "West" or "League", or "Central" in the one season with three divisions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZones), nameof(HasPlayIn))]
    public partial string View { get; set; } = "East";

    /// <summary>Whether this view marks playoff places, and whether the season had a play-in.</summary>
    public bool HasZones => StandingsFormat.Zone(1, View, SelectedSeason) == StandingsZone.Playoff;
    public bool HasCentral => SelectedSeason == StandingsFormat.CentralSeason;
    public bool HasPlayIn => StandingsFormat.Zone(7, View, SelectedSeason) == StandingsZone.PlayIn;

    [ObservableProperty]
    public partial string SortColumn { get; set; } = "Rank";

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    public ObservableCollection<StandingRowVm> Rows { get; } = new();

    public StandingsViewModel(Func<PivotDb> openDb, Func<DateOnly> today, string view = "East")
    {
        (_openDb, _today) = (openDb, today);
        var now = today();
        SeasonOptions = Seasons.All(now);
        SelectedSeason = Seasons.Current(now); // loads the rows
        View = view; // again only when it isn't the East
    }

    partial void OnSelectedSeasonChanged(string value)
    {
        if (View == "Central" && !HasCentral) View = "East"; // loads
        else ResetAndLoad();
    }

    partial void OnViewChanged(string value) => ResetAndLoad();

    private void ResetAndLoad()
    {
        SortColumn = "Rank";
        SortDescending = false;
        Load();
    }

    /// <summary>Reloads after new data was synced, keeping the season, view and sort. Never throws.</summary>
    public void Refresh() => Load();

    /// <summary>Back to how the page opens: this season, that view, by rank, with the latest data. For a page kept between visits.</summary>
    public void Reset(string view)
    {
        if (Seasons.Current(_today()) is var season && SeasonOptions.Contains(season)) SelectedSeason = season;
        View = view;
        ResetAndLoad();
    }

    /// <summary>Reads the selected season from the local database. Never throws.</summary>
    public void Load()
    {
        List<StandingRowVm> rows;
        try
        {
            rows = Build();
        }
        catch
        {
            rows = new();
        }
        Apply(rows);
    }

    private List<StandingRowVm> Build()
    {
        IReadOnlyList<StandingRow> standings;
        IReadOnlyDictionary<int, IReadOnlyList<bool>> results;
        IReadOnlySet<int>? playoffs = null;
        IReadOnlyList<int> favourites;
        var names = new Dictionary<int, TeamSeason?>();
        using (var db = _openDb())
        {
            standings = db.GetFullStandings(SelectedSeason);
            favourites = FavouriteTeams.Load(db);
            if (string.CompareOrdinal(SelectedSeason, StandingsFormat.FirstSixteenTeams) < 0) playoffs = db.GetPlayoffTeams(SelectedSeason);
            results = db.GetLastResults(SelectedSeason, 10);
            foreach (var s in standings)
                names[s.TeamId] = db.GetTeamSeason(s.TeamId, SelectedSeason);
        }

        StandingRowVm Make(StandingRow s, int rank, double gb)
        {
            var row = StandingsFormat.Row(s, names[s.TeamId], rank, gb, View, SelectedSeason)
                with { Results = results.GetValueOrDefault(s.TeamId) ?? [], Favourite = favourites.Contains(s.TeamId) };
            return playoffs is null || View == "League" ? row : row with { Zone = playoffs.Contains(s.TeamId) ? StandingsZone.Playoff : StandingsZone.None };
        }

        if (View != "League")
        {
            return standings.Where(s => s.Conference == View)
                .OrderBy(s => s.ConfRank)
                .Select(s => Make(s, s.ConfRank, s.GamesBack))
                .ToList();
        }

        var ordered = standings.OrderByDescending(s => s.WinPct).ThenByDescending(s => s.Wins).ThenBy(s => s.TeamId).ToList();
        if (ordered.Count == 0) return new();
        var leader = ordered[0];
        return ordered
            .Select((s, i) => Make(s, i + 1, ((leader.Wins - s.Wins) + (s.Losses - leader.Losses)) / 2.0))
            .ToList();
    }

    private void Apply(List<StandingRowVm> rows)
    {
        Show(Sorted(rows).ToList());
        IsEmpty = Rows.Count == 0;
    }

    /// <summary>
    /// Replaces only the rows that differ. Syncing refreshes the page again and again, mostly with nothing new, and every
    /// row put in the list is drawn again from scratch.
    /// </summary>
    private void Show(List<StandingRowVm> rows)
    {
        while (Rows.Count > rows.Count) Rows.RemoveAt(Rows.Count - 1);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= Rows.Count) Rows.Add(rows[i]);
            else if (!Same(Rows[i], rows[i])) Rows[i] = rows[i];
        }
    }

    /// <summary>Equal in everything shown; the record's own equality compares the results list by reference.</summary>
    private static bool Same(StandingRowVm a, StandingRowVm b) =>
        a with { Results = null } == b with { Results = null } && (a.Results ?? []).SequenceEqual(b.Results ?? []);

    /// <summary>Sorts by a <see cref="StandingRowVm"/> property name; the same column again flips direction.</summary>
    public void SortBy(string column)
    {
        if (column == SortColumn)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortColumn = column;
            SortDescending = column is not ("Rank" or "Team" or "GamesBack" or "Losses");
        }
        Show(Sorted(Rows.ToList()).ToList());
    }

    private IEnumerable<StandingRowVm> Sorted(List<StandingRowVm> rows)
    {
        var ordered = SortDescending
            ? rows.OrderByDescending(r => Key(r, SortColumn), KeyComparer.Instance)
            : rows.OrderBy(r => Key(r, SortColumn), KeyComparer.Instance);
        // OrderBy is stable, but ties must break by Rank regardless of direction.
        return ordered.ThenBy(r => r.Rank);
    }

    private static object Key(StandingRowVm r, string column) => column switch
    {
        "Rank" => r.Rank,
        "Team" => r.Team,
        "Wins" => r.Wins,
        "Losses" => r.Losses,
        "WinPct" => r.WinPct,
        "GamesBack" => r.GamesBack,
        "Home" => RecordKey(r.Home),
        "Road" => RecordKey(r.Road),
        "Last10" => RecordKey(r.Last10),
        "Streak" => StreakKey(r.Streak),
        _ => r.Rank,
    };

    /// <summary>"31–10" → more wins first, then fewer losses. Unparseable sorts lowest.</summary>
    private static double RecordKey(string s)
    {
        var parts = s.Split('–');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var l))
            return w * 1000.0 - l;
        return double.MinValue;
    }

    /// <summary>"W 5" → 5, "L 3" → -3, so W5 &gt; W1 &gt; L1 &gt; L5. Unparseable sorts lowest.</summary>
    private static double StreakKey(string s)
    {
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && int.TryParse(parts[1], out var n))
        {
            if (parts[0] == "W") return n;
            if (parts[0] == "L") return -n;
        }
        return double.MinValue;
    }

    private sealed class KeyComparer : IComparer<object>
    {
        public static readonly KeyComparer Instance = new();

        public int Compare(object? a, object? b) => (a, b) switch
        {
            (string x, string y) => string.Compare(x, y, StringComparison.OrdinalIgnoreCase),
            (int x, int y) => x.CompareTo(y),
            (double x, double y) => x.CompareTo(y),
            _ => 0,
        };
    }
}
