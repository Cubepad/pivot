using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;

namespace Pivot.Core;

/// <summary>
/// The choices on the Settings page, kept in the settings table. Every change is saved at once and takes effect straight
/// away: the app listens to PropertyChanged. A value that can't be read falls back to its default.
/// </summary>
public sealed partial class AppSettings : ObservableObject
{
    public static readonly IReadOnlyList<string> Themes = ["System", "Light", "Dark"];
    public static readonly IReadOnlyList<string> StartPages = ["Home", "Games", "Standings", "Teams", "Players", "Compare", "Saved"];

    /// <summary>How often to sync while the app is open, in minutes; 0 is never.</summary>
    public static readonly IReadOnlyList<int> SyncIntervals = [0, 15, 30, 60, 180];

    private readonly Func<PivotDb>? _openDb;
    private readonly bool _loaded;

    /// <param name="openDb">Opens a database for one read or write. Null means nothing is kept.</param>
    public AppSettings(Func<PivotDb>? openDb = null)
    {
        _openDb = openDb;
        try
        {
            if (openDb is not null)
            {
                using var db = openDb();
                Theme = OneOf(Themes, db.GetSetting("app.theme"));
                StartPage = OneOf(StartPages, db.GetSetting("app.start_page"));
                TeamColours = db.GetSetting("app.team_colours") != "false";
                Animations = db.GetSetting("app.animations") != "false";
                GamePreviews = db.GetSetting("app.game_previews") != "false";
                OnDeviceAi = db.GetSetting("search.on_device_ai") != "false";
                PlayersRegularsOnly = db.GetSetting("players.regulars_only") == "true";
                SyncEveryMinutes = int.TryParse(db.GetSetting("sync.every_minutes"), CultureInfo.InvariantCulture, out var m) && SyncIntervals.Contains(m) ? m : 0;
            }
        }
        catch (Exception)
        {
            // Settings are a convenience; defaults apply.
        }
        _loaded = true;
    }

    /// <summary>"System" follows Windows; otherwise "Light" or "Dark".</summary>
    [ObservableProperty] public partial string Theme { get; set; } = "System";

    /// <summary>The page the app opens on, by its sidebar name.</summary>
    [ObservableProperty] public partial string StartPage { get; set; } = "Home";

    /// <summary>Whether pages and game cards are tinted with the teams' colours.</summary>
    [ObservableProperty] public partial bool TeamColours { get; set; } = true;

    /// <summary>Whether the app animates. Windows' own setting can also turn animations off, never on.</summary>
    [ObservableProperty] public partial bool Animations { get; set; } = true;

    /// <summary>Whether resting on a played game's card opens its preview.</summary>
    [ObservableProperty] public partial bool GamePreviews { get; set; } = true;

    /// <summary>Whether advanced search may use Windows' on-device model.</summary>
    [ObservableProperty] public partial bool OnDeviceAi { get; set; } = true;

    /// <summary>Whether the Players page hides players who missed more than 30% of their team's games. Set on that page.</summary>
    [ObservableProperty] public partial bool PlayersRegularsOnly { get; set; }

    [ObservableProperty] public partial int SyncEveryMinutes { get; set; }

    /// <summary>Everything here back to its default. Favourites, saves and stats are not settings and stay.</summary>
    public void Reset()
    {
        (Theme, StartPage, SyncEveryMinutes) = (Themes[0], StartPages[0], 0);
        TeamColours = Animations = GamePreviews = OnDeviceAi = true;
        PlayersRegularsOnly = false;
    }

    partial void OnThemeChanged(string value) => Save("app.theme", value);
    partial void OnStartPageChanged(string value) => Save("app.start_page", value);
    partial void OnTeamColoursChanged(bool value) => Save("app.team_colours", value ? "true" : "false");
    partial void OnAnimationsChanged(bool value) => Save("app.animations", value ? "true" : "false");
    partial void OnGamePreviewsChanged(bool value) => Save("app.game_previews", value ? "true" : "false");
    partial void OnOnDeviceAiChanged(bool value) => Save("search.on_device_ai", value ? "true" : "false");
    partial void OnPlayersRegularsOnlyChanged(bool value) => Save("players.regulars_only", value ? "true" : "false");
    partial void OnSyncEveryMinutesChanged(int value) => Save("sync.every_minutes", value.ToString(CultureInfo.InvariantCulture));

    private static string OneOf(IReadOnlyList<string> choices, string? stored) => stored is not null && choices.Contains(stored) ? stored : choices[0];

    private void Save(string key, string value)
    {
        if (!_loaded || _openDb is null) return;
        try
        {
            using var db = _openDb();
            db.SetSetting(key, value);
        }
        catch (Exception)
        {
            // The choice still applies until the app closes.
        }
    }
}
