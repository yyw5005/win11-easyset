using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 玻璃交互（附加属性 + 动画工具）：
/// • Press：按下时弹簧缩小（按钮约 0.96，大卡片约 0.985），松开回弹；
/// • Glow：鼠标所在处的径向高光跟随指针（只在悬停时更新，移开后淡出）；
/// • Rise / Sink：对话框、Toast、弹出层的「玻璃升起 / 落下」；PageEnter：页面切换的柔和过渡。
/// 全部先判断 <see cref="GlassFx.MotionOn"/>：系统关闭动画或界面效果为「简洁」时直接显示最终状态。
/// </summary>
public static class GlassInteraction
{
    // ───────────────────────── 按压弹簧 ─────────────────────────

    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached(
        "Press", typeof(bool), typeof(GlassInteraction), new PropertyMetadata(false, OnPressChanged));

    public static bool GetPress(DependencyObject d) => (bool)d.GetValue(PressProperty);
    public static void SetPress(DependencyObject d, bool v) => d.SetValue(PressProperty, v);

    private static readonly DependencyProperty PressSpringProperty = DependencyProperty.RegisterAttached(
        "PressSpring", typeof(Spring), typeof(GlassInteraction));

    private static void OnPressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if (e.NewValue is true)
        {
            fe.PreviewMouseLeftButtonDown += OnPressDown;
            fe.PreviewMouseLeftButtonUp += OnPressUp;
            fe.MouseLeave += OnPressUp;
            fe.LostMouseCapture += OnPressUp;
        }
        else
        {
            fe.PreviewMouseLeftButtonDown -= OnPressDown;
            fe.PreviewMouseLeftButtonUp -= OnPressUp;
            fe.MouseLeave -= OnPressUp;
            fe.LostMouseCapture -= OnPressUp;
        }
    }

    private static Spring PressSpringOf(FrameworkElement fe)
    {
        if (fe.GetValue(PressSpringProperty) is Spring s) return s;
        var (scale, _) = EnsureTransforms(fe);
        s = new Spring(1, v => { scale.ScaleX = v; scale.ScaleY = v; }, damping: 0.5, period: 0.28) { Epsilon = 0.0008 };
        fe.SetValue(PressSpringProperty, s);
        return s;
    }

    private static void OnPressDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || !GlassFx.MotionOn || !fe.IsEnabled) return;
        var h = Math.Max(1, fe.ActualHeight);
        var target = Math.Clamp(1 - 5.0 / h, 0.94, 0.985);
        PressSpringOf(fe).To(target);
    }

    private static void OnPressUp(object sender, EventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        if (fe.GetValue(PressSpringProperty) is Spring s && Math.Abs(s.Target - 1) > 0.0001) s.To(1);
    }

    /// <summary>取得（必要时创建）元素的 缩放 + 平移 变换，与其他动效共用，不互相覆盖。</summary>
    public static (ScaleTransform Scale, TranslateTransform Translate) EnsureTransforms(UIElement e)
    {
        if (e.RenderTransform is TransformGroup g && g.Children.Count == 2 && g.Children[0] is ScaleTransform s0 && g.Children[1] is TranslateTransform t0 && !g.IsFrozen)
            return (s0, t0);
        var translate = e.RenderTransform is TranslateTransform old && !old.IsFrozen ? old : new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = group;
        return (scale, translate);
    }

    // ───────────────────────── 指针高光 ─────────────────────────

    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached(
        "Glow", typeof(bool), typeof(GlassInteraction), new PropertyMetadata(false, OnGlowChanged));

    public static bool GetGlow(DependencyObject d) => (bool)d.GetValue(GlowProperty);
    public static void SetGlow(DependencyObject d, bool v) => d.SetValue(GlowProperty, v);

    private static void OnGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.MouseEnter += (_, args) => GlowEnter(fe, args);
        fe.MouseMove += (_, args) => GlowMove(fe, args);
        fe.MouseLeave += (_, _) => GlowLeave(fe);
    }

    /// <summary>找到模板里名为 Glow 的 Border（没有模板时元素自己必须是 Border 的容器，返回 null 表示不做）。</summary>
    private static Border? GlowLayer(FrameworkElement fe)
    {
        if (fe is Control c && c.Template != null) return c.Template.FindName("Glow", c) as Border;
        return null;
    }

    public static RadialGradientBrush NewGlowBrush()
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = 90, RadiusY = 90 };
        var dark = GlassFx.IsDark;
        b.GradientStops.Add(new GradientStop(Color.FromArgb(dark ? (byte)0x2E : (byte)0x66, 0xFF, 0xFF, 0xFF), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1));
        return b;
    }

    private static void GlowEnter(FrameworkElement fe, MouseEventArgs e)
    {
        if (!GlassFx.MotionOn || GlowLayer(fe) is not { } layer) return;
        if (layer.Background is not RadialGradientBrush b || b.IsFrozen) layer.Background = b = NewGlowBrush();
        var r = Math.Clamp(Math.Max(fe.ActualWidth, fe.ActualHeight) * 0.55, 48, 180);
        b.RadiusX = b.RadiusY = r;
        var p = e.GetPosition(layer);
        b.Center = b.GradientOrigin = p;
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
    }

    private static void GlowMove(FrameworkElement fe, MouseEventArgs e)
    {
        if (!GlassFx.MotionOn || GlowLayer(fe) is not { } layer || layer.Background is not RadialGradientBrush b || b.IsFrozen) return;
        var p = e.GetPosition(layer);
        b.Center = b.GradientOrigin = p;
    }

    private static void GlowLeave(FrameworkElement fe)
    {
        if (GlowLayer(fe) is not { } layer) return;
        if (!GlassFx.MotionOn) { layer.BeginAnimation(UIElement.OpacityProperty, null); layer.Opacity = 0; return; }
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
    }

    // ───────────────────────── 升起 / 落下 / 页面过渡 ─────────────────────────

    /// <summary>玻璃升起：从下方 fromY、略小（fromScale）弹到原位，稍微超过一点再停稳。</summary>
    public static void Rise(UIElement e, double fromY = 24, double fromScale = 0.94, int ms = 560, double damping = 0.62)
    {
        var (scale, translate) = EnsureTransforms(e);
        if (!GlassFx.MotionOn)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            e.BeginAnimation(UIElement.OpacityProperty, null);
            scale.ScaleX = scale.ScaleY = 1;
            translate.Y = 0;
            e.Opacity = 1;
            return;
        }
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new SpringEase(damping, 1.1);
        Run(e, scale, translate, fromScale, fromY, dur, ease, 180);
    }

    /// <summary>
    /// 播放「从 fromScale / fromY 到原位」的一组动画。先把基础值设成终点，动画结束后移除动画时钟，
    /// 这样之后的弹簧（按压缩放等）直接改基础值就能生效，不会被「保持终值」的动画挡住。
    /// </summary>
    private static void Run(UIElement e, ScaleTransform scale, TranslateTransform translate, double fromScale, double fromY, TimeSpan dur, IEasingFunction ease, int fadeMs)
    {
        scale.ScaleX = scale.ScaleY = 1;
        translate.Y = 0;
        e.Opacity = 1;
        var move = new DoubleAnimation(fromY, 0, dur) { EasingFunction = ease };
        move.Completed += (_, _) =>
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            e.BeginAnimation(UIElement.OpacityProperty, null);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(fromScale, 1, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(fromScale, 1, dur) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, move);
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(fadeMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>玻璃落下并淡出，结束后回调。</summary>
    public static void Sink(UIElement e, Action? done, double toY = 16, double toScale = 0.96, int ms = 200)
    {
        if (!GlassFx.MotionOn) { done?.Invoke(); return; }
        var (scale, translate) = EnsureTransforms(e);
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(toScale, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(toScale, dur) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(toY, dur) { EasingFunction = ease });
        var fade = new DoubleAnimation(0, dur);
        if (done != null) fade.Completed += (_, _) => done();
        e.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>页面切换：淡入 + 上移 12px + 0.985 → 1，柔和弹簧（几乎不回弹）。不加模糊等 Effect，避免文字发虚。</summary>
    public static void PageEnter(UIElement e)
    {
        var (scale, translate) = EnsureTransforms(e);
        if (!GlassFx.MotionOn) return;
        Run(e, scale, translate, 0.985, 12, TimeSpan.FromMilliseconds(420), new SpringEase(0.86, 0.8), 220);
    }
}
