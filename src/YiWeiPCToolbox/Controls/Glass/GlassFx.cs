using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0「液态玻璃」总开关与主题资源。
/// • <see cref="Enabled"/>：设置 → 界面效果 = 液态玻璃（默认）且不是高对比度。关闭（简洁）时界面回到 v1.8 外观。
/// • <see cref="MotionOn"/>：玻璃开启且系统「动画效果」开启时才播放弹簧、指针高光、透镜滑动；否则一切直接到最终状态（静态）。
/// • <see cref="ShaderOn"/>：折射着色器可用（见 <see cref="GlassRefractionEffect"/>）且不是远程桌面。
/// • <see cref="Apply"/>：按 深浅色 × 玻璃 / 简洁 × 窗口是否透明 写入一组画刷资源（Glass*、氛围层、WPF-UI 的卡片 / 按钮 / 对话框画刷），
///   页面里的卡片、按钮、开关等通过 DynamicResource 自动换装。
/// • 氛围层快照：主窗口背后的柔和渐变色斑渲染成一张半分辨率位图（只在窗口尺寸 / 主题变化时重渲），
///   玻璃表面用它做「背后内容」来折射——不用 VisualBrush 实时取样，静止时零开销。
/// </summary>
public static class GlassFx
{
    public static bool Enabled
    {
        get
        {
            try { return AppSettings.Current.UiEffects != "simple" && !SystemParameters.HighContrast; }
            catch { return true; }
        }
    }

    public static bool MotionOn => Enabled && Motion.Enabled;

    public static bool ShaderOn
    {
        get
        {
            if (!Enabled) return false;
            try { if (SystemParameters.IsRemoteSession) return false; } catch { }
            return GlassRefractionEffect.Available;
        }
    }

    public static bool IsDark => GlassBackdrop.IsDarkTheme();

    /// <summary>玻璃开关、深浅色、窗口材质、着色器可用性任何一项变化后触发。</summary>
    public static event Action? Changed;

    /// <summary>氛围层快照更新后触发。</summary>
    public static event Action? SnapshotChanged;

    /// <summary>氛围层（主窗口最底层的渐变色斑）。</summary>
    public static FrameworkElement? Ambience { get; private set; }

    /// <summary>氛围层的半分辨率快照（DIP 尺寸与氛围层相同）。</summary>
    public static BitmapSource? Snapshot { get; private set; }

    private static DispatcherTimer? _snapTimer;
    private static bool _wired;

