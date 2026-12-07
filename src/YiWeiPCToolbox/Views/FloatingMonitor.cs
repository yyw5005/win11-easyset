using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views;

/// <summary>
/// 桌面悬浮监控（v1.7.0 由「悬浮网速窗」合并扩展而来）：置顶小窗口，每秒刷新一次。
/// 三种显示内容：只看网速 / 网速 + CPU + 内存 / 完整（再加 GPU 与内存用量）。全部为真实采样，读不到就写「无法读取」。
/// 可拖动、可锁定位置、可调透明度；双击打开主界面；右键菜单切换。只在本程序运行期间显示，设置保存在 settings.json。
/// </summary>
public sealed class FloatingMonitor : Window
{
    private static FloatingMonitor? _instance;
    public static bool IsOpen => _instance != null;

    private readonly SystemInfoService _info = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _down = Line();
    private readonly TextBlock _up = Line();
    private readonly TextBlock _cpu = Line();
    private readonly TextBlock _mem = Line();
    private readonly TextBlock _gpu = Line();
    private readonly TextBlock _memUsed = Line();
    private readonly StackPanel _col2 = new();
    private readonly StackPanel _col3 = new();
    private readonly Border _card;

    public static readonly (string Key, string Text)[] Modes =
    {
        ("net", "只看网速"),
        ("standard", "网速 + CPU + 内存"),
        ("full", "完整（再加 GPU 与内存用量）"),
    };

    /// <summary>按设置开关显示或关闭悬浮窗。</summary>
    public static void SetEnabled(bool on)
    {
        AppSettings.Current.FloatingMonitor = on;
        AppSettings.Current.Save();
        if (on) { _instance ??= new FloatingMonitor(); _instance.Show(); }
        else { _instance?.Close(); _instance = null; }
    }

    /// <summary>切换显示内容（net / standard / full）；悬浮窗开着就立即生效。</summary>
    public static void SetMode(string mode)
    {
        if (!Modes.Any(m => m.Key == mode)) mode = "standard";
        AppSettings.Current.FloatingMode = mode;
        AppSettings.Current.Save();
        _instance?.ApplyLayout();
    }

    /// <summary>程序启动时调用：设置里开着就显示。</summary>
    public static void RestoreIfEnabled()
    {
        if (!AppSettings.Current.FloatingMonitor) return;
        try { _instance = new FloatingMonitor(); _instance.Show(); }
        catch (Exception e) { Logger.Warn("显示悬浮窗失败：" + e.Message); }
    }

