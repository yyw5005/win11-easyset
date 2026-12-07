using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>玻璃种类：Clear 清透（控件、透镜）、Frosted 磨砂（放正文的卡片 / 弹出层）、OnBrand 品牌色上的白玻璃（顶部色带）。</summary>
public enum GlassKind { Clear, Frosted, OnBrand }

/// <summary>
/// v1.9.0 玻璃表面。它是一个 Grid：构造时先放入几层不可点击的「玻璃层」，之后加入的子元素（文字、按钮）都在玻璃层之上，
/// 所以文字永远不在任何 Effect 里，125% / 150% 缩放下仍然清晰。
/// 层次（从下到上）：
///   0 外阴影：单独一层带 DropShadowEffect 的底板，用 Clip 挖掉中间，只留外侧柔和阴影；
///   1 背景折射：用氛围层快照对齐到自身位置，套 <see cref="GlassRefractionEffect"/>（边缘位移折射 + 中心轻微放大 + 色散 + 玻璃底色 + 方向性边缘光 + 顶部光泽）；
///   2–4 XAML 方案（着色器不可用时）：玻璃底色、边缘「透镜」渐变带、顶部光泽；
///   5 指针高光：鼠标所在处的径向渐变（只在悬停时更新）；
///   6 1px 渐变描边。
/// 静止时不做任何逐帧工作：位置只在布局变化时重新对齐（LayoutUpdated 里比较一次坐标）。
/// </summary>
public class GlassSurface : Grid
{
    private readonly Grid _shadowHost = new() { IsHitTestVisible = false };
    private readonly Border _shadowPlate = new();
    private readonly Rectangle _backdrop = new() { IsHitTestVisible = false };
    private readonly Border _tint = new() { IsHitTestVisible = false };
    private readonly Border _edge = new() { IsHitTestVisible = false, BorderThickness = new Thickness(5), Opacity = 0.9 };
    private readonly Border _sheen = new() { IsHitTestVisible = false };
    private readonly Border _glow = new() { IsHitTestVisible = false, Opacity = 0 };
    private readonly Border _rim = new() { IsHitTestVisible = false, BorderThickness = new Thickness(1) };
    private readonly ImageBrush _backdropBrush = new() { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
    private GlassRefractionEffect? _effect;
    private Rect _lastViewbox = Rect.Empty;
    private bool _layoutHooked;
    private const double ShadowPad = 32;

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(GlassSurface),
        new PropertyMetadata(12d, (d, _) => ((GlassSurface)d).Refresh()));
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(GlassKind), typeof(GlassSurface),
        new PropertyMetadata(GlassKind.Frosted, (d, _) => ((GlassSurface)d).Refresh()));
    public static readonly DependencyProperty ElevationProperty = DependencyProperty.Register(nameof(Elevation), typeof(int), typeof(GlassSurface),
        new PropertyMetadata(1, (d, _) => ((GlassSurface)d).Refresh()));
    public static readonly DependencyProperty PointerGlowProperty = DependencyProperty.Register(nameof(PointerGlow), typeof(bool), typeof(GlassSurface),
        new PropertyMetadata(true));
    public static readonly DependencyProperty RefractionProperty = DependencyProperty.Register(nameof(Refraction), typeof(double), typeof(GlassSurface),
        new PropertyMetadata(1d, (d, _) => ((GlassSurface)d).Refresh()));

    /// <summary>圆角（与设计令牌一致：控件 6、卡片 12、大块 16 / 20）。</summary>
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public GlassKind Kind { get => (GlassKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>0 无阴影、1 卡片、2 浮层（对话框 / Toast）。</summary>
    public int Elevation { get => (int)GetValue(ElevationProperty); set => SetValue(ElevationProperty, value); }
    public bool PointerGlow { get => (bool)GetValue(PointerGlowProperty); set => SetValue(PointerGlowProperty, value); }
    /// <summary>折射强度倍数（0 = 不折射，只有玻璃底色与高光）。</summary>
    public double Refraction { get => (double)GetValue(RefractionProperty); set => SetValue(RefractionProperty, value); }

    public GlassSurface()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Background = Brushes.Transparent; // 让整个表面都能接收鼠标（指针高光）
        _shadowHost.Margin = new Thickness(-ShadowPad);
        _shadowPlate.Margin = new Thickness(ShadowPad);
        _shadowHost.Children.Add(_shadowPlate);
        _backdrop.Fill = _backdropBrush;
        foreach (var layer in new UIElement[] { _shadowHost, _backdrop, _tint, _edge, _sheen, _glow, _rim })
        {
            SetRowSpan(layer, 64);
            SetColumnSpan(layer, 64);
            Children.Add(layer);
        }
        Loaded += (_, _) =>
        {
            GlassFx.Changed += OnFxChanged;
            GlassFx.SnapshotChanged += OnSnapshotChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            GlassFx.Changed -= OnFxChanged;
            GlassFx.SnapshotChanged -= OnSnapshotChanged;
            UnhookLayout();
        };
        SizeChanged += (_, _) => { UpdateShadowClip(); UpdateEffectGeometry(); AlignBackdrop(); };
        MouseEnter += OnMouseEnter;
        MouseMove += OnMouseMove;
        MouseLeave += OnMouseLeave;
    }

    private void OnFxChanged() => Refresh();
    private void OnSnapshotChanged() { _lastViewbox = Rect.Empty; Refresh(); }

    /// <summary>按当前玻璃开关、深浅色、着色器可用性重建各层外观。</summary>
    public void Refresh()
    {
        var r = CornerRadius;
        var cr = new System.Windows.CornerRadius(r);
        foreach (var b in new[] { _tint, _edge, _sheen, _glow, _rim, _shadowPlate }) b.CornerRadius = cr;
        var on = GlassFx.Enabled;

        // 玻璃底色
        var tintKey = Kind switch { GlassKind.Clear => "GlassTintClear", GlassKind.OnBrand => "GlassTintOnBrand", _ => "GlassTintFrosted" };
        if (on) _tint.SetResourceReference(Border.BackgroundProperty, tintKey);
        else _tint.SetResourceReference(Border.BackgroundProperty, Kind == GlassKind.OnBrand ? "OnBrandChipBrush" : "CardBackgroundFillColorDefaultBrush");
        _rim.SetResourceReference(Border.BorderBrushProperty, on ? (Kind == GlassKind.OnBrand ? "GlassRimOnBrand" : "GlassRimBrush") : "CardStrokeColorDefaultBrush");
        _edge.SetResourceReference(Border.BorderBrushProperty, "GlassEdgeBrush");
        _sheen.SetResourceReference(Border.BackgroundProperty, "GlassSheenBrush");

        // 外阴影
        if (on && Elevation > 0)
        {
            var color = Application.Current?.TryFindResource("GlassShadowColor") is Color c ? c : Colors.Black;
            var op = Application.Current?.TryFindResource("GlassShadowOpacity") is double o ? o : 0.16;
            _shadowPlate.Background = new SolidColorBrush(color);
            _shadowPlate.Effect = new DropShadowEffect
            {
                Color = color, Direction = 270, ShadowDepth = Elevation >= 2 ? 10 : 4, BlurRadius = Elevation >= 2 ? 36 : 18,
                Opacity = Elevation >= 2 ? op * 1.4 : op, RenderingBias = RenderingBias.Performance,
            };
            _shadowHost.Visibility = Visibility.Visible;
            UpdateShadowClip();
        }
        else
        {
            _shadowPlate.Effect = null;
            _shadowHost.Visibility = Visibility.Collapsed;
        }

        // 折射：着色器方案 / XAML 方案
        var shader = on && GlassFx.ShaderOn && GlassFx.Snapshot != null && Refraction > 0;
        if (shader)
        {
            _effect ??= new GlassRefractionEffect();
            _backdrop.Effect = _effect;
            _backdropBrush.ImageSource = GlassFx.Snapshot;
            _backdrop.Visibility = Visibility.Visible;
            _tint.Visibility = Visibility.Collapsed;   // 底色由着色器画（中间磨砂、边缘清透）
            _edge.Visibility = Visibility.Collapsed;
            _sheen.Visibility = Visibility.Collapsed;
            UpdateEffectGeometry();
            HookLayout();
            AlignBackdrop();
        }
        else
        {
            _backdrop.Effect = null;
            _backdrop.Visibility = Visibility.Collapsed;
            _backdropBrush.ImageSource = null;
            UnhookLayout();
            _tint.Visibility = Visibility.Visible;
            _edge.Visibility = on && Kind != GlassKind.Frosted ? Visibility.Visible : Visibility.Collapsed;
            _sheen.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        _glow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateEffectGeometry()
    {
        if (_effect == null) return;
        var w = Math.Max(1, ActualWidth);
        var h = Math.Max(1, ActualHeight);
        var r = Math.Min(CornerRadius, Math.Min(w, h) / 2);
        var k = Math.Max(0, Refraction);
        // 折射带宽随尺寸变化：小控件 ~ 圆角，大卡片封顶 22
        var band = Math.Clamp(Math.Max(r, Math.Min(w, h) * 0.22), 6, 22);
        _effect.Geometry = new Point4D(w, h, r, 7 * k);
        _effect.Optics = new Point4D(band, Kind == GlassKind.Frosted ? 0.015 : 0.05, 1.4 * k, Kind == GlassKind.Frosted ? 0.55 : 0.85);
        var tintKey = Kind switch { GlassKind.Clear => "GlassTintClear", GlassKind.OnBrand => "GlassTintOnBrand", _ => "GlassTintFrosted" };
        var tint = Application.Current?.TryFindResource(tintKey) is SolidColorBrush sb ? sb.Color : Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF);
        _effect.Tint = GlassRefractionEffect.Premultiplied(tint);
        _effect.Light = new Point4D(-0.45, -0.89, GlassFx.IsDark ? 0.10 : 0.20, 1);
    }

    private void UpdateShadowClip()
    {
        if (_shadowHost.Visibility != Visibility.Visible) return;
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        // 外框（含阴影外扩区域）减去玻璃本身的圆角矩形 → 阴影只在玻璃外侧，透过半透明玻璃看不到底板
        var outer = new RectangleGeometry(new Rect(0, 0, w + ShadowPad * 2, h + ShadowPad * 2));
        var inner = new RectangleGeometry(new Rect(ShadowPad + 0.5, ShadowPad + 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)), CornerRadius, CornerRadius);
        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
        clip.Freeze();
        _shadowHost.Clip = clip;
    }

    // ───────── 背景快照对齐（只在布局变化时） ─────────

    private void HookLayout()
    {
        if (_layoutHooked) return;
        _layoutHooked = true;
        LayoutUpdated += OnLayoutUpdated;
    }

    private void UnhookLayout()
    {
        if (!_layoutHooked) return;
        _layoutHooked = false;
        LayoutUpdated -= OnLayoutUpdated;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => AlignBackdrop();

    private void AlignBackdrop()
    {
        if (_backdrop.Visibility != Visibility.Visible || GlassFx.Ambience is not { } amb || ActualWidth <= 0) return;
        Rect vb;
        try
        {
            if (!amb.IsAncestorOf(this) && PresentationSource.FromVisual(this) != PresentationSource.FromVisual(amb))
            {
                vb = new Rect(amb.ActualWidth / 2 - ActualWidth / 2, amb.ActualHeight / 3, ActualWidth, ActualHeight);
            }
            else
            {
                var p = TransformToVisual(amb).Transform(new Point(0, 0));
                vb = new Rect(p.X, p.Y, ActualWidth, ActualHeight);
            }
        }
        catch
        {
            vb = new Rect(0, 0, ActualWidth, ActualHeight);
        }
        if (vb == _lastViewbox) return;
        _lastViewbox = vb;
        _backdropBrush.Viewbox = vb;
    }

    // ───────── 指针高光 ─────────

    private RadialGradientBrush? _glowBrush;

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        if (!PointerGlow || !GlassFx.MotionOn) return;
        _glowBrush = GlassInteraction.NewGlowBrush();
        _glowBrush.RadiusX = _glowBrush.RadiusY = Math.Clamp(Math.Max(ActualWidth, ActualHeight) * 0.5, 48, 220);
        _glowBrush.Center = _glowBrush.GradientOrigin = e.GetPosition(this);
        _glow.Background = _glowBrush;
        _glow.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_glowBrush == null || !GlassFx.MotionOn) return;
        _glowBrush.Center = _glowBrush.GradientOrigin = e.GetPosition(this);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_glowBrush == null) return;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280));
        fade.Completed += (_, _) => { if (!IsMouseOver) { _glow.Background = null; _glowBrush = null; } };
        _glow.BeginAnimation(OpacityProperty, fade);
    }
}
