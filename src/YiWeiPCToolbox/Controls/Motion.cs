using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// v1.5 动效工具。所有动画都先检查 Windows「设置 → 辅助功能 → 视觉效果 → 动画效果」：
/// 关闭时直接显示最终状态，不播放任何位移、旋转、闪烁。动画全部走 WPF 渲染线程（Storyboard / DoubleAnimation），
/// 跟随显示器刷新率（通常 60fps），不在 UI 线程上逐帧计算。
/// </summary>
public static class Motion
{
    /// <summary>
    /// v1.11.0：透明度过渡到 to，结束后不保留动画时钟（FillBehavior.Stop + 先写入最终值）。
    /// 用于模板里的元素（开关轨道、悬停光斑）：保留着的「只有 To」动画在模板被替换（深浅色 / 界面效果切换后回到缓存页面）时，
    /// WPF 会拿空的基准值去算动画并抛 ArgumentNullException(defaultDestinationValue)——冒烟测试第一轮抓到的就是这个。
    /// </summary>
    public static void FadeTo(UIElement e, double to, int ms, Action? done = null)
    {
        var from = e.Opacity;
        e.BeginAnimation(UIElement.OpacityProperty, null);
        e.Opacity = to;
        if (ms <= 0 || Math.Abs(from - to) < 0.001) { done?.Invoke(); return; }
        var a = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        if (done != null) a.Completed += (_, _) => done();
        e.BeginAnimation(UIElement.OpacityProperty, a);
    }

    public static bool Enabled
    {
        get
        {
            try { return SystemParameters.ClientAreaAnimation; }
            catch { return true; }
        }
    }

    public static readonly Color Brand = Color.FromRgb(0x25, 0x63, 0xEB);
    public static readonly Color BrandLight = Color.FromRgb(0x60, 0xA5, 0xFA);
    public static readonly Color BrandDeep = Color.FromRgb(0x1D, 0x4E, 0xD8);

    public static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>无限循环旋转（扫描光束、雷达）。</summary>
    public static RotateTransform Spin(UIElement e, double seconds, Point origin)
    {
        var rt = new RotateTransform();
        e.RenderTransformOrigin = origin;
        e.RenderTransform = rt;
        if (Enabled)
            rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
        return rt;
    }

    public static void StopSpin(RotateTransform rt) => rt.BeginAnimation(RotateTransform.AngleProperty, null);