    private static TextBlock Line() => new()
    {
        FontSize = Fs.Caption, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),
        Margin = new Thickness(0, 1, 0, 1), MinWidth = 72,
    };

    private FloatingMonitor()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "一维PC工具箱 · 悬浮监控";
        // 等宽数字，数值跳动时宽度不抖
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        System.Windows.Documents.Typography.SetNumeralAlignment(this, FontNumeralAlignment.Tabular);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var col1 = new StackPanel();
        col1.Children.Add(_down);
        col1.Children.Add(_up);
        _col2.Margin = new Thickness(12, 0, 0, 0);
        _col2.Children.Add(_cpu);
        _col2.Children.Add(_mem);
        _col3.Margin = new Thickness(12, 0, 0, 0);
        _col3.Children.Add(_gpu);
        _col3.Children.Add(_memUsed);
        row.Children.Add(col1);
        row.Children.Add(_col2);
        row.Children.Add(_col3);
        _card = new Border
        {
            Child = row,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1D, 0x4E, 0xD8)), // 品牌蓝，85% 不透明
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
        };
        Content = _card;

        var s = AppSettings.Current;
        Opacity = Math.Clamp(s.FloatingOpacity, 0.4, 1.0);
        // v1.8.0 修复：以前只和主屏工作区比较，放在副屏上的悬浮窗每次启动都被判为「出界」跳回主屏。
        // 现在先按整个虚拟屏幕（所有显示器）判断，显示后再用 MonitorFromWindow 确认确实落在某块显示器上；
        // 只有那块显示器被拔掉时才回到主屏右下角。
        var vx = SystemParameters.VirtualScreenLeft;
        var vy = SystemParameters.VirtualScreenTop;
        var vw = SystemParameters.VirtualScreenWidth;
        var vh = SystemParameters.VirtualScreenHeight;
        if (s.FloatingX is { } x && s.FloatingY is { } y && !double.IsNaN(x) && !double.IsNaN(y)
            && x >= vx - 50 && x <= vx + vw - 40 && y >= vy - 10 && y <= vy + vh - 20)
        {
            Left = x; Top = y;
        }
        else MoveToDefault();
        Loaded += (_, _) => EnsureOnScreen();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { TrayIcon.ShowMainWindow(); return; }
            if (AppSettings.Current.FloatingLocked) return;
            try { DragMove(); } catch { }
            AppSettings.Current.FloatingX = Left;
            AppSettings.Current.FloatingY = Top;
            AppSettings.Current.Save();
        };
        ContextMenuOpening += (_, _) => ContextMenu = BuildMenu();
        ContextMenu = BuildMenu();
        ApplyLayout();

        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { Tick(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); _info.Dispose(); if (_instance == this) _instance = null; };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    private void MoveToDefault()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - 300;
        Top = wa.Bottom - 80;
    }

    /// <summary>窗口显示后确认它确实落在某块显示器上（MONITOR_DEFAULTTONULL）；不在任何显示器上才挪回主屏。</summary>
    private void EnsureOnScreen()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && MonitorFromWindow(hwnd, 0) == IntPtr.Zero)
            {
                MoveToDefault();
                Logger.Info("悬浮监控原来所在的显示器已不存在，已移回主屏幕右下角");
            }
        }
        catch { }
    }

    private ContextMenu BuildMenu()
    {
        var s = AppSettings.Current;
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "打开主界面" };
        open.Click += (_, _) => TrayIcon.ShowMainWindow();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());
        var show = new MenuItem { Header = "显示内容" };
        foreach (var (key, text) in Modes)
        {
            var mi = new MenuItem { Header = text, IsCheckable = true, IsChecked = s.FloatingMode == key };
            mi.Click += (_, _) => SetMode(key);
            show.Items.Add(mi);
        }
        menu.Items.Add(show);
        var opacity = new MenuItem { Header = "不透明度" };
        foreach (var v in new[] { 1.0, 0.85, 0.7, 0.55 })
        {
            var mi = new MenuItem { Header = $"{v * 100:0}%", IsCheckable = true, IsChecked = Math.Abs(s.FloatingOpacity - v) < 0.01 };
            mi.Click += (_, _) => { AppSettings.Current.FloatingOpacity = v; AppSettings.Current.Save(); Opacity = v; };
            opacity.Items.Add(mi);
        }
        menu.Items.Add(opacity);
        var lockItem = new MenuItem { Header = "锁定位置", IsCheckable = true, IsChecked = s.FloatingLocked };
        lockItem.Click += (_, _) => { AppSettings.Current.FloatingLocked = !AppSettings.Current.FloatingLocked; AppSettings.Current.Save(); ApplyLayout(); };
        menu.Items.Add(lockItem);
        menu.Items.Add(new Separator());
        var close = new MenuItem { Header = "关闭悬浮监控" };
        close.Click += (_, _) => SetEnabled(false);
        menu.Items.Add(close);
        return menu;
    }

    private void ApplyLayout()
    {
        var mode = AppSettings.Current.FloatingMode;
        _col2.Visibility = mode == "net" ? Visibility.Collapsed : Visibility.Visible;
        _col3.Visibility = mode == "full" ? Visibility.Visible : Visibility.Collapsed;
        var locked = AppSettings.Current.FloatingLocked;
        _card.Cursor = locked ? Cursors.Arrow : Cursors.SizeAll;
        _card.ToolTip = (locked ? "位置已锁定" : "拖动可移动位置") + " · 双击打开主界面 · 右键切换显示内容";
        Tick();
    }

    private static string Speed(double bps) => bps switch
    {
        >= 1024 * 1024 => $"{bps / 1048576:0.0} MB/s",
        >= 1024 => $"{bps / 1024:0} KB/s",
        _ => $"{bps:0} B/s",
    };

    private void Tick()
    {
        LiveSample s;
        try { s = _info.Sample(); }
        catch
        {
            _down.Text = "↓ 无法读取";
            _up.Text = "↑ 无法读取";
            _cpu.Text = "CPU 无法读取";
            _mem.Text = "内存 无法读取";
            _gpu.Text = "GPU 无法读取";
            _memUsed.Text = "";
            return;
        }
        _down.Text = "↓ " + Speed(s.NetDownBps);
        _up.Text = "↑ " + Speed(s.NetUpBps);
        _cpu.Text = $"CPU {s.Cpu:0}%";
        _mem.Text = $"内存 {s.Memory:0}%";
        _gpu.Text = s.Gpu is { } g ? $"GPU {g:0}%" : _info.GpuUnavailable ? "GPU 无法读取" : "GPU 读取中…";
        _memUsed.Text = s.MemTotal > 0 ? $"{s.MemUsed / 1073741824.0:0.0}/{s.MemTotal / 1073741824.0:0} GB" : "内存 无法读取";
    }
}
