using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

/// <summary>任务栏效果模式。</summary>
public enum TaskbarMode { Default, Clear, Acrylic, Blur, Tinted }

/// <summary>
/// 任务栏透明（自行实现）：对 Shell_TrayWnd 与 Shell_SecondaryTrayWnd（多显示器）调用 SetWindowCompositionAttribute 设置 ACCENT_POLICY。
/// 资源管理器会在很多时机重置任务栏外观，所以本程序需要保持运行（可最小化到托盘），定时重新应用，
/// 并在资源管理器重启（收到 TaskbarCreated 广播消息）时立即重新应用。
/// 注意：Windows 11 22H2 及以后的新任务栏由 XAML 绘制，此方式可能只对部分区域生效或完全无效。
/// </summary>
public static class TaskbarService
{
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
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_DISABLED = 0, ACCENT_ENABLE_TRANSPARENTGRADIENT = 2, ACCENT_ENABLE_BLURBEHIND = 3, ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string msg);

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private static HwndSource? _watcher;
    private static uint _taskbarCreated;

    public static bool IsRunning => Timer.IsEnabled;

    public static string ModeText(TaskbarMode m) => m switch
    {
        TaskbarMode.Clear => "全透明",
        TaskbarMode.Acrylic => "亚克力模糊",
        TaskbarMode.Blur => "毛玻璃",
        TaskbarMode.Tinted => "纯色 + 透明度",
        _ => "系统默认",
    };

    private static IEnumerable<IntPtr> TaskbarWindows()
    {
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        var h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return h;
    }

    /// <summary>对所有任务栏窗口应用一次。返回处理的窗口数。</summary>
    public static int ApplyOnce(TaskbarMode mode, uint argb)
    {
        var a = (argb >> 24) & 0xFF;
        var r = (argb >> 16) & 0xFF;
        var g = (argb >> 8) & 0xFF;
        var b = argb & 0xFF;
        var abgr = (a << 24) | (b << 16) | (g << 8) | r;
        var policy = mode switch
        {
            TaskbarMode.Clear => new AccentPolicy { AccentState = ACCENT_ENABLE_TRANSPARENTGRADIENT, AccentFlags = 2, GradientColor = 0 },
            TaskbarMode.Acrylic => new AccentPolicy { AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND, AccentFlags = 2, GradientColor = abgr == 0 ? 0x01000000 : abgr },
            TaskbarMode.Blur => new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND, AccentFlags = 0 },
            TaskbarMode.Tinted => new AccentPolicy { AccentState = ACCENT_ENABLE_TRANSPARENTGRADIENT, AccentFlags = 2, GradientColor = abgr },
            _ => new AccentPolicy { AccentState = ACCENT_DISABLED },
        };
        var n = 0;
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            foreach (var hwnd in TaskbarWindows())
            {
                SetWindowCompositionAttribute(hwnd, ref data);
                n++;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return n;
    }

    /// <summary>按程序设置启动（或停止）持续应用。</summary>
    public static void Start()
    {
        var s = AppSettings.Current;
        var mode = Enum.TryParse<TaskbarMode>(s.TaskbarMode, true, out var m) ? m : TaskbarMode.Default;
        if (mode == TaskbarMode.Default)
        {
            Stop();
            return;
        }
        EnsureWatcher();
        ApplyOnce(mode, s.TaskbarColor);
        if (!Timer.IsEnabled)
        {
            Timer.Tick -= OnTick;
            Timer.Tick += OnTick;
            Timer.Start();
        }
        Logger.Info($"任务栏效果：{ModeText(mode)}（保持本程序运行以维持效果）");
    }

    public static void Stop()
    {
        Timer.Stop();
        ApplyOnce(TaskbarMode.Default, 0);
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        var s = AppSettings.Current;
        if (Enum.TryParse<TaskbarMode>(s.TaskbarMode, true, out var m) && m != TaskbarMode.Default) ApplyOnce(m, s.TaskbarColor);
    }

    /// <summary>隐藏的顶层窗口，用于接收资源管理器重启时广播的 TaskbarCreated 消息。</summary>
    private static void EnsureWatcher()
    {
        if (_watcher != null) return;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _watcher = new HwndSource(new HwndSourceParameters("YiWeiPCToolbox_TaskbarWatcher") { Width = 0, Height = 0, WindowStyle = 0 });
        _watcher.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
            {
                // 资源管理器刚重启，任务栏需要一点时间创建完成
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                t.Tick += (_, _) => { t.Stop(); OnTick(null, EventArgs.Empty); TrayIcon.Readd(); };
                t.Start();
            }
            return IntPtr.Zero;
        });
    }

    // ───────────── 开机自启（计划任务，最高权限） ─────────────

    public const string TaskFolder = AppInfo.AssetPrefix;
    public const string TaskName = @"\" + TaskFolder + @"\后台托盘启动";
    /// <summary>v1.1.0 ~ v1.2.0 使用的旧任务路径；v1.3.0 首次启动时迁移到新路径。</summary>
    public const string LegacyTaskName = @"\" + AppInfo.LegacyName + @"\后台托盘启动";

    /// <summary>
    /// 本程序需要管理员权限，普通的注册表 Run 启动项会被系统跳过，因此使用「登录时运行、最高权限」的计划任务，以 --tray 参数启动到托盘。
    /// </summary>
    public static async Task SetAutoStartAsync(bool on)
    {
        var schtasks = Path.Combine(ProcessRunner.System32, "schtasks.exe");
        if (on)
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? throw new FriendlyException("无法确定程序路径。");
            // 用 PowerShell 注册，才能去掉「运行超过 3 天自动停止」「使用电池时不启动」等默认限制
            var script = $$"""
                try {
                  $a = New-ScheduledTaskAction -Execute '{{exe.Replace("'", "''")}}' -Argument '--tray'
                  $t = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
                  $s = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
                  $p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -RunLevel Highest -LogonType Interactive
                  Register-ScheduledTask -TaskName '后台托盘启动' -TaskPath '\YiWeiPCToolbox\' -Action $a -Trigger $t -Settings $s -Principal $p -Force -ErrorAction Stop | Out-Null
                  'OK'
                } catch { 'ERR:' + $_.Exception.Message }
                """;
            var r = await ProcessRunner.PowerShellAsync(script, 60_000);
            if (!r.StdOut.Contains("OK")) throw new FriendlyException("创建开机启动任务失败：" + ProcessRunner.Shorten(r.StdOut.Trim() + r.StdErr));
            Logger.Success("已设置开机自动启动到托盘");
        }
        else
        {
            var r = await ProcessRunner.RunAsync(schtasks, $"/Delete /TN \"{TaskName}\" /F");
            if (!r.Ok && IsAutoStartEnabledSync()) throw new FriendlyException("删除开机启动任务失败：" + ProcessRunner.Shorten(r.Combined));
            Logger.Success("已取消开机自动启动");
        }
    }

    public static bool IsAutoStartEnabledSync() => TaskExists(TaskName);

    public static bool TaskExists(string taskName)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(ProcessRunner.System32, "schtasks.exe"), $"/Query /TN \"{taskName}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!;
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}