    /// <summary>呼吸：缓慢放大缩小 + 透明度变化。</summary>
    public static void Breathe(UIElement e, double from = 0.97, double to = 1.03, double seconds = 2.6)
    {
        if (!Enabled) return;
        var st = new ScaleTransform(1, 1);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = st;
        var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>弹出：从 0.6 倍放大到 1 倍并淡入（逐项打勾用）。</summary>
    public static void Pop(UIElement e, int delayMs = 0)
    {
        if (!Enabled) { e.Opacity = 1; return; }
        var st = new ScaleTransform(0.6, 0.6);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = st;
        e.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = begin, EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = begin, EasingFunction = ease });
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { BeginTime = begin });
    }

    /// <summary>淡入并上移 8px（列表逐项出现）。</summary>
    public static void Rise(FrameworkElement e, int delayMs = 0)
    {
        if (!Enabled) { e.Opacity = 1; return; }
        var tt = new TranslateTransform(0, 8);
        e.RenderTransform = tt;
        e.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = begin, EasingFunction = ease });
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = begin, EasingFunction = ease });
    }

    /// <summary>数字滚动：把 TextBlock 的数字从 from 滚到 to（format 例如 "{0:0}" 或 "{0:0.0} GB"）。</summary>
    public static void CountUp(TextBlock t, double from, double to, string format = "{0:0}", int ms = 900)
    {
        if (!Enabled || Math.Abs(to - from) < 0.0001) { t.Text = string.Format(CultureInfo.CurrentCulture, format, to); return; }
        // 用依赖属性动画驱动（WPF 动画时钟），每帧回调里只更新文字；每个 TextBlock 复用同一个驱动对象
        var host = Hosts.GetValue(t, _ => new CountHost());
        host.Target = t;
        host.Format = format;
        host.BeginAnimation(CountHost.ValueProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBlock, CountHost> Hosts = new();

    /// <summary>停止数字滚动（之后直接设置的文字不会被动画覆盖）。</summary>
    public static void StopCountUp(TextBlock t)
    {
        if (Hosts.TryGetValue(t, out var h)) { h.Target = null; h.BeginAnimation(CountHost.ValueProperty, null); }
    }

    /// <summary>字节数滚动显示（按最终大小选择 MB / GB 单位）。</summary>
    public static void CountUpBytes(TextBlock t, long bytes, int ms = 900)
    {
        if (bytes >= 1L << 30) CountUp(t, 0, bytes / (double)(1L << 30), "{0:0.00} GB", ms);
        else CountUp(t, 0, bytes / (double)(1L << 20), "{0:0.0} MB", ms);
    }

    private sealed class CountHost : Animatable
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(CountHost),
            new PropertyMetadata(0d, (d, e) =>
            {
                var h = (CountHost)d;
                if (h.Target != null) h.Target.Text = string.Format(CultureInfo.CurrentCulture, h.Format, (double)e.NewValue);
            }));
        public TextBlock? Target { get; set; }
        public string Format { get; set; } = "{0:0}";
        protected override Freezable CreateInstanceCore() => new CountHost();
    }

    /// <summary>
    /// 悬停抬升（v1.9.0 改为弹簧）：鼠标移入时用阻尼弹簧上移 2px，移出回落。
    /// 不再加 DropShadowEffect——可点击卡片里有文字，效果层会关闭 ClearType，125% / 150% 缩放下发虚；
    /// 层次改由边框变品牌蓝（UiKit.HoverLift）和玻璃描边表现。系统关闭动画时不位移。
    /// 用法：XAML 中 c:Motion.HoverLift="True"，或代码 Motion.SetHoverLift(card, true)。
    /// </summary>
    public static readonly DependencyProperty HoverLiftProperty = DependencyProperty.RegisterAttached(
        "HoverLift", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnHoverLiftChanged));

    public static bool GetHoverLift(DependencyObject d) => (bool)d.GetValue(HoverLiftProperty);
    public static void SetHoverLift(DependencyObject d, bool v) => d.SetValue(HoverLiftProperty, v);

    private static void OnHoverLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        Glass.Spring? lift = null;
        Glass.Spring Lift()
        {
            if (lift != null) return lift;
            var (_, tt) = Glass.GlassInteraction.EnsureTransforms(fe);
            lift = new Glass.Spring(0, v => tt.Y = v, 0.6, 0.3) { Epsilon = 0.05 };
            return lift;
        }
        fe.MouseEnter += (_, _) => { if (Enabled && Glass.GlassFx.Enabled) Lift().To(-2); };
        fe.MouseLeave += (_, _) => { if (lift != null) lift.To(0); };
    }

    private static void Animate(Animatable target, DependencyProperty p, double to, int ms)
    {
        if (!Enabled) { target.BeginAnimation(p, null); target.SetValue(p, to); return; }
        target.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>柔和投影（卡片浮层用）。</summary>
    public static DropShadowEffect SoftShadow(double opacity = 0.14, double blur = 28) =>
        new() { Color = BrandDeep, BlurRadius = blur, ShadowDepth = 6, Direction = 270, Opacity = opacity };
}

/// <summary>
/// 体检徽章：多层柔和光晕环 + 中心圆盘 + 环形进度 + 扫描光束 + 滚动分数。首页与一键体检页共用。
/// 光晕慢速呼吸；扫描时光束旋转、外圈出现扩散波纹；分数变化时数字滚动。
/// </summary>
public sealed class ScanBadge : Grid
{
    private readonly RingGauge _ring;
    private readonly Path _beam;
    private readonly Ellipse _ripple;
    private readonly TextBlock _number;
    private readonly TextBlock _caption;
    private readonly TextBlock _glyph;
    private readonly Path _pulse;
    private RotateTransform? _beamSpin;
    private ScaleTransform? _rippleScale;
    private readonly List<Ellipse> _halos = new();
    private double _shown = double.NaN;

    public double Diameter { get; }

