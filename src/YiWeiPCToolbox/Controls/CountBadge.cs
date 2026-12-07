using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Controls.Glass;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// v1.9.1 数字角标（取代以前的纯红方块）：
/// • 小巧胶囊：高 16、最小宽 16，字号 10.5 半粗，数字光学居中（中文字体的数字略偏下，向上微调 0.5px）；
/// • 1.5px 描边与背景分离（在品牌蓝色带上用白色，在侧栏里用窗口底色），深浅色都有足够对比；
/// • 颜色是柔和的珊瑚红（浅色 #E5484D / 深色 #F2555A），不是刺眼的纯红；
/// • 0 不显示，超过 99 显示「99+」；出现和数字变化时有一下轻微的弹簧缩放（系统关闭动画时不动）。
/// 数字只由调用方传入（来自上次真实检查的结果），角标本身不做任何推算。
/// </summary>
public sealed class CountBadge : Border
{
    private readonly TextBlock _text;
    private int _count = -1;
    private Spring? _spring;
    private readonly ScaleTransform _scale = new(1, 1);

    /// <param name="onBrand">放在品牌蓝色带上（白色描边）还是普通底色上（窗口底色描边）。</param>
    public CountBadge(bool onBrand)
    {
        Height = 16;
        MinWidth = 16;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1.5);
        Padding = new Thickness(4, 0, 4, 0);
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _scale;
        SetResourceReference(BackgroundProperty, "BadgeFill");
        if (onBrand) BorderBrush = Brushes.White;
        else SetResourceReference(BorderBrushProperty, "BadgeRing");
        _text = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, -1, 0, 0),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = 12,
        };
        TextOptions.SetTextFormattingMode(_text, TextFormattingMode.Display);
        Child = _text;
    }

    public int Count
    {
        get => Math.Max(0, _count);
        set => SetCount(value);
    }

    private void SetCount(int n)
    {
        n = Math.Max(0, n);
        if (n == _count) return;
        var wasVisible = _count > 0;
        _count = n;
        _text.Text = n > 99 ? "99+" : n.ToString();
        Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(this, n > 0 ? $"{n} 项待处理" : "");
        if (n <= 0 || !IsLoaded || !GlassFx.MotionOn) return;
        _spring ??= new Spring(1, v => { _scale.ScaleX = v; _scale.ScaleY = v; }, 0.45, 0.3) { Epsilon = 0.002 };
        _spring.Snap(wasVisible ? 0.82 : 0.5);
        _spring.To(1);
    }
}