/// <summary>通知区域（托盘）图标：自行通过 Shell_NotifyIcon 实现，不依赖 WinForms。</summary>
public static class TrayIcon
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIIF_INFO = 1;
    private const int NIN_BALLOONUSERCLICK = 0x405;
    private const int WM_CALLBACK = 0x8000 + 77, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_LBUTTONDBLCLK = 0x203;

    private static HwndSource? _host;
    private static IntPtr _icon;
    private static bool _added;

    public static bool IsVisible => _added;

    public static void Show()
    {
        if (_added) return;
        if (_host == null)
        {
            _host = new HwndSource(new HwndSourceParameters("YiWeiPCToolbox_Tray") { Width = 0, Height = 0, WindowStyle = 0 });
            _host.AddHook(Hook);
        }
        if (_icon == IntPtr.Zero)
        {
            var large = new IntPtr[1];
            var exe = Environment.ProcessPath ?? "";
            if (File.Exists(exe) && NativeEx.ExtractIconEx(exe, 0, null, large, 1) > 0) _icon = large[0];
        }
        var d = Data();
        d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
    }

    public static void Hide()
    {
        if (!_added) return;
        var d = Data();
        Shell_NotifyIcon(NIM_DELETE, ref d);
        _added = false;
    }

    /// <summary>在托盘图标上弹出系统通知气泡（必要时先显示托盘图标）。点击气泡打开主界面。</summary>
    public static void Balloon(string title, string text)
    {
        try
        {
            Show();
            if (!_added) return;
            var d = Data();
            d.uFlags = NIF_INFO;
            d.szInfoTitle = title.Length > 63 ? title[..63] : title;
            d.szInfo = text.Length > 255 ? text[..255] : text;
            d.dwInfoFlags = NIIF_INFO;
            Shell_NotifyIcon(NIM_MODIFY, ref d);
        }
        catch (Exception e)
        {
            Logger.Warn("托盘通知失败：" + e.Message);
        }
    }

    /// <summary>资源管理器重启后需要重新添加图标。</summary>
    public static void Readd()
    {
        if (!_added) return;
        _added = false;
        Show();
    }

    private static NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _host?.Handle ?? IntPtr.Zero,
        uID = 1,
        uCallbackMessage = WM_CALLBACK,
        hIcon = _icon,
        szTip = TaskbarService.IsRunning ? "一维PC工具箱（任务栏效果运行中）" : "一维PC工具箱",
        szInfo = "",
        szInfoTitle = "",
    };

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != WM_CALLBACK) return IntPtr.Zero;
        var ev = (int)l & 0xFFFF;
        if (ev is WM_LBUTTONUP or WM_LBUTTONDBLCLK or NIN_BALLOONUSERCLICK) ShowMainWindow();
        else if (ev == WM_RBUTTONUP) ShowMenu(hwnd);
        handled = true;
        return IntPtr.Zero;
    }

    public static void ShowMainWindow()
    {
        var w = Application.Current?.MainWindow;
        if (w == null) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private static void ShowMenu(IntPtr hwnd)
    {
        SetForegroundWindow(hwnd);
        var menu = new System.Windows.Controls.ContextMenu();
        var open = new System.Windows.Controls.MenuItem { Header = "打开主界面" };
        open.Click += (_, _) => ShowMainWindow();
        var stop = new System.Windows.Controls.MenuItem { Header = "恢复默认任务栏" };
        stop.Click += (_, _) =>
        {
            AppSettings.Current.TaskbarMode = nameof(TaskbarMode.Default);
            AppSettings.Current.Save();
            TaskbarService.Stop();
        };
        var exit = new System.Windows.Controls.MenuItem { Header = "退出" };
        exit.Click += (_, _) => App.ExitApp();
        menu.Items.Add(open);
        menu.Items.Add(stop);
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(exit);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }
}