    public ScanBadge(double diameter = 220)
    {
        Diameter = diameter;
        Width = diameter;
        Height = diameter;
        var brand = Motion.Brand;

        // 1) 三层光晕（径向渐变，越外越淡）
        foreach (var (scale, alpha) in new[] { (1.0, (byte)0x14), (0.86, (byte)0x22), (0.74, (byte)0x30) })
        {
            var halo = new Ellipse
            {
                Width = diameter * scale, Height = diameter * scale, IsHitTestVisible = false,
                Fill = new RadialGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Motion.A(brand, 0), 0.55),
                    new GradientStop(Motion.A(brand, alpha), 0.85),
                    new GradientStop(Motion.A(brand, 0), 1.0),
                }),
            };
            Children.Add(halo);
            // v1.9.0：光晕只在扫描时呼吸（以前首页一直在动，静止时也占用渲染）
            _halos.Add(halo);
        }

        // 2) 扫描时的扩散波纹
        _ripple = new Ellipse
        {
            Width = diameter * 0.62, Height = diameter * 0.62, Stroke = Motion.Solid(Motion.A(brand, 0x90)), StrokeThickness = 2,
            Opacity = 0, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5),
        };
        Children.Add(_ripple);

        // 3) 中心圆盘（主题卡片色 + 柔和投影）
        var disk = new Ellipse { Width = diameter * 0.62, Height = diameter * 0.62, Effect = Motion.SoftShadow(0.22, 30) };
        disk.SetResourceReference(Shape.FillProperty, "SolidBackgroundFillColorQuarternaryBrush");
        Children.Add(disk);

        // 4) 扫描光束：从圆心出发的扇形，渐变到透明
        var r = diameter * 0.31;
        var c = new Point(diameter / 2, diameter / 2);
        var geo = new PathGeometry();
        var fig = new PathFigure { StartPoint = c, IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(c.X, c.Y - r), true));
        var a = 50 * Math.PI / 180;
        fig.Segments.Add(new ArcSegment(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        geo.Figures.Add(fig);
        geo.Freeze();
        _beam = new Path
        {
            Data = geo, Width = diameter, Height = diameter, Opacity = 0, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Motion.A(brand, 0x55), Motion.A(brand, 0x00), new Point(0, 0), new Point(1, 0.6)),
        };
        Children.Add(_beam);

        // 5) 环形进度
        _ring = new RingGauge
        {
            Width = diameter * 0.62 + 6, Height = diameter * 0.62 + 6, Thickness = Math.Max(6, diameter * 0.04), IsScore = true, Label = "",
            StartColor = Motion.BrandLight, EndColor = Motion.BrandDeep,
        };
        Children.Add(_ring);

        // 6) 中心内容：分数 / 图标 + 说明 + 心跳线
        _number = new TextBlock { FontSize = diameter * 0.2, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        _number.SetResourceReference(TextBlock.FontFamilyProperty, "NumberFont");
        _number.Foreground = Motion.Solid(brand);
        _glyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = diameter * 0.16, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Motion.Solid(brand), Text = "\uEA18" };
        _caption = new TextBlock { FontSize = Math.Max(12, diameter * 0.055), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _pulse = new Path
        {
            Stroke = Motion.Solid(Motion.A(brand, 0xB0)), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0), Data = Geometry.Parse("M0,8 L14,8 L18,2 L23,14 L28,5 L31,8 L46,8"),
        };
        var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        center.Children.Add(_glyph);
        center.Children.Add(_number);
        center.Children.Add(_caption);
        center.Children.Add(_pulse);
        Children.Add(center);

        System.Windows.Automation.AutomationProperties.SetName(this, "体检得分");
    }

    /// <summary>显示分数（会从当前值滚动到新值）；null 表示还没有分数，显示盾牌图标。</summary>
    public void SetScore(int? score, string caption)
    {
        _caption.Text = caption;
        if (score is not { } s)
        {
            _number.Visibility = Visibility.Collapsed;
            _glyph.Visibility = Visibility.Visible;
            _ring.Value = 0;
            _shown = double.NaN;
            return;
        }
        _glyph.Visibility = Visibility.Collapsed;
        _number.Visibility = Visibility.Visible;
        _number.Foreground = Motion.Solid(s >= 90 ? Motion.Brand : s >= 70 ? Color.FromRgb(0xD9, 0x77, 0x06) : Color.FromRgb(0xDC, 0x26, 0x26));
        Motion.CountUp(_number, double.IsNaN(_shown) ? 0 : _shown, s);
        _shown = s;
        _ring.Value = s;
    }

    /// <summary>扫描中的进度（0~100）。</summary>
    public void SetProgress(double percent, string caption)
    {
        _ring.Value = percent;
        _caption.Text = caption;
    }

    public bool IsScanning { get; private set; }

    public void StartScan()
    {
        if (IsScanning) return;
        IsScanning = true;
        _pulse.Visibility = Visibility.Collapsed;
        _beam.Opacity = 1;
        if (!Motion.Enabled) return;
        _beamSpin = Motion.Spin(_beam, 1.6, new Point(0.5, 0.5));
        for (var i = 0; i < _halos.Count; i++) Motion.Breathe(_halos[i], 0.97, 1.03, 2.4 + i * 0.3);
        var st = new ScaleTransform(1, 1);
        _rippleScale = st;
        _ripple.RenderTransform = st;
        var dur = TimeSpan.FromSeconds(1.8);
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever });
        _ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, dur) { RepeatBehavior = RepeatBehavior.Forever });
    }

    public void StopScan()
    {
        IsScanning = false;
        _pulse.Visibility = Visibility.Visible;
        if (_beamSpin != null) Motion.StopSpin(_beamSpin);
        _beam.BeginAnimation(OpacityProperty, Motion.Enabled ? new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) : null);
        if (!Motion.Enabled) _beam.Opacity = 0;
        _ripple.BeginAnimation(OpacityProperty, null);
        _ripple.Opacity = 0;
        // v1.9.0：停止所有循环动画（波纹缩放、光晕呼吸），结束后静止零开销
        _rippleScale?.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _rippleScale?.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        foreach (var h in _halos)
            if (h.RenderTransform is ScaleTransform hs)
            {
                hs.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                hs.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
    }
}

