using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Images;
using Pivot.Core.Search;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>A team that can be picked as a favourite on the Settings page.</summary>
public sealed record FavouriteChoice(int TeamId, string Name, string Abbr, string Season, bool IsFavourite);

/// <summary>What the Settings page shows beyond the choices in <see cref="AppSettings"/>: what is stored, and the on-device model.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;
    private readonly ImageCache _images;
    private readonly ILocalModel _model;
    private readonly Func<DateOnly> _today;
    private readonly string _databasePath;
    private readonly Action<Action> _dispatch;

    public SettingsViewModel(AppSettings settings, ShellViewModel shell, Func<PivotDb> openDb, ImageCache images, ILocalModel model,
        Func<DateOnly> today, string databasePath, Action<Action>? dispatch = null)
    {
        (Settings, Shell, _openDb, _images, _model, _today, _databasePath) = (settings, shell, openDb, images, model, today, databasePath);
        _dispatch = dispatch ?? (a => a());
    }

    public AppSettings Settings { get; }

    /// <summary>Sync on startup and the sync status live with the shell.</summary>
    public ShellViewModel Shell { get; }

    [ObservableProperty] public partial string StatsText { get; set; } = "";
    [ObservableProperty] public partial string PicturesText { get; set; } = "";
    [ObservableProperty] public partial bool HasPictures { get; set; }
    [ObservableProperty] public partial bool HasRecentSearches { get; set; }
    [ObservableProperty] public partial LocalModelState ModelState { get; set; } = LocalModelState.Unavailable;
    [ObservableProperty] public partial bool SettingUpModel { get; set; }
    [ObservableProperty] public partial IReadOnlyList<FavouriteChoice> Teams { get; set; } = [];
    [ObservableProperty] public partial string? Error { get; set; }

    /// <summary>"Toronto Raptors, Oklahoma City Thunder", in the order they were added.</summary>
    [ObservableProperty] public partial string FavouritesText { get; set; } = "";

    /// <summary>Reads everything off the UI thread. A part that fails keeps its last text.</summary>
    public Task Load() => Task.Run(() =>
    {
        var state = LocalModelState.Unavailable;
        try { state = _model.State; } catch (Exception) { /* a Windows version without it */ }
        _dispatch(() => ModelState = state);
        ReadPictures();
        try { ReadDatabase(); }
        catch (Exception ex) { _dispatch(() => Error = ex.Message); }
    });

    private void ReadDatabase()
    {
        using var db = _openDb();
        var (games, first, last) = db.PlayedGamesSummary();
        var bytes = Length(_databasePath) + Length(_databasePath + "-wal");
        var stats = games == 0 ? "No games yet" : $"{games.ToString("N0", CultureInfo.CurrentCulture)} games, {first} to {last}";
        var recents = RecentSearches.Load(db).Count > 0;
        var (season, groups) = TeamsViewModel.Build(db, _today());
        var order = FavouriteTeams.Load(db).ToList();
        var teams = groups.SelectMany(g => g.Teams).OrderBy(t => t.Name, StringComparer.CurrentCulture)
            .Select(t => new FavouriteChoice(t.TeamId, t.Name, t.Abbr, season, t.IsFavourite)).ToList();
        var favourites = string.Join(", ", teams.Where(t => t.IsFavourite).OrderBy(t => order.IndexOf(t.TeamId)).Select(t => t.Name));
        _dispatch(() =>
        {
            StatsText = $"{stats} \u00b7 {Size(bytes)}";
            HasRecentSearches = recents;
            FavouritesText = favourites.Length > 0 ? favourites : "None yet";
            if (!Teams.SequenceEqual(teams)) Teams = teams;
        });
    }

    private void ReadPictures()
    {
        var (count, bytes) = _images.Usage();
        _dispatch(() =>
        {
            HasPictures = count > 0;
            PicturesText = count == 0 ? "None stored" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} picture{(count == 1 ? "" : "s")} \u00b7 {Size(bytes)}";
        });
    }

    public Task SetFavourite(int teamId, bool favourite) => Change(db => FavouriteTeams.Set(db, teamId, favourite));

    public Task ClearRecentSearches() => Change(RecentSearches.Clear);

    private Task Change(Action<PivotDb> change) => Task.Run(() =>
    {
        try
        {
            using (var db = _openDb()) change(db);
            ReadDatabase();
        }
        catch (Exception ex) { _dispatch(() => Error = ex.Message); }
    });

    /// <summary>Deletes the stored logos and photos; each is downloaded again the next time it is needed.</summary>
    public Task ClearPictures() => Task.Run(async () =>
    {
        try { await _images.ClearAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) { _dispatch(() => Error = ex.Message); }
        ReadPictures();
    });

    public async Task SetUpModel()
    {
        if (SettingUpModel) return;
        SettingUpModel = true;
        try
        {
            if (!await _model.SetUpAsync(CancellationToken.None)) Error = "Windows couldn't set up its on-device AI.";
            ModelState = _model.State;
        }
        catch (Exception ex) { Error = ex.Message; }
        finally { SettingUpModel = false; }
    }

    public void Reset()
    {
        Settings.Reset();
        Shell.SyncOnStartup = true;
    }

    private static long Length(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f ? f.Length : 0; }
        catch (Exception) { return 0; }
    }

    /// <summary>"4.3 MB", "812 KB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB",
        >= 10L << 20 => (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.CurrentCulture) + " MB",
        > 0 => Math.Max(1, bytes / 1024).ToString(CultureInfo.CurrentCulture) + " KB",
        _ => "0 KB",
    };
}
