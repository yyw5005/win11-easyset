using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// 空状态（v1.8.0 重做）：浅品牌蓝圆形图标底（64px，Fluent 线性图标 28px）+ 标题 16 + 说明 13（最宽 420，居中）。
/// 设计规范：图标 + 一句话 + 下一步该做什么；出错时同样用它，说明里写原因和解决办法。
/// </summary>
public sealed class EmptyState : StackPanel
{
    private readonly Border _iconHost = new() { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _desc = new() { FontSize = 13, LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 8, 0, 0) };

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(EmptyState),
        new PropertyMetadata(YiWeiPCToolbox.Glyphs.Info, (d, e) => ((EmptyState)d).SetIcon(e.NewValue as string ?? "")));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyState),
        new PropertyMetadata("", (d, e) => ((EmptyState)d)._title.Text = e.NewValue as string ?? ""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(EmptyState),
        new PropertyMetadata("", (d, e) =>
        {
            var s = (EmptyState)d;
            s._desc.Text = e.NewValue as string ?? "";
            s._desc.Visibility = string.IsNullOrEmpty(s._desc.Text) ? Visibility.Collapsed : Visibility.Visible;
        }));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    public EmptyState()
    {
        Margin = new Thickness(0, 48, 0, 48);
        HorizontalAlignment = HorizontalAlignment.Center;
        _iconHost.Background = new SolidColorBrush(Color.FromArgb(0x1F, 0x25, 0x63, 0xEB));
        SetIcon(YiWeiPCToolbox.Glyphs.Info);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        _desc.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Children.Add(_iconHost);
        Children.Add(_title);
        Children.Add(_desc);
    }

    private void SetIcon(string glyph)
    {
        var icon = YiWeiPCToolbox.FluentIcons.Create(glyph, 28);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        _iconHost.Child = icon;
    }

    /// <summary>在说明下面加一个「下一步」按钮（如「重新扫描」「重试」）。</summary>
    public EmptyState WithAction(UIElement action)
    {
        if (action is FrameworkElement fe)
        {
            fe.HorizontalAlignment = HorizontalAlignment.Center;
            fe.Margin = new Thickness(0, 16, 0, 0);
        }
        Children.Add(action);
        return this;
    }
}
