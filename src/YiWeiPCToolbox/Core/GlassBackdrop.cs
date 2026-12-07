using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.9.0 窗口背景材质（液态玻璃的「背景模糊」部分）。
/// • Windows 11（22000+）：交给 WPF-UI，用 DWM 系统背景 DWMWA_SYSTEMBACKDROP_TYPE（云母 / 亚克力，按设置）。
/// • Windows 10：SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND（亚克力模糊）。Win10 拖动 / 缩放窗口时亚克力会卡顿，
///   所以 WM_ENTERSIZEMOVE 时临时降级为普通模糊（ACCENT_ENABLE_BLURBEHIND），WM_EXITSIZEMOVE 后恢复。
/// • 自动退回不透明：系统「透明效果」关闭、节能模式（省电模式）、远程桌面、高对比度、显卡只能软件渲染、界面效果选了「简洁」。
/// 窗口里的「氛围层」（柔和渐变色斑）由 <see cref="IsTranslucent"/> 决定透明度：透明时让模糊透出来，不透明时整窗铺满。
/// </summary>
public static class GlassBackdrop
{
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private const int WM_DWMCOMPOSITIONCHANGED = 0x031E;

    private static FluentWindow? _window;
    private static HwndSource? _source;
    private static bool _win10AccentOn;
    private static bool _moving;
    private static bool _hooked;

    /// <summary>Windows 11（内部版本 22000 及以上）。</summary>
    public static bool IsWin11 => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>当前窗口是否真的透出系统背景（模糊 / 云母）。</summary>
    public static bool IsTranslucent { get; private set; }

    /// <summary>设置页显示的状态说明（便于真机排查）。</summary>
    public static string StatusText { get; private set; } = "未应用";

    /// <summary>材质状态改变（透明 ↔ 不透明）时触发，在界面线程上。</summary>
    public static event Action? Changed;

    /// <summary>不能透明的原因；为空表示可以。</summary>
    public static string? BlockReason()
    {
        try
        {
            if (AppSettings.Current.UiEffects == "simple") return null; // 简洁模式不走这里（沿用 v1.8 行为）
            if (SystemParameters.HighContrast) return "高对比度模式";
            if (SystemParameters.IsRemoteSession) return "远程桌面会话";
            if (!SystemTransparencyEnabled()) return "系统「透明效果」已关闭";
            if (EnergySaverOn()) return "节能模式已开启";
            if ((RenderCapability.Tier >> 16) < 2) return "显卡只能软件渲染";
            if (AppSettings.Current.Backdrop == "none") return "窗口背景材质选了「无（纯色）」";
        }
        catch { }
        return null;
    }

    /// <summary>给 WPF-UI 用的背景材质：只有 Win11、玻璃模式且允许透明时才是云母 / 亚克力，否则 None（不透明）。</summary>
    public static WindowBackdropType WpfUiBackdrop
    {
        get
        {
            var setting = AppSettings.Current.Backdrop switch
            {
                "acrylic" => WindowBackdropType.Acrylic,
                "tabbed" => WindowBackdropType.Tabbed,
                "none" => WindowBackdropType.None,
                _ => WindowBackdropType.Mica,
            };
            if (AppSettings.Current.UiEffects == "simple") return setting; // 简洁：与 v1.8 完全一致
            if (!IsWin11) return WindowBackdropType.None;                   // Win10 由本类自己处理
            return BlockReason() == null ? setting : WindowBackdropType.None;
        }
    }

