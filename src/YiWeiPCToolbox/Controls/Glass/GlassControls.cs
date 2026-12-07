using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 玻璃开关 / 复选框 / 滑块的动效（模板在 Themes/Glass.xaml，这里只管「怎么动」）：
/// • 开关：旋钮横穿轨道时鼓成一块清透的玻璃透镜（变宽、变透明），到位后回弹收成实心旋钮；按住时也会鼓起。
/// • 复选框：对勾以弹簧弹出；按下时整个方框被「按扁」一点再弹回。
/// • 滑块：拇指静止时是小药丸，按住拖动时张开成宽透镜（能看见下面的轨道），松手收回。
/// 只有用户操作（鼠标在上面或有键盘焦点）时才播放；数据加载导致的状态变化直接跳到终点。
/// </summary>
public static class GlassControls
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(string), typeof(GlassControls), new PropertyMetadata(null, OnKindChanged));

    public static string? GetKind(DependencyObject d) => (string?)d.GetValue(KindProperty);
    public static void SetKind(DependencyObject d, string? v) => d.SetValue(KindProperty, v);

    // v1.9.1：「液态玻璃 ↔ 简洁」来回切换时样式会被移除再加回，Kind 会再次变成 Switch/Check/SliderThumb。
    // 以前每次都重新挂一遍事件（越切越多），而且开关仍缓存着旧模板里的旋钮——新模板的旋钮永远停在左边，开着的开关看起来是「歪的」。
    private static readonly DependencyProperty AttachedProperty = DependencyProperty.RegisterAttached("Attached", typeof(bool), typeof(GlassControls));

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not string) return;
        if (d.GetValue(SwitchStateProperty) != null) d.ClearValue(SwitchStateProperty);
        if ((bool)d.GetValue(AttachedProperty))
        {
            // 已挂过事件：只需在新模板就绪后重新对齐
            if (d is ToggleButton tb && (string)e.NewValue == "Switch")
                tb.Dispatcher.BeginInvoke(() => { if (EnsureSwitch(tb) is { } st) Sync(tb, st, false); }, System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        d.SetValue(AttachedProperty, true);
        switch (e.NewValue as string)
        {
            case "Switch" when d is ToggleButton t: AttachSwitch(t); break;
            case "Check" when d is ToggleButton c: AttachCheck(c); break;
            case "SliderThumb" when d is Thumb th: AttachThumb(th); break;
        }
    }

    private static bool UserDriven(FrameworkElement e) => e.IsLoaded && (e.IsMouseOver || e.IsKeyboardFocusWithin || Mouse.Captured == e);

    // ───────────────────────── 开关 ─────────────────────────

    private sealed class SwitchState
    {
        public Spring X = null!, Sx = null!, Sy = null!, Fill = null!;
        public FrameworkElement Knob = null!, KnobFill = null!, TrackOn = null!;
        public bool Pressed;
    }

    private static readonly DependencyProperty SwitchStateProperty = DependencyProperty.RegisterAttached("SwitchState", typeof(SwitchState), typeof(GlassControls));

    private static void AttachSwitch(ToggleButton t)
    {
        t.Loaded += (_, _) => { if (EnsureSwitch(t) is { } s) Sync(t, s, false); };
        if (t.IsLoaded) t.Dispatcher.BeginInvoke(() => { if (EnsureSwitch(t) is { } s) Sync(t, s, false); }, System.Windows.Threading.DispatcherPriority.Loaded);
        t.SizeChanged += (_, _) => { if (t.GetValue(SwitchStateProperty) is SwitchState s && !s.X.IsMoving) Sync(t, s, false); };
        t.Checked += (_, _) => OnSwitchToggled(t);
        t.Unchecked += (_, _) => OnSwitchToggled(t);
        t.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!GlassFx.MotionOn || !t.IsEnabled || EnsureSwitch(t) is not { } s) return;
            s.Pressed = true;
            Swell(s, true);
        };
        void Release()
        {
            if (t.GetValue(SwitchStateProperty) is not SwitchState s || !s.Pressed) return;
            s.Pressed = false;
            if (!s.X.IsMoving) Swell(s, false);
        }
        t.PreviewMouseLeftButtonUp += (_, _) => Release();
        t.MouseLeave += (_, _) => Release();
        t.LostMouseCapture += (_, _) => Release();
        t.IsEnabledChanged += (_, _) => { if (EnsureSwitch(t) is { } s) Sync(t, s, false); };
    }

    private static SwitchState? EnsureSwitch(ToggleButton t)
    {
        if (t.GetValue(SwitchStateProperty) is SwitchState existing)
        {
            // 模板换过（主题 / 界面效果切换）：缓存的旋钮已不在界面上，重新取
            if (ReferenceEquals(t.Template?.FindName("Knob", t), existing.Knob)) return existing;
            t.ClearValue(SwitchStateProperty);
        }
        if (t.Template == null) t.ApplyTemplate();
        if (t.Template?.FindName("Knob", t) is not FrameworkElement knob ||
            t.Template.FindName("KnobFill", t) is not FrameworkElement fill ||
            t.Template.FindName("TrackOn", t) is not FrameworkElement on) return null;
        var (scale, translate) = GlassInteraction.EnsureTransforms(knob);
        var s = new SwitchState { Knob = knob, KnobFill = fill, TrackOn = on };
        s.X = new Spring(0, v => translate.X = v, 0.52, 0.34) { Epsilon = 0.1 };
        s.Sx = new Spring(1, v => scale.ScaleX = v, 0.48, 0.26) { Epsilon = 0.003 };
        s.Sy = new Spring(1, v => scale.ScaleY = v, 0.48, 0.26) { Epsilon = 0.003 };
        s.Fill = new Spring(1, v => fill.Opacity = Math.Clamp(v, 0, 1), 0.8, 0.22) { Epsilon = 0.01 };
        s.X.Settled += () => { if (!s.Pressed) Swell(s, false); };
        t.SetValue(SwitchStateProperty, s);
        return s;
    }

    private static void OnSwitchToggled(ToggleButton t)
    {
        if (EnsureSwitch(t) is not { } s) return;
        var animate = GlassFx.MotionOn && UserDriven(t);
        if (animate) Swell(s, true);
        Sync(t, s, animate);
    }

    private static void Sync(ToggleButton t, SwitchState s, bool animate)
    {
        // 轨道 44、旋钮 18、两侧各留 3 → 行程 20（还没布局时 ActualWidth 为 0，按设计尺寸算，避免旋钮停在中间）
        var trackW = (t.Template?.FindName("Track", t) as FrameworkElement)?.ActualWidth ?? 0;
        var knobW = s.Knob.ActualWidth;
        if (trackW <= 0) trackW = 44;
        if (knobW <= 0) knobW = 18;
        var travel = Math.Round(Math.Max(0, trackW - knobW - 6));
        if (travel <= 0) travel = 20;
        var on = t.IsChecked == true;
        s.X.To(on ? travel : 0, animate);
        if (animate)
            s.TrackOn.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(180)));
        else
        {
            s.TrackOn.BeginAnimation(UIElement.OpacityProperty, null);
            s.TrackOn.Opacity = on ? 1 : 0;
            Swell(s, false, false);
        }
    }

    /// <summary>旋钮鼓成透镜（变宽 1.4 倍、实心底变透明）/ 收回。</summary>
    private static void Swell(SwitchState s, bool swell, bool animate = true)
    {
        s.Sx.To(swell ? 1.42 : 1, animate);
        s.Sy.To(swell ? 1.14 : 1, animate);
        s.Fill.To(swell ? 0.18 : 1, animate);
    }

    // ───────────────────────── 复选框 ─────────────────────────

    private static void AttachCheck(ToggleButton c)
    {
        c.Checked += (_, _) => Tick(c);
        c.Indeterminate += (_, _) => Tick(c);
        c.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!GlassFx.MotionOn || !c.IsEnabled || c.Template?.FindName("BoxHost", c) is not FrameworkElement box) return;
            BoxSpring(box).To(0.86);
        };
        void Up()
        {
            if (c.Template?.FindName("BoxHost", c) is FrameworkElement box && box.GetValue(BoxSpringProperty) is Spring sp) sp.To(1);
        }
        c.PreviewMouseLeftButtonUp += (_, _) => Up();
        c.MouseLeave += (_, _) => Up();
    }

    private static readonly DependencyProperty BoxSpringProperty = DependencyProperty.RegisterAttached("BoxSpring", typeof(Spring), typeof(GlassControls));

    private static Spring BoxSpring(FrameworkElement box)
    {
        if (box.GetValue(BoxSpringProperty) is Spring s) return s;
        var (scale, _) = GlassInteraction.EnsureTransforms(box);
        s = new Spring(1, v => { scale.ScaleX = v; scale.ScaleY = v; }, 0.42, 0.26) { Epsilon = 0.002 };
        box.SetValue(BoxSpringProperty, s);
        return s;
    }

    private static void Tick(ToggleButton c)
    {
        if (!GlassFx.MotionOn || !UserDriven(c)) return;
        foreach (var name in new[] { "Mark", "Dash" })
        {
            if (c.Template?.FindName(name, c) is not FrameworkElement mark) continue;
            var (scale, _) = GlassInteraction.EnsureTransforms(mark);
            var sp = new Spring(0.4, v => { scale.ScaleX = v; scale.ScaleY = v; }, 0.45, 0.3) { Epsilon = 0.002 };
            sp.Snap(0.4);
            sp.To(1);
        }
    }

    // ───────────────────────── 滑块拇指 ─────────────────────────

    private static void AttachThumb(Thumb th)
    {
        Spring? sx = null, sy = null, fill = null;
        void Ensure()
        {
            if (sx != null) return;
            if (th.Template?.FindName("Pill", th) is not FrameworkElement pill || th.Template.FindName("PillFill", th) is not FrameworkElement pf) return;
            var (scale, _) = GlassInteraction.EnsureTransforms(pill);
            sx = new Spring(1, v => scale.ScaleX = v, 0.5, 0.26) { Epsilon = 0.003 };
            sy = new Spring(1, v => scale.ScaleY = v, 0.5, 0.26) { Epsilon = 0.003 };
            fill = new Spring(1, v => pf.Opacity = Math.Clamp(v, 0, 1), 0.85, 0.2) { Epsilon = 0.01 };
        }
        void Open(bool open)
        {
            Ensure();
            if (sx == null || sy == null || fill == null) return;
            var anim = GlassFx.MotionOn;
            sx.To(open ? 1.75 : 1, anim);
            sy.To(open ? 1.3 : 1, anim);
            fill.To(open ? 0.15 : 1, anim);
        }
        th.DragStarted += (_, _) => Open(true);
        th.DragCompleted += (_, _) => Open(false);
        th.PreviewMouseLeftButtonDown += (_, _) => { if (GlassFx.MotionOn) Open(true); };
        th.PreviewMouseLeftButtonUp += (_, _) => Open(false);
        th.LostMouseCapture += (_, _) => Open(false);
    }
}
