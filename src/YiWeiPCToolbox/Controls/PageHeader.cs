using System.Windows;
using System.Windows.Controls;

namespace YiWeiPCToolbox.Controls;

/// <summary>页面标题区：渐变图标块 + 标题 + 副标题 + 右侧操作区（Content）。样式见 Themes/Styles.xaml。</summary>
public sealed class PageHeader : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(PageHeader), new PropertyMetadata("", (d, e) =>
        ((PageHeader)d).IconElement = YiWeiPCToolbox.FluentIcons.Create(e.NewValue as string ?? "", 24, "AccentTextFillColorPrimaryBrush")));

    public static readonly DependencyProperty IconElementProperty = DependencyProperty.Register(nameof(IconElement), typeof(object), typeof(PageHeader), new PropertyMetadata(null));

    /// <summary>标题图标（v1.5.1：Fluent UI System Icons，由 Glyph 自动生成）。</summary>
    public object? IconElement { get => GetValue(IconElementProperty); set => SetValue(IconElementProperty, value); }
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PageHeader), new PropertyMetadata(""));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(System.Windows.Media.Brush), typeof(PageHeader), new PropertyMetadata(null));

    /// <summary>标题图标块的背景（不同功能分类使用不同颜色）。</summary>
    public System.Windows.Media.Brush? Accent { get => (System.Windows.Media.Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
}
