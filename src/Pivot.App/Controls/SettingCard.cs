using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pivot.App.Controls;

/// <summary>
/// One row of the Settings page, like Windows' own: an icon, a title and a line of explanation on the left, and the
/// control that changes it (the content) on the right. The style is in Themes/Generic.xaml.
/// </summary>
public sealed partial class SettingCard : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SettingCard), new PropertyMetadata(""));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SettingCard), new PropertyMetadata("", (d, _) => ((SettingCard)d).NameContent()));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingCard), new PropertyMetadata(""));

    public SettingCard()
    {
        DefaultStyleKey = typeof(SettingCard);
        IsTabStop = false;
    }

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameContent();
    }

    /// <summary>The title stands apart from the switch or list, so a screen reader needs it as that control's name.</summary>
    private void NameContent()
    {
        if (Content is ToggleSwitch or ComboBox && Title.Length > 0) AutomationProperties.SetName((UIElement)Content, Title);
    }
}
