using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YiWeiPCToolbox.Controls;

/// <summary>空状态：大图标 + 标题 + 说明。</summary>
public sealed class EmptyState : StackPanel
{
    private readonly TextBlock _icon = new() { FontSize = 48, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _desc = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 8, 0, 0) };

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(EmptyState),
        new PropertyMetadata(YiWeiPCToolbox.Glyphs.Info, (d, e) => ((EmptyState)d)._icon.Text = e.NewValue as string ?? ""));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyState),
        new PropertyMetadata("", (d, e) => ((EmptyState)d)._title.Text = e.NewValue as string ?? ""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(EmptyState),
        new PropertyMetadata("", (d, e) => ((EmptyState)d)._desc.Text = e.NewValue as string ?? ""));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    public EmptyState()
    {
        Margin = new Thickness(0, 48, 0, 48);
        HorizontalAlignment = HorizontalAlignment.Center;
        _icon.FontFamily = new FontFamily(YiWeiPCToolbox.Glyphs.FontFamily);
        _icon.Text = YiWeiPCToolbox.Glyphs.Info;
        _icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        _desc.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Children.Add(_icon);
        Children.Add(_title);
        Children.Add(_desc);
    }
}
