using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views;

/// <summary>
/// 桌面悬浮网速窗：置顶的小窗口，每秒显示一次实时上传 / 下载速度、CPU 和内存占用（与首页同一套真实采样）。
/// 可拖动，位置会记住；右键菜单可打开主界面或关闭。只在本程序运行期间显示，开关保存在设置里。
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

    /// <summary>按设置开关显示或关闭悬浮窗。</summary>
    public static void SetEnabled(bool on)
    {
        AppSettings.Current.FloatingMonitor = on;
        AppSettings.Current.Save();
        if (on) { _instance ??= new FloatingMonitor(); _instance.Show(); }
        else { _instance?.Close(); _instance = null; }
    }

    /// <summary>程序启动时调用：设置里开着就显示。</summary>
    public static void RestoreIfEnabled()
    {
        if (!AppSettings.Current.FloatingMonitor) return;
        try { _instance = new FloatingMonitor(); _instance.Show(); }
        catch (Exception e) { Logger.Warn("显示悬浮窗失败：" + e.Message); }
    }

    private static TextBlock Line() => new() { FontSize = 12, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"), Margin = new Thickness(0, 1, 0, 1) };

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
        Title = "一维PC工具箱 · 悬浮窗";

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(_down);
        left.Children.Add(_up);
        var right = new StackPanel();
        right.Children.Add(_cpu);
        right.Children.Add(_mem);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        Content = new Border
        {
            Child = g,
            Padding = new Thickness(12, 6, 12, 6),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1D, 0x4E, 0xD8)), // 品牌蓝，85% 不透明
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.SizeAll,
            ToolTip = "拖动可移动位置 · 双击打开主界面 · 右键更多",
        };

        var s = AppSettings.Current;
        var wa = SystemParameters.WorkArea;
        if (s.FloatingX is { } x && s.FloatingY is { } y && x >= wa.Left - 50 && x <= wa.Right - 40 && y >= wa.Top - 10 && y <= wa.Bottom - 20)
        {
            Left = x; Top = y;
        }
        else { Left = wa.Right - 240; Top = wa.Bottom - 80; }

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { TrayIcon.ShowMainWindow(); return; }
            try { DragMove(); } catch { }
            AppSettings.Current.FloatingX = Left;
            AppSettings.Current.FloatingY = Top;
            AppSettings.Current.Save();
        };
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "打开主界面" };
        open.Click += (_, _) => TrayIcon.ShowMainWindow();
        var close = new MenuItem { Header = "关闭悬浮窗" };
        close.Click += (_, _) => SetEnabled(false);
        menu.Items.Add(open);
        menu.Items.Add(close);
        ContextMenu = menu;

        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { Tick(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); _info.Dispose(); if (_instance == this) _instance = null; };
    }

    private static string Speed(double bps) => bps switch
    {
        >= 1024 * 1024 => $"{bps / 1048576:0.0} MB/s",
        >= 1024 => $"{bps / 1024:0} KB/s",
        _ => $"{bps:0} B/s",
    };

    private void Tick()
    {
        try
        {
            var s = _info.Sample();
            _down.Text = "↓ " + Speed(s.NetDownBps);
            _up.Text = "↑ " + Speed(s.NetUpBps);
            _cpu.Text = $"CPU {s.Cpu:0}%";
            _mem.Text = $"内存 {s.Memory:0}%";
        }
        catch
        {
            _down.Text = "↓ 无法读取";
            _up.Text = "↑ 无法读取";
        }
    }
}