/// <summary>测速仪表盘：240° 刻度弧（对数刻度 0~1000 Mbps）+ 渐变进度弧 + 指针，数值变化时指针平滑转动。</summary>
public sealed class Speedometer : FrameworkElement
{
    /// <summary>刻度（从 0 开始递增；相邻刻度之间线性插值，整体近似对数）。网速默认 0~1000 Mbps，磁盘测速可换成 MB/s 刻度。</summary>
    public double[] Ticks { get; set; } = { 0, 1, 5, 10, 20, 50, 100, 250, 500, 1000 };

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Speedometer),
        new PropertyMetadata(0d, (d, e) => ((Speedometer)d).AnimateTo((double)e.NewValue)));

    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Speedometer),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(Speedometer),
        new FrameworkPropertyMetadata("Mbps", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DisplayTextProperty = DependencyProperty.Register(nameof(DisplayText), typeof(string), typeof(Speedometer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>当前速率（Mbps）。</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    /// <summary>中心大字；为空时显示当前数值。</summary>
    public string? DisplayText { get => (string?)GetValue(DisplayTextProperty); set => SetValue(DisplayTextProperty, value); }

    private void AnimateTo(double v)
    {
        var to = Map(Math.Max(0, v));
        if (!Motion.Enabled) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); return; }
        BeginAnimation(ShownProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>把速率映射到 0~1（刻度之间线性插值，整体近似对数）。</summary>
    private double Map(double v)
    {
        if (v >= Ticks[^1]) return 1;
        for (var i = 1; i < Ticks.Length; i++)
            if (v <= Ticks[i])
                return (i - 1 + (v - Ticks[i - 1]) / (Ticks[i] - Ticks[i - 1])) / (Ticks.Length - 1);
        return 1;
    }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 240 : Math.Min(s.Width, 240), double.IsInfinity(s.Height) ? 200 : Math.Min(s.Height, 200));

    private const double StartDeg = 150, SweepDeg = 240;

    private static Point P(Point c, double r, double deg)
    {
        var rad = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }

    private static Geometry Arc(Point c, double r, double fromDeg, double sweep)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(P(c, r, fromDeg), false, false);
            ctx.ArcTo(P(c, r, fromDeg + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        var size = Math.Min(w, h * 1.15);
        if (size <= 0) return;
        var c = new Point(w / 2, h * 0.56);
        var r = size * 0.42;
        var thick = Math.Max(8, size * 0.05);
        var track = TryFindResource("ControlStrongFillColorDisabledBrush") as Brush ?? Brushes.LightGray;
        var text2 = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
        var text1 = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        dc.DrawGeometry(null, new Pen(track, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, StartDeg, SweepDeg));
        var shown = (double)GetValue(ShownProperty);
        if (shown > 0.002)
        {
            var brush = new LinearGradientBrush(Motion.BrandLight, Motion.BrandDeep, 0);
            dc.DrawGeometry(null, new Pen(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, StartDeg, SweepDeg * shown));
        }

        // 刻度与刻度文字
        for (var i = 0; i < Ticks.Length; i++)
        {
            var deg = StartDeg + SweepDeg * i / (Ticks.Length - 1);
            dc.DrawLine(new Pen(text2, 1.2), P(c, r - thick * 0.9, deg), P(c, r - thick * 1.5, deg));
            var label = Ticks[i] >= 1000 ? (Ticks[i] / 1000).ToString("0.#") + "k" : Ticks[i].ToString("0");
            var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(10, size * 0.045), text2, dpi);
            var lp = P(c, r - thick * 2.6, deg);
            dc.DrawText(ft, new Point(lp.X - ft.Width / 2, lp.Y - ft.Height / 2));
        }

        // 指针
        var needleDeg = StartDeg + SweepDeg * shown;
        var tip = P(c, r - thick * 1.2, needleDeg);
        var b1 = P(c, size * 0.025, needleDeg + 90);
        var b2 = P(c, size * 0.025, needleDeg - 90);
        var needle = new StreamGeometry();
        using (var ctx = needle.Open())
        {
            ctx.BeginFigure(b1, true, true);
            ctx.LineTo(tip, true, false);
            ctx.LineTo(b2, true, false);
        }
        needle.Freeze();
        dc.DrawGeometry(Motion.Solid(Motion.Brand), null, needle);
        dc.DrawEllipse(Motion.Solid(Motion.Brand), null, c, size * 0.04, size * 0.04);
        dc.DrawEllipse(Brushes.White, null, c, size * 0.018, size * 0.018);

        // 中心读数（在指针轴下方）
        var big = new FormattedText(DisplayText ?? $"{Value:0.0}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size * 0.12, text1, dpi);
        dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y + size * 0.1));
        var cap = new FormattedText(Caption, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(11, size * 0.05), text2, dpi);
        dc.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y + size * 0.1 + big.Height));
    }
}

