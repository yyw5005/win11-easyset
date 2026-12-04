using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YiWeiPCToolbox.Controls;

/// <summary>环形仪表：显示 0~100 的占用率，数值变化时平滑过渡。</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge), new PropertyMetadata(0d, OnValueChanged));

    private static readonly DependencyProperty AnimatedValueProperty = DependencyProperty.Register(
        "AnimatedValue", typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(RingGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StartColorProperty = DependencyProperty.Register(
        nameof(StartColor), typeof(Color), typeof(RingGauge), new FrameworkPropertyMetadata(Color.FromRgb(37, 99, 235), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EndColorProperty = DependencyProperty.Register(
        nameof(EndColor), typeof(Color), typeof(RingGauge), new FrameworkPropertyMetadata(Color.FromRgb(29, 78, 216), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsScoreProperty = DependencyProperty.Register(
        nameof(IsScore), typeof(bool), typeof(RingGauge), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>true = 分数（越高越好，不做「占用过高变色」）；false = 占用率（越高越要警示）。</summary>
    public bool IsScore { get => (bool)GetValue(IsScoreProperty); set => SetValue(IsScoreProperty, value); }
    /// <summary>中心文字颜色；为空时使用主题文字色（放在品牌色背景上时设为白色）。</summary>
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    /// <summary>底环颜色；为空时使用主题颜色。</summary>
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    /// <summary>中心文字；为空时显示百分比。</summary>
    public string? Label { get => (string?)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public Color StartColor { get => (Color)GetValue(StartColorProperty); set => SetValue(StartColorProperty, value); }
    public Color EndColor { get => (Color)GetValue(EndColorProperty); set => SetValue(EndColorProperty, value); }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (RingGauge)d;
        var to = Math.Clamp((double)e.NewValue, 0, 100);
        if (!SystemParameters.ClientAreaAnimation) { g.BeginAnimation(AnimatedValueProperty, null); g.SetValue(AnimatedValueProperty, to); return; }
        g.BeginAnimation(AnimatedValueProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(600))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = double.IsInfinity(availableSize.Width) ? 96 : Math.Min(availableSize.Width, double.IsInfinity(availableSize.Height) ? availableSize.Width : availableSize.Height);
        return new Size(Math.Min(s, 96), Math.Min(s, 96));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var t = Thickness;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / 2 - t / 2;

        var track = TrackBrush ?? TryFindResource("ControlStrongFillColorDisabledBrush") as Brush
                    ?? TryFindResource("SubtleFillColorSecondaryBrush") as Brush ?? Brushes.LightGray;
        dc.DrawEllipse(null, new Pen(track, t), center, r, r);

        var v = (double)GetValue(AnimatedValueProperty);
        if (v > 0.1)
        {
            var angle = Math.Min(v, 99.99) / 100 * 360;
            var start = new Point(center.X, center.Y - r);
            var rad = (angle - 90) * Math.PI / 180;
            var end = new Point(center.X + r * Math.Cos(rad), center.Y + r * Math.Sin(rad));
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true, true);
            }
            geo.Freeze();
            // 占用过高时变为橙 / 红色
            var (c1, c2) = IsScore ? (StartColor, EndColor)
                         : v >= 90 ? (Color.FromRgb(234, 88, 12), Color.FromRgb(220, 38, 38))
                         : v >= 75 ? (Color.FromRgb(245, 158, 11), Color.FromRgb(234, 88, 12))
                         : (StartColor, EndColor);
            var brush = new LinearGradientBrush(c1, c2, 45);
            dc.DrawGeometry(null, new Pen(brush, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        }

        var text = Label ?? $"{v:0}%";
        var fg = LabelBrush ?? TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            size * 0.22, fg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }
}