    public static void Initialize()
    {
        if (_wired) return;
        _wired = true;
        GlassRefractionEffect.Failed += () => { Apply(); };
        GlassBackdrop.Changed += Apply;
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
                Application.Current?.Dispatcher.BeginInvoke(Apply);
        };
    }

    public static void AttachAmbience(FrameworkElement ambience)
    {
        Ambience = ambience;
        ambience.SizeChanged += (_, _) => ScheduleSnapshot();
        ambience.Loaded += (_, _) => ScheduleSnapshot();
    }

    /// <summary>窗口尺寸 / 主题变化后 250ms 重渲一次快照（拖动缩放过程中不渲染）。</summary>
    public static void ScheduleSnapshot()
    {
        if (Ambience == null) return;
        _snapTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _snapTimer.Stop();
        _snapTimer.Tick -= OnSnapTick;
        _snapTimer.Tick += OnSnapTick;
        _snapTimer.Start();
    }

    private static void OnSnapTick(object? sender, EventArgs e)
    {
        _snapTimer?.Stop();
        TakeSnapshot();
    }

    private static void TakeSnapshot()
    {
        var a = Ambience;
        if (a == null || !Enabled || a.ActualWidth < 4 || a.ActualHeight < 4 || a.Visibility != Visibility.Visible)
        {
            if (Snapshot != null) { Snapshot = null; SnapshotChanged?.Invoke(); }
            return;
        }
        try
        {
            const double scale = 0.5; // 半分辨率：渐变本来就柔和，省一半显存
            var w = Math.Max(1, (int)Math.Ceiling(a.ActualWidth * scale));
            var h = Math.Max(1, (int)Math.Ceiling(a.ActualHeight * scale));
            var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(a);
            rtb.Freeze();
            Snapshot = rtb;
        }
        catch (Exception e)
        {
            Logger.Warn("玻璃背景快照失败：" + e.Message);
            Snapshot = null;
        }
        SnapshotChanged?.Invoke();
    }

    // ───────────────────────── 主题资源 ─────────────────────────

    private static readonly string[] WpfUiOverrides =
    {
        "CardBackground", "CardBackgroundPointerOver", "CardBackgroundPressed", "CardBorderBrush",
        "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
        "ContentDialogBackground", "ContentDialogBorderBrush", "ContentDialogSmokeFill", "ContentDialogTopOverlay",
        "FlyoutBackground", "FlyoutBorderBrush", "HeaderBrush",
    };

    /// <summary>按当前模式写入全部玻璃资源；切换主题 / 界面效果 / 窗口材质后调用。</summary>
    public static void Apply()
    {
        var app = Application.Current;
        if (app == null) return;
        try
        {
            var r = app.Resources;
            var dark = IsDark;
            var on = Enabled;
            var translucent = GlassBackdrop.IsTranslucent;

            // v1.9.1 数字角标：柔和珊瑚红 + 与背景分离的描边（两种界面效果都用）
            r["BadgeFill"] = Solid(dark ? "#FFF2555A" : "#FFE5484D");
            r["BadgeRing"] = Solid(dark ? "#FF1B2130" : "#FFFFFFFF");

            // 隐式样式：玻璃开关 / 复选框 / 滑块（简洁模式移除，回到 WPF-UI 默认）
            SetImplicit(r, typeof(Wpf.Ui.Controls.ToggleSwitch), on ? "GlassToggleSwitch" : null);
            SetImplicit(r, typeof(CheckBox), on ? "GlassCheckBox" : null);
            SetImplicit(r, typeof(Slider), on ? "GlassSlider" : null);
            EnsurePressableButtons(r);

            if (!on)
            {
                foreach (var k in WpfUiOverrides) r.Remove(k);
                r["GlassCardFill"] = Find("CardBackgroundFillColorDefaultBrush");
                r["GlassCardStroke"] = Find("CardStrokeColorDefaultBrush");
                r["GlassFlyoutFill"] = Find("FlyoutBackground");
                r["SubNavSelectedFill"] = Find("BrandTintBrush");
                r["SubNavIndicatorBrush"] = Find("BrandBrush");
                r["HeaderBandFill"] = Find("HeaderBrush");
                r["GlassSidebarFill"] = Brushes.Transparent;
                r["GlassCapBrush"] = Brushes.Transparent;
                r["GlassRimBrush"] = Find("CardStrokeColorDefaultBrush");
                r["ModuleSelectedFill"] = new SolidColorBrush(C("#1AFFFFFF"));
                r["ModuleIndicatorBrush"] = Brushes.White;
                r["AmbienceVisibility"] = Visibility.Collapsed;
                Changed?.Invoke();
                ScheduleSnapshot();
                return;
            }

            // 氛围层
            r["AmbienceVisibility"] = Visibility.Visible;
            r["AmbienceContentBase"] = Solid(dark ? (translucent ? "#EB0B1220" : "#FF0B1220") : (translucent ? "#F0EEF3FA" : "#FFEEF3FA"));
            r["AmbienceBlob1"] = Radial(dark ? "#5C2563EB" : "#3D2563EB");
            r["AmbienceBlob2"] = Radial(dark ? "#3D0EA5E9" : "#2E38BDF8");
            r["AmbienceBlob3"] = Radial(dark ? "#471D4ED8" : "#2960A5FA");
            var headerA = translucent ? (dark ? "D6" : "DE") : "FF";
            var header = Linear(new Point(0, 0), new Point(1, 1),
                (0, dark ? $"#{headerA}163A9E" : $"#{headerA}1B45C9"),
                (0.55, dark ? $"#{headerA}1E4FD0" : $"#{headerA}2563EB"),
                (1, dark ? $"#{headerA}2F63DA" : $"#{headerA}3D7BF5"));
            r["AmbienceHeader"] = header;
            r["HeaderBandFill"] = Brushes.Transparent; // 顶部色带由氛围层画（快照里也有它，模块透镜才有东西可折射）
            r["HeaderBrush"] = header;

            // 卡片：磨砂玻璃（正文所在，底要够不透明：浅色 78%，深色 72%）+ 1px 渐变描边
            r["GlassCardFill"] = Solid(dark ? "#B81A2232" : "#C7FFFFFF");
            r["GlassCardStroke"] = Linear(new Point(0, 0), new Point(1, 1),
                (0, dark ? "#4DFFFFFF" : "#FFFFFFFF"), (0.45, dark ? "#14FFFFFF" : "#8CFFFFFF"), (1, dark ? "#29FFFFFF" : "#33475569"));
            r["CardBackground"] = r["GlassCardFill"];
            r["CardBackgroundPointerOver"] = Solid(dark ? "#C7232C3E" : "#DEFFFFFF");
            r["CardBackgroundPressed"] = Solid(dark ? "#A6161C28" : "#B3FFFFFF");
            r["CardBorderBrush"] = r["GlassCardStroke"];

            // 玻璃表面（GlassSurface）的各层
            r["GlassTintClear"] = Solid(dark ? "#29FFFFFF" : "#59FFFFFF");
            r["GlassTintFrosted"] = Solid(dark ? "#BD1A2232" : "#C9FFFFFF");
            r["GlassTintOnBrand"] = Solid("#2EFFFFFF");
            r["GlassSheenBrush"] = Linear(new Point(0, 0), new Point(0, 1), (0, dark ? "#29FFFFFF" : "#73FFFFFF"), (0.5, "#00FFFFFF"));
            r["GlassRimBrush"] = Linear(new Point(0, 0), new Point(1, 1),
                (0, dark ? "#73FFFFFF" : "#FFFFFFFF"), (0.5, dark ? "#1AFFFFFF" : "#66FFFFFF"), (1, dark ? "#40FFFFFF" : "#A6FFFFFF"));
            r["GlassRimOnBrand"] = Linear(new Point(0, 0), new Point(1, 1), (0, "#B3FFFFFF"), (0.5, "#33FFFFFF"), (1, "#66FFFFFF"));
            r["GlassEdgeBrush"] = Linear(new Point(0, 0), new Point(1, 1),
                (0, dark ? "#38FFFFFF" : "#80FFFFFF"), (0.5, "#00FFFFFF"), (1, dark ? "#1FFFFFFF" : "#4DFFFFFF"));
            r["GlassShadowColor"] = dark ? Color.FromArgb(0xFF, 0, 0, 0) : Color.FromRgb(0x1E, 0x3A, 0x8A);
            r["GlassShadowOpacity"] = dark ? 0.42 : 0.16;

            // 弹出层（搜索结果、Toast、对话框）：分层窗口拿不到系统背景，用高不透明度磨砂底保证文字清晰
            r["GlassFlyoutFill"] = Solid(dark ? "#F2161D2B" : "#F2F8FAFD");
            r["FlyoutBackground"] = r["GlassFlyoutFill"];
            r["FlyoutBorderBrush"] = r["GlassRimBrush"];
            r["ContentDialogBackground"] = Solid(dark ? "#F51A2232" : "#F7F8FAFD");
            r["ContentDialogBorderBrush"] = r["GlassRimBrush"];
            r["ContentDialogTopOverlay"] = Solid(dark ? "#14FFFFFF" : "#80FFFFFF");
            r["ContentDialogSmokeFill"] = Solid(dark ? "#8C000000" : "#590F172A");

            // 普通按钮（Secondary）：半透明玻璃
            r["ButtonBackground"] = Solid(dark ? "#2EFFFFFF" : "#B3FFFFFF");
            r["ButtonBackgroundPointerOver"] = Solid(dark ? "#40FFFFFF" : "#E6FFFFFF");
            r["ButtonBackgroundPressed"] = Solid(dark ? "#1FFFFFFF" : "#8CFFFFFF");

            // 开关 / 复选框 / 滑块
            r["GlassControlFill"] = Solid(dark ? "#1FFFFFFF" : "#B3FFFFFF");
            r["GlassControlStroke"] = Solid(dark ? "#4DFFFFFF" : "#59475569");
            r["GlassTrackOff"] = Solid(dark ? "#33FFFFFF" : "#2E0F172A");
            r["GlassKnobBrush"] = Linear(new Point(0, 0), new Point(0, 1), (0, dark ? "#FFF1F5F9" : "#FFFFFFFF"), (1, dark ? "#FFCBD5E1" : "#FFF1F5F9"));
            r["GlassKnobRim"] = Linear(new Point(0, 0), new Point(0, 1), (0, "#00000000"), (1, dark ? "#66000000" : "#330F172A"));
            r["GlassLensFill"] = Solid(dark ? "#33FFFFFF" : "#40FFFFFF");
            r["GlassCapBrush"] = Linear(new Point(0, 0), new Point(0, 1), (0, dark ? "#26FFFFFF" : "#8CFFFFFF"), (0.55, "#00FFFFFF"));

            // 侧栏：一层很淡的玻璃（不放正文以外的大段文字，底已足够）
            r["GlassSidebarFill"] = Solid(dark ? "#0FFFFFFF" : "#4DFFFFFF");
            // 顶部模块：选中底色与指示条交给滑动的玻璃透镜
            r["ModuleSelectedFill"] = Brushes.Transparent;
            r["ModuleIndicatorBrush"] = Brushes.Transparent;
            // 二级导航：选中底色交给滑动的玻璃透镜
            r["SubNavSelectedFill"] = Brushes.Transparent;
            r["SubNavIndicatorBrush"] = Brushes.Transparent;
        }
        catch (Exception e)
        {
            Logger.Warn("应用液态玻璃资源失败：" + e.Message);
        }
        Changed?.Invoke();
        ScheduleSnapshot();
    }

    private static void SetImplicit(ResourceDictionary r, Type type, string? styleKey)
    {
        try
        {
            if (styleKey == null) { r.Remove(type); return; }
            if (Application.Current.TryFindResource(styleKey) is Style s) r[type] = s;
        }
        catch (Exception e) { Logger.Warn($"设置 {type.Name} 样式失败：" + e.Message); }
    }

    private static Style? _uiButtonBase;

    /// <summary>所有 WPF-UI 按钮加上「按下弹簧缩放」（基于 WPF-UI 原样式，只多一个附加属性；动效开关在运行时判断）。</summary>
    private static void EnsurePressableButtons(ResourceDictionary r)
    {
        try
        {
            if (r.Contains(typeof(Wpf.Ui.Controls.Button))) return;
            _uiButtonBase ??= Application.Current.TryFindResource(typeof(Wpf.Ui.Controls.Button)) as Style;
            if (_uiButtonBase == null) return;
            var s = new Style(typeof(Wpf.Ui.Controls.Button), _uiButtonBase);
            s.Setters.Add(new Setter(GlassInteraction.PressProperty, true));
            r[typeof(Wpf.Ui.Controls.Button)] = s;
        }
        catch (Exception e) { Logger.Warn("按钮按压动效样式失败：" + e.Message); }
    }

    private static object? Find(string key) => Application.Current.TryFindResource(key);

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush Solid(string hex)
    {
        var b = new SolidColorBrush(C(hex));
        b.Freeze();
        return b;
    }

    private static RadialGradientBrush Radial(string hex)
    {
        var c = C(hex);
        var b = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush Linear(Point start, Point end, params (double Offset, string Hex)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (o, h) in stops) b.GradientStops.Add(new GradientStop(C(h), o));
        b.Freeze();
        return b;
    }
}