/// <summary>雷达扫描（病毒查杀等）：同心圆 + 十字线 + 旋转扫描扇区 + 发现目标时的光点。</summary>
public sealed class RadarScan : Grid
{
    private readonly Path _sweep;
    private readonly Canvas _blips;
    private RotateTransform? _spin;
    private readonly double _d;
    private readonly Random _rnd = new();

    public RadarScan(double diameter = 200)
    {
        _d = diameter;
        Width = Height = diameter;
        var brand = Motion.Brand;
        var bg = new Ellipse { Fill = new RadialGradientBrush(Motion.A(brand, 0x24), Motion.A(brand, 0x08)) };
        Children.Add(bg);
        foreach (var s in new[] { 1.0, 0.66, 0.33 })
            Children.Add(new Ellipse { Width = diameter * s, Height = diameter * s, Stroke = Motion.Solid(Motion.A(brand, 0x50)), StrokeThickness = 1 });
        Children.Add(new Rectangle { Height = 1, Fill = Motion.Solid(Motion.A(brand, 0x40)), VerticalAlignment = VerticalAlignment.Center });
        Children.Add(new Rectangle { Width = 1, Fill = Motion.Solid(Motion.A(brand, 0x40)), HorizontalAlignment = HorizontalAlignment.Center });

        var r = diameter / 2;
        var c = new Point(r, r);
        var geo = new PathGeometry();
        var fig = new PathFigure { StartPoint = c, IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(r, 0), true));
        var a = 70 * Math.PI / 180;
        fig.Segments.Add(new ArcSegment(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        geo.Figures.Add(fig);
        geo.Freeze();
        _sweep = new Path
        {
            Data = geo, Width = diameter, Height = diameter, Opacity = 0,
            Fill = new LinearGradientBrush(Motion.A(brand, 0x80), Motion.A(brand, 0x00), new Point(0, 0), new Point(1, 0.5)),
        };
        Children.Add(_sweep);
        _blips = new Canvas { Width = diameter, Height = diameter, IsHitTestVisible = false };
        Children.Add(_blips);
        Children.Add(new Ellipse { Width = 8, Height = 8, Fill = Motion.Solid(brand) });
        System.Windows.Automation.AutomationProperties.SetName(this, "扫描动画");
    }

    public void Start()
    {
        _sweep.Opacity = 1;
        _blips.Children.Clear();
        if (Motion.Enabled) _spin = Motion.Spin(_sweep, 2.2, new Point(0.5, 0.5));
    }

    public void Stop()
    {
        if (_spin != null) Motion.StopSpin(_spin);
        _sweep.Opacity = 0;
    }

    /// <summary>在随机位置点亮一个光点（danger = 红色，表示发现威胁）。</summary>
    public void Blip(bool danger)
    {
        var color = danger ? Color.FromRgb(0xDC, 0x26, 0x26) : Motion.BrandLight;
        var dot = new Ellipse { Width = 10, Height = 10, Fill = Motion.Solid(color) };
        var ang = _rnd.NextDouble() * Math.PI * 2;
        var rad = _d * (0.12 + _rnd.NextDouble() * 0.32);
        Canvas.SetLeft(dot, _d / 2 + rad * Math.Cos(ang) - 5);
        Canvas.SetTop(dot, _d / 2 + rad * Math.Sin(ang) - 5);
        _blips.Children.Add(dot);
        if (Motion.Enabled && !danger)
        {
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(2.4));
            fade.Completed += (_, _) => _blips.Children.Remove(dot);
            dot.BeginAnimation(OpacityProperty, fade);
        }
        else if (!danger && _blips.Children.Count > 12) _blips.Children.RemoveAt(0);
    }
}

