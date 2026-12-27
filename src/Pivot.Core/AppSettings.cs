using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Layout;

namespace Pivot.Core;

/// <summary>
/// The choices on the Settings page, kept in the settings table. Every change is saved at once and takes effect straight
/// away: the app listens to PropertyChanged. A value that can't be read falls back to its default.
/// </summary>
public sealed partial class AppSettings : ObservableObject
{
    public static readonly IReadOnlyList<string> Themes = ["System", "Light", "Dark"];
    /// <summary>The app's colour: Windows' own, or one of the app's (their shades are in the app's Accent). "Pivot" is the logo's.</summary>
    public static readonly IReadOnlyList<string> Colours = ["Windows", "Pivot", "Blue", "Pink", "Teal", "Green", "Graphite"];
    public static readonly IReadOnlyList<string> StartPages = ["Home", "Games", "Standings", "Playoffs", "Teams", "Players", "Compare", "Saved"];

    /// <summary>The standings' views, in <see cref="ViewModels.StandingsViewModel.View"/>'s words.</summary>
    public static readonly IReadOnlyList<string> StandingsViews = ["East", "West", "League"];

    /// <summary>How a team's roster can be shown.</summary>
    public static readonly IReadOnlyList<string> RosterViews = ["Cards", "List"];

    /// <summary>What <see cref="Era"/> can be, in words, in the enum's order.</summary>
    public static readonly IReadOnlyList<string> Eras = ["All seasons", "Complete box scores (1983-84 on)", "Play-by-play era (1996-97 on)"];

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
                Colour = OneOf(Colours, db.GetSetting("app.colour"));
                StartPage = OneOf(StartPages, db.GetSetting("app.start_page"));
                TeamColours = db.GetSetting("app.team_colours") != "false";
                Animations = db.GetSetting("app.animations") != "false";
                GamePreviews = db.GetSetting("app.game_previews") != "false";
                OnDeviceAi = db.GetSetting("search.on_device_ai") != "false";
                AiAsked = Tally(db.GetSetting("search.ai_asked"));
                AiHelped = Math.Min(Tally(db.GetSetting("search.ai_helped")), AiAsked);
                LiveScores = db.GetSetting("live.scores") != "false";
                FetchResults = db.GetSetting("live.fetch_results") != "false";
                PopupPlace = OneOf(PopupPlaces.All, db.GetSetting("live.popup_place"));
                CloseGames = db.GetSetting("live.close_games") != "false";
                NextGame = db.GetSetting("live.next_game") != "false";
                PopupLeftAt = PopupSpot.Parse(db.GetSetting("live.popup_left_at"));
                FullBoxScores = db.GetSetting("app.full_box_scores") == "true";
                StandingsView = OneOf(StandingsViews, db.GetSetting("app.standings_view"));
                RosterView = OneOf(RosterViews, db.GetSetting("app.roster_view"));
                Era = Enum.TryParse<SeasonEra>(db.GetSetting("search.era"), out var era) && Enum.IsDefined(era) ? era : SeasonEra.All;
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

    /// <summary>The colour of buttons, links and windows, one of <see cref="Colours"/>. Team colours are apart from it.</summary>
    [ObservableProperty] public partial string Colour { get; set; } = "Windows";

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

    /// <summary>How many advanced searches the model was asked about, and how many of them it changed for the better. Only the
    /// counts are kept, never the questions. Not a choice, so <see cref="Reset"/> leaves them.</summary>
    [ObservableProperty] public partial int AiAsked { get; private set; }
    [ObservableProperty] public partial int AiHelped { get; private set; }

    /// <summary>Counts one question the model answered.</summary>
    public void CountAi(bool helped)
    {
        AiAsked++;
        if (helped) AiHelped++;
    }

    /// <summary>Whether games being played show their score, quarter and clock.</summary>
    [ObservableProperty] public partial bool LiveScores { get; set; } = true;

    /// <summary>Whether a sync starts when a live game ends.</summary>
    [ObservableProperty] public partial bool FetchResults { get; set; } = true;

    /// <summary>Where the score popup opens, one of <see cref="PopupPlaces.All"/>.</summary>
    [ObservableProperty] public partial string PopupPlace { get; set; } = PopupPlaces.Last;