    public static void Attach(FluentWindow window)
    {
        _window = window;
        window.SourceInitialized += (_, _) =>
        {
            _source = PresentationSource.FromVisual(window) as HwndSource;
            _source?.AddHook(WndProc);
            Apply();
        };
        if (_hooked) return;
        _hooked = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility)
                Later();
        };
        SystemEvents.PowerModeChanged += (_, _) => Later();
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.RemoteConnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.SessionUnlock)
                Later();
        };
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.IsRemoteSession)) Later();
        };
    }

    private static void Later()
    {
        try { Application.Current?.Dispatcher.BeginInvoke(Apply); } catch { }
    }

    /// <summary>按当前设置与系统状态重新应用窗口材质。主题切换、设置修改、系统状态变化后都会调用。</summary>
    public static void Apply()
    {
        var w = _window;
        if (w == null) return;
        try
        {
            var simple = AppSettings.Current.UiEffects == "simple";
            var reason = BlockReason();
            var wasTranslucent = IsTranslucent;

            if (simple)
            {
                SetWin10Accent(false);
                w.WindowBackdropType = WpfUiBackdrop;
                IsTranslucent = false;
                StatusText = "简洁模式：沿用系统默认窗口背景";
            }
            else if (IsWin11)
            {
                SetWin10Accent(false);
                w.WindowBackdropType = WpfUiBackdrop;
                IsTranslucent = reason == null;
                StatusText = reason == null
                    ? "Windows 11 系统背景：" + (AppSettings.Current.Backdrop switch { "acrylic" => "亚克力", "tabbed" => "云母 Alt", _ => "云母" })
                    : "不透明（" + reason + "）";
            }
            else
            {
                w.WindowBackdropType = WindowBackdropType.None;
                var ok = reason == null && SetWin10Accent(true);
                IsTranslucent = ok;
                StatusText = ok ? "Windows 10 亚克力模糊（拖动窗口时临时改为普通模糊）"
                    : "不透明（" + (reason ?? "系统不支持亚克力模糊") + "）";
                if (ok)
                {
                    w.Background = Brushes.Transparent;
                    if (_source?.CompositionTarget != null) _source.CompositionTarget.BackgroundColor = Colors.Transparent;
                }
                else
                {
                    w.SetResourceReference(Window.BackgroundProperty, "ApplicationBackgroundBrush");
                }
            }
            if (wasTranslucent != IsTranslucent) Changed?.Invoke();
        }
        catch (Exception e)
        {
            Logger.Warn("应用窗口背景材质失败：" + e.Message);
            IsTranslucent = false;
            StatusText = "不透明（应用失败）";
            Changed?.Invoke();
        }
    }

    // ───────────── Windows 10 亚克力 ─────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor; // AABBGGRR
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute; // WCA_ACCENT_POLICY = 19
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    private const int ACCENT_DISABLED = 0;
    private const int ACCENT_ENABLE_BLURBEHIND = 3;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    private static bool SetWin10Accent(bool on)
    {
        if (IsWin11) return false;
        var hwnd = _source?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero) return false;
        if (!on && !_win10AccentOn) return true;
        try
        {
            if (on)
            {
                var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                DwmExtendFrameIntoClientArea(hwnd, ref m);
            }
            // 亚克力叠色：浅色 = 冷白，深色 = 深蓝灰；亚克力要求 alpha ≥ 1
            var dark = IsDarkTheme();
            uint tint = dark ? 0x99201812u : 0x80FBF6F2u; // AABBGGRR：深色 #121820 60%，浅色 #F2F6FB 50%
            var state = !on ? ACCENT_DISABLED : _moving ? ACCENT_ENABLE_BLURBEHIND : ACCENT_ENABLE_ACRYLICBLURBEHIND;
            var ok = SetAccent(hwnd, state, state == ACCENT_DISABLED ? 0 : 2, tint);
            _win10AccentOn = on && ok;
            return ok;
        }
        catch (Exception e)
        {
            Logger.Warn("Windows 10 亚克力设置失败：" + e.Message);
            _win10AccentOn = false;
            return false;
        }
    }

    private static bool SetAccent(IntPtr hwnd, int state, int flags, uint color)
    {
        var accent = new AccentPolicy { AccentState = state, AccentFlags = flags, GradientColor = color };
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                _moving = true;
                if (_win10AccentOn) SetAccent(hwnd, ACCENT_ENABLE_BLURBEHIND, 2, IsDarkTheme() ? 0x99201812u : 0x80FBF6F2u);
                break;
            case WM_EXITSIZEMOVE:
                _moving = false;
                if (_win10AccentOn) SetAccent(hwnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, 2, IsDarkTheme() ? 0x99201812u : 0x80FBF6F2u);
                break;
            case WM_DWMCOMPOSITIONCHANGED:
                Later();
                break;
        }
        return IntPtr.Zero;
    }

    // ───────────── 系统状态读取 ─────────────

    public static bool IsDarkTheme()
    {
        try { return Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Dark; }
        catch { return false; }
    }

    /// <summary>设置 → 个性化 → 颜色 →「透明效果」（HKCU\…\Themes\Personalize\EnableTransparency，缺省视为开启）。</summary>
    public static bool SystemTransparencyEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch { return true; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    /// <summary>节能模式 / 省电模式（GetSystemPowerStatus 的 SystemStatusFlag = 1）。</summary>
    public static bool EnergySaverOn()
    {
        try { return GetSystemPowerStatus(out var s) && s.SystemStatusFlag == 1; }
        catch { return false; }
    }
}
