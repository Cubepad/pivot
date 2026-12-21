using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// A bookmark button that saves a game, or with a <see cref="PlayerId"/> that player's performance in it, to the Saved
/// page. Every button for the same thing follows the shared <see cref="SavedMarks"/>.
/// </summary>
public sealed partial class SaveToggle : UserControl
{
    public static readonly DependencyProperty GameIdProperty = Register(nameof(GameId), typeof(string), "");
    public static readonly DependencyProperty PlayerIdProperty = Register(nameof(PlayerId), typeof(int), 0);
    public static readonly DependencyProperty SubjectProperty = Register(nameof(Subject), typeof(string), "");
    public static readonly DependencyProperty ShowLabelProperty = Register(nameof(ShowLabel), typeof(bool), false);

    private static DependencyProperty Register(string name, Type type, object fallback) =>
        DependencyProperty.Register(name, type, typeof(SaveToggle), new PropertyMetadata(fallback, (d, _) => ((SaveToggle)d).Update()));

    private readonly SavedMarks _marks = ((App)Application.Current).Services.GetRequiredService<SavedMarks>();
    private bool _saved;

    public SaveToggle()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _marks.Changed -= OnMarksChanged; // Loaded can repeat without an Unloaded in between
            _marks.Changed += OnMarksChanged;
            Update();
        };
        Unloaded += (_, _) => _marks.Changed -= OnMarksChanged;
    }

    public string GameId { get => (string)GetValue(GameIdProperty); set => SetValue(GameIdProperty, value ?? ""); }

    /// <summary>0 for the game itself.</summary>
    public int PlayerId { get => (int)GetValue(PlayerIdProperty); set => SetValue(PlayerIdProperty, value); }

    /// <summary>What is saved, for the tooltip and screen readers: "game", "LeBron James's performance".</summary>
    public string Subject { get => (string)GetValue(SubjectProperty); set => SetValue(SubjectProperty, value ?? ""); }

    /// <summary>Writes "Save" or "Saved" beside the bookmark.</summary>
    public bool ShowLabel { get => (bool)GetValue(ShowLabelProperty); set => SetValue(ShowLabelProperty, value); }

    private void OnMarksChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        try { _saved = GameId.Length > 0 && _marks.IsSaved(GameId, PlayerId); }
        catch (Exception) { _saved = false; } // the database is unreadable: the page itself says so
        Outline.Visibility = _saved ? Visibility.Collapsed : Visibility.Visible;
        Filled.Visibility = _saved ? Visibility.Visible : Visibility.Collapsed;
        LabelText.Visibility = ShowLabel ? Visibility.Visible : Visibility.Collapsed;
        LabelText.Text = _saved ? "Saved" : "Save";
        var what = Subject.Length > 0 ? Subject : "game";
        var tip = _saved ? $"Remove {what} from Saved" : $"Save {what}";
        ToolTipService.SetToolTip(Toggle, tip);
        AutomationProperties.SetName(Toggle, tip);
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        try { _marks.Set(GameId, PlayerId, !_saved); }
        catch (Exception ex)
        {
            App.Log(ex, "Saving failed");
            ((App)Application.Current).ShowError($"Couldn't change Saved: {ex.Message}");
            return;
        }
        if (_saved) Motion.Pop(Filled);
    }
}
