using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Pivot.App.Controls;
using Pivot.Core;
using Pivot.Core.Layout;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>Every preference, each saved and applied the moment it changes, and what the app keeps on this PC.</summary>
public sealed partial class SettingsPage : Page
{
    private const double TwoColumnWidth = 1000;

    private readonly Dictionary<int, ToggleButton> _teamButtons = new();
    private bool _showing; // the controls are being set from the settings, not by the user

    public SettingsViewModel ViewModel { get; }
    public AppSettings Settings => ViewModel.Settings;
    public ShellViewModel Shell => ViewModel.Shell;

    public SettingsPage()
    {
        ViewModel = ((App)Application.Current).Services.GetRequiredService<SettingsViewModel>();
        InitializeComponent();
        Fill(ThemeBox, AppSettings.Themes, t => t == "System" ? "Same as Windows" : t);
        foreach (var name in AppSettings.Colours) ColourBox.Items.Add(Swatch(name));
        Fill(StartBox, AppSettings.StartPages, p => p);
        Fill(StandingsBox, AppSettings.StandingsViews, v => v == "League" ? "Whole league" : v);
        Fill(RosterBox, AppSettings.RosterViews, v => v);
        Fill(PopupBox, PopupPlaces.All, p => p switch
        {
            PopupPlaces.Last => "Where I left it",
            "BottomCentre" => "Bottom centre",
            "BottomLeft" => "Bottom left",
            "TopRight" => "Top right",
            "TopCentre" => "Top centre",
            "TopLeft" => "Top left",
            _ => "Bottom right",
        });
        Fill(EraBox, Enum.GetValues<SeasonEra>(), e => AppSettings.Eras[(int)e]);
        Fill(SyncBox, AppSettings.SyncIntervals, m => m switch
        {
            0 => "Never",
            < 60 => $"Every {m} minutes",
            60 => "Every hour",
            _ => $"Every {m / 60} hours",
        });
        Loaded += (_, _) =>
        {
            Bindings.Initialize(); // re-hooks x:Bind after StopTracking; no-op otherwise
            Settings.PropertyChanged += Settings_Changed;
            Shell.SyncCompleted += Shell_SyncCompleted;
            ViewModel.PropertyChanged += ViewModel_Changed;
            ShowChoices();
            _ = ViewModel.Load();
        };
        Unloaded += (_, _) =>
        {
            // The settings and the shell outlive this page: don't let them keep it.
            Bindings.StopTracking();
            Settings.PropertyChanged -= Settings_Changed;
            Shell.SyncCompleted -= Shell_SyncCompleted;
            ViewModel.PropertyChanged -= ViewModel_Changed;
        };
    }

    // ---- Shown text ----

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    public bool Not(bool value) => !value;

    public bool WindowsAnimates => Motion.WindowsAnimates;

    public string AnimationsDetail => WindowsAnimates ? "Page changes, previews and other movement" : "Turned off in Windows, under Accessibility, Visual effects";