    /// <summary>Where the score popup was last dragged to; null until then. Remembered whatever <see cref="PopupPlace"/> is.</summary>
    [ObservableProperty] public partial PopupSpot? PopupLeftAt { get; set; }

    /// <summary>Whether the score popup mentions another game that is close near its end.</summary>
    [ObservableProperty] public partial bool CloseGames { get; set; } = true;

    /// <summary>Whether the score popup offers another game once its own is over.</summary>
    [ObservableProperty] public partial bool NextGame { get; set; } = true;

    /// <summary>Whether box scores open with every column, as if More stats had been clicked.</summary>
    [ObservableProperty] public partial bool FullBoxScores { get; set; }

    /// <summary>The view the Standings page opens on.</summary>
    [ObservableProperty] public partial string StandingsView { get; set; } = "East";

    /// <summary>The view a team's Roster tab opens in.</summary>
    [ObservableProperty] public partial string RosterView { get; set; } = "Cards";

    /// <summary>Whether the Players page hides players who missed more than 30% of their team's games. Set on that page.</summary>
    [ObservableProperty] public partial bool PlayersRegularsOnly { get; set; }

    [ObservableProperty] public partial int SyncEveryMinutes { get; set; }

    /// <summary>How far back searches and all-time records look when a question doesn't say.</summary>
    [ObservableProperty] public partial SeasonEra Era { get; set; }

    /// <summary>Everything here back to its default. Favourites, saves and stats are not settings and stay.</summary>
    public void Reset()
    {
        (Theme, Colour, StartPage, StandingsView, RosterView, SyncEveryMinutes) = (Themes[0], Colours[0], StartPages[0], StandingsViews[0], RosterViews[0], 0);
        TeamColours = Animations = GamePreviews = OnDeviceAi = LiveScores = FetchResults = CloseGames = NextGame = true;
        PlayersRegularsOnly = FullBoxScores = false;
        Era = SeasonEra.All;
        PopupLeftAt = null; // first: the place may move an open popup there
        PopupPlace = PopupPlaces.Last;
    }

    partial void OnThemeChanged(string value) => Save("app.theme", value);
    partial void OnColourChanged(string value) => Save("app.colour", value);
    partial void OnStartPageChanged(string value) => Save("app.start_page", value);
    partial void OnTeamColoursChanged(bool value) => Save("app.team_colours", value ? "true" : "false");
    partial void OnAnimationsChanged(bool value) => Save("app.animations", value ? "true" : "false");
    partial void OnGamePreviewsChanged(bool value) => Save("app.game_previews", value ? "true" : "false");
    partial void OnOnDeviceAiChanged(bool value) => Save("search.on_device_ai", value ? "true" : "false");
    partial void OnAiAskedChanged(int value) => Save("search.ai_asked", value.ToString(CultureInfo.InvariantCulture));
    partial void OnAiHelpedChanged(int value) => Save("search.ai_helped", value.ToString(CultureInfo.InvariantCulture));
    partial void OnLiveScoresChanged(bool value) => Save("live.scores", value ? "true" : "false");
    partial void OnFetchResultsChanged(bool value) => Save("live.fetch_results", value ? "true" : "false");
    partial void OnPopupPlaceChanged(string value) => Save("live.popup_place", value);
    partial void OnPopupLeftAtChanged(PopupSpot? value) => Save("live.popup_left_at", value?.Text ?? "");
    partial void OnCloseGamesChanged(bool value) => Save("live.close_games", value ? "true" : "false");
    partial void OnNextGameChanged(bool value) => Save("live.next_game", value ? "true" : "false");
    partial void OnFullBoxScoresChanged(bool value) => Save("app.full_box_scores", value ? "true" : "false");
    partial void OnStandingsViewChanged(string value) => Save("app.standings_view", value);
    partial void OnRosterViewChanged(string value) => Save("app.roster_view", value);
    partial void OnPlayersRegularsOnlyChanged(bool value) => Save("players.regulars_only", value ? "true" : "false");
    partial void OnEraChanged(SeasonEra value) => Save("search.era", value.ToString());
    partial void OnSyncEveryMinutesChanged(int value) => Save("sync.every_minutes", value.ToString(CultureInfo.InvariantCulture));

    private static int Tally(string? stored) => int.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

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