/// <summary>逐项检测的状态图标：等待（灰点）→ 检测中（转圈）→ 完成（绿色对勾弹出）/ 警告 / 失败。</summary>
public sealed class StepMark : Grid
{
    private readonly Border _disk;
    private readonly TextBlock _icon;
    private RotateTransform? _spin;

    public StepMark(double size = 28)
    {
        Width = Height = size;
        _disk = new Border { CornerRadius = new CornerRadius(size / 2) };
        _icon = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size * 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _disk.Child = _icon;
        Children.Add(_disk);
        SetState(StepState.Waiting);
    }

    public void SetState(StepState s)
    {
        if (_spin != null) { Motion.StopSpin(_spin); _spin = null; _icon.RenderTransform = null; }
        switch (s)
        {
            case StepState.Waiting:
                _disk.Background = Motion.Solid(Color.FromArgb(0x22, 0x80, 0x80, 0x80));
                _icon.Text = "\uE915"; // 圆点
                _icon.Foreground = Motion.Solid(Color.FromRgb(0x9C, 0xA3, 0xAF));
                break;
            case StepState.Running:
                _disk.Background = Motion.Solid(Motion.A(Motion.Brand, 0x1F));
                _icon.Text = "\uE895"; // 同步箭头
                _icon.Foreground = Motion.Solid(Motion.Brand);
                _spin = Motion.Spin(_icon, 1.0, new Point(0.5, 0.5));
                break;
            case StepState.Done:
                _disk.Background = Motion.Solid(Color.FromRgb(0x16, 0xA3, 0x4A));
                _icon.Text = "\uE73E";
                _icon.Foreground = Brushes.White;
                Motion.Pop(_disk);
                break;
            case StepState.Warn:
                _disk.Background = Motion.Solid(Color.FromRgb(0xD9, 0x77, 0x06));
                _icon.Text = "\uE7BA";
                _icon.Foreground = Brushes.White;
                Motion.Pop(_disk);
                break;
            case StepState.Fail:
                _disk.Background = Motion.Solid(Color.FromRgb(0xDC, 0x26, 0x26));
                _icon.Text = "\uE711";
                _icon.Foreground = Brushes.White;
                Motion.Pop(_disk);
                break;
            case StepState.Unknown:
                _disk.Background = Motion.Solid(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
                _icon.Text = "\uE9CE";
                _icon.Foreground = Motion.Solid(Color.FromRgb(0x6B, 0x72, 0x80));
                Motion.Pop(_disk);
                break;
        }
    }
}

public enum StepState { Waiting, Running, Done, Warn, Fail, Unknown }