    public string VersionText
    {
        get
        {
            var v = typeof(App).Assembly.GetName().Version!;
            return $"Pivot {v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public string SyncDetail(bool isSyncing, string status, string lastUpdated) =>
        isSyncing ? (status.StartsWith("Syncing", StringComparison.Ordinal) ? status : "Syncing\u2026") : lastUpdated;

    public string LiveDetail(bool on, string now) => !on ? "Games show their score once NBA.com has the result, and there are no injuries, TV channels or new win chances"
        : now.Length > 0 ? now : "Score, quarter and clock from ESPN while games are being played, and its injuries, TV channels and win chances";

    public Visibility NeedsSetup(LocalModelState state) => state == LocalModelState.NeedsSetup ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IsReady(LocalModelState state) => state == LocalModelState.Ready ? Visibility.Visible : Visibility.Collapsed;

    public string ModelDetail(LocalModelState state, int asked, int helped) => state switch
    {
        LocalModelState.Ready => "Works out questions the built-in reader can't. It runs on this PC, so what you type stays here. "
            + (asked == 0 ? "Not needed so far." : $"Asked {Times(asked)} so far, and helped {(helped == asked ? "every time" : helped == 0 ? "none of them" : Times(helped))}."),
        LocalModelState.NeedsSetup => "Windows can set up its own AI to work out harder questions. It runs on this PC.",
        _ => "Windows' on-device AI isn't available here. Advanced search uses its built-in reader.",
    };

    private static string Times(int n) => n switch { 1 => "once", 2 => "twice", _ => $"{n:N0} times" };

    // ---- Lists ----

    private static void Fill<T>(ComboBox box, IReadOnlyList<T> values, Func<T, string> text) where T : notnull
    {
        foreach (var value in values) box.Items.Add(new ComboBoxItem { Content = text(value), Tag = value });
    }

    private void ShowChoices()
    {
        _showing = true;
        Select(ThemeBox, Settings.Theme);
        ColourBox.SelectedItem = ColourBox.Items.OfType<GridViewItem>().FirstOrDefault(i => Settings.Colour.Equals(i.Tag));
        Select(StartBox, Settings.StartPage);
        Select(StandingsBox, Settings.StandingsView);
        Select(RosterBox, Settings.RosterView);
        Select(PopupBox, Settings.PopupPlace);
        Select(EraBox, Settings.Era);
        Select(SyncBox, Settings.SyncEveryMinutes);
        _showing = false;
    }

    private static void Select(ComboBox box, object value) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => value.Equals(i.Tag));

    private void Settings_Changed(object? sender, PropertyChangedEventArgs e) => ShowChoices();

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && ThemeBox.SelectedItem is ComboBoxItem { Tag: string theme }) Settings.Theme = theme;
    }

    private void ColourBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && ColourBox.SelectedItem is GridViewItem { Tag: string colour }) Settings.Colour = colour;
    }

    /// <summary>One colour to pick. Windows' own has a screen on it, and Pivot's is the logo itself.</summary>
    private static GridViewItem Swatch(string name)
    {
        var square = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Accent.Of(name)) };
        var windows = name == AppSettings.Colours[0];
        if (windows) square.Child = new FontIcon { Glyph = "\uE770", FontSize = 14, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) };
        if (name == "Pivot")
        {
            square.Background = null; // the logo's own corners show
            square.Child = new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/TitleBarIcon.png")) { DecodePixelWidth = 28, DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Logical } };
        }
        var item = new GridViewItem { Content = square, Tag = name, Margin = new Thickness(0, 0, 4, 0), MinWidth = 0, MinHeight = 0 };
        var title = windows ? "Same as Windows" : name;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, title);
        ToolTipService.SetToolTip(item, title);
        return item;
    }

    private void StartBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && StartBox.SelectedItem is ComboBoxItem { Tag: string page }) Settings.StartPage = page;
    }

    private void StandingsBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && StandingsBox.SelectedItem is ComboBoxItem { Tag: string view }) Settings.StandingsView = view;
    }

    private void RosterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && RosterBox.SelectedItem is ComboBoxItem { Tag: string view }) Settings.RosterView = view;
    }

    private void PopupBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && PopupBox.SelectedItem is ComboBoxItem { Tag: string place }) Settings.PopupPlace = place;
    }

    private void EraBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && EraBox.SelectedItem is ComboBoxItem { Tag: SeasonEra era }) Settings.Era = era;
    }

    private void SyncBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing && SyncBox.SelectedItem is ComboBoxItem { Tag: int minutes }) Settings.SyncEveryMinutes = minutes;
    }

    // ---- Favourite teams ----

    private void ViewModel_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Teams)) ShowTeams();
    }

    /// <summary>One button per team. The buttons stay when only a favourite changed, so keyboard focus isn't lost.</summary>
    private void ShowTeams()
    {
        if (!ViewModel.Teams.Select(t => t.TeamId).SequenceEqual(_teamButtons.Keys))
        {
            _teamButtons.Clear();
            foreach (var team in ViewModel.Teams) _teamButtons.Add(team.TeamId, TeamButton(team));
            TeamsRepeater.ItemsSource = _teamButtons.Values.ToList();
        }
        foreach (var team in ViewModel.Teams) _teamButtons[team.TeamId].IsChecked = team.IsFavourite;
    }

    private ToggleButton TeamButton(FavouriteChoice team)
    {
        var button = new ToggleButton
        {
            Padding = new Thickness(8, 4, 12, 5),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    new TeamLogo { TeamId = team.TeamId, Season = team.Season, Abbreviation = team.Abbr, Size = 24 },
                    new TextBlock { Text = team.Name, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        AutomationProperties.SetName(button, team.Name);
        button.Click += (_, _) => _ = ViewModel.SetFavourite(team.TeamId, button.IsChecked == true);
        return button;
    }

    // ---- Buttons ----

    private void SyncNow_Click(object sender, RoutedEventArgs e) => _ = Shell.StartSyncAsync();

    private void Shell_SyncCompleted(object? sender, EventArgs e) => _ = ViewModel.Load();

    private void SetUpModel_Click(object sender, RoutedEventArgs e) => _ = ViewModel.SetUpModel();

    private void ClearRecents_Click(object sender, RoutedEventArgs e) => _ = ViewModel.ClearRecentSearches();

    private void ClearPictures_Click(object sender, RoutedEventArgs e)
    {
        PicturesFlyout.Hide();
        _ = ViewModel.ClearPictures();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        ResetFlyout.Hide();
        ViewModel.Reset();
    }

    private void ErrorBar_Closed(InfoBar sender, object args) => ViewModel.Error = null;

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Windows keeps a packaged app's local files under its own package folder; File Explorer needs that real path.
            // The standalone .exe isn't a package, and keeps them where they say they are.
            var folder = AppServices.DataFolder;
            try
            {
                var real = Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "Local", "Pivot");
                if (Directory.Exists(real)) folder = real;
            }
            catch (InvalidOperationException) { }
            if (!await Windows.System.Launcher.LaunchFolderPathAsync(folder)) ViewModel.Error = "Windows couldn't open " + folder;
        }
        catch (Exception ex) { ViewModel.Error = ex.Message; }
    }

    private void Columns_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= TwoColumnWidth;
        SecondColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Columns.ColumnSpacing = wide ? 32 : 0;
        Grid.SetColumn(Second, wide ? 1 : 0);
        Grid.SetRow(Second, wide ? 0 : 1);
    }
}
