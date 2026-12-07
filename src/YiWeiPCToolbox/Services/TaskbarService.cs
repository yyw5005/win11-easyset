using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// 任务栏透明（自行实现）的对外入口：读写设置、启动 / 停止后台引擎（<see cref="TaskbarEngine"/>）、开机自启。
/// 资源管理器会在很多时机重置任务栏外观，所以本程序需要保持运行（关闭主窗口会缩到托盘）。
/// 注意：Windows 11 22H2 及以后的新任务栏由 XAML 绘制，此方式可能只对部分区域生效或完全无效。
/// </summary>
public static class TaskbarService
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string msg);

    private static HwndSource? _watcher;
    private static uint _taskbarCreated;

    public static bool IsRunning => TaskbarEngine.IsRunning;

    /// <summary>「保持频率」可选值（毫秒）。</summary>
    public static readonly (int Ms, string Text)[] KeepAliveChoices =
    {
        (30, "最稳（30 毫秒，CPU 略高）"),
        (50, "推荐（50 毫秒）"),
        (100, "省电（100 毫秒，悬停时可能闪一下）"),
    };

    public static string ModeText(TaskbarMode m) => m switch
    {
        TaskbarMode.Clear => "全透明",
        TaskbarMode.Acrylic => "亚克力",
        TaskbarMode.Blur => "毛玻璃",
        TaskbarMode.Tinted => "半透明纯色",
        TaskbarMode.Opaque => "不透明纯色",
        _ => "系统默认",
    };

    public static TaskbarMode ParseMode(string? s, TaskbarMode fallback = TaskbarMode.Default) =>
        Enum.TryParse<TaskbarMode>(s, true, out var m) && Enum.IsDefined(m) ? m : fallback;

    /// <summary>当前设置里「桌面 / 普通」状态的模式。</summary>
    public static TaskbarMode DesktopMode => ParseMode(AppSettings.Current.TaskbarMode);

    /// <summary>
    /// 把设置转换成引擎配置。最大化 / 开始菜单两种状态的值为 "Same" 时与桌面状态相同。
    /// 颜色只有一套（ARGB），各状态共用；「不透明纯色」忽略透明度。
    /// </summary>
    public static TaskbarConfig BuildConfig(AppSettings s)
    {
        var desktop = new TaskbarRule(ParseMode(s.TaskbarMode), s.TaskbarColor);
        TaskbarRule Rule(string v) => string.Equals(v, "Same", StringComparison.OrdinalIgnoreCase) ? desktop : new TaskbarRule(ParseMode(v), s.TaskbarColor);
        var keep = KeepAliveChoices.Any(c => c.Ms == s.TaskbarKeepAliveMs) ? s.TaskbarKeepAliveMs : 50;
        return new TaskbarConfig(desktop, Rule(s.TaskbarMaximizedMode), Rule(s.TaskbarStartMode), keep);
    }

    /// <summary>按程序设置启动（或停止）后台引擎。</summary>
    public static void Start()
    {
        var s = AppSettings.Current;
        if (ParseMode(s.TaskbarMode) == TaskbarMode.Default)
        {
            Stop();
            return;
        }
        // v1.10.0：Windows 11 22H2 起的 XAML 任务栏改不了，不启动后台线程（以前会每 50ms 白白重设一次）
        if (!TaskbarCompat.EngineSupported)
        {
            Stop();
            Logger.Info("任务栏效果：当前系统（Windows 11 22H2 及以后）不支持，未启动后台保持。");
            return;
        }
        EnsureWatcher();
        var wasRunning = TaskbarEngine.IsRunning;
        TaskbarEngine.Start(BuildConfig(s));
        if (!wasRunning) Logger.Info($"任务栏效果：{ModeText(ParseMode(s.TaskbarMode))}（后台保持，关闭主窗口会缩到托盘）");
    }

    /// <summary>设置变化后（拖动滑块、换颜色）只更新引擎配置，不重启。</summary>
    public static void UpdateConfig()
    {
        if (TaskbarEngine.IsRunning) TaskbarEngine.Update(BuildConfig(AppSettings.Current));
        else Start();
    }

    /// <summary>停止并把任务栏交回系统默认外观。</summary>
    public static void Stop()
    {
        if (TaskbarEngine.IsRunning) Logger.Info("任务栏效果已停止，任务栏恢复系统默认外观");
        TaskbarEngine.Stop();
    }

    /// <summary>Windows 11 22H2 及以后：新任务栏由 XAML 绘制，本方式大多无效。</summary>
    public static bool IsXamlTaskbar => TaskbarCompat.IsXamlTaskbar;

    /// <summary>Windows「透明效果」开关（关闭时亚克力 / 毛玻璃不生效）。读不到返回 null。</summary>
    public static bool? SystemTransparencyEnabled
    {
        get
        {
            try
            {
                var v = RegistryHelper.GetDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency");
                return v == null ? true : v != 0;
            }
            catch { return null; }
        }
    }

    /// <summary>隐藏的顶层窗口，用于接收资源管理器重启时广播的 TaskbarCreated 消息、显示器与工作区变化。</summary>
    private static void EnsureWatcher()
    {
        if (_watcher != null) return;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _watcher = new HwndSource(new HwndSourceParameters("YiWeiPCToolbox_TaskbarWatcher") { Width = 0, Height = 0, WindowStyle = 0 });
        _watcher.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            const int WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A;
            if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
            {
                // 资源管理器刚重启，任务栏需要一点时间创建完成
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                t.Tick += (_, _) => { t.Stop(); TaskbarEngine.Refresh(); TrayIcon.Readd(); };
                t.Start();
            }
            else if (msg is WM_DISPLAYCHANGE or WM_SETTINGCHANGE)
            {
                TaskbarEngine.Refresh();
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

    /// <summary>
    /// v1.10.0：开机自启任务里记的是程序当时的路径；程序被更新 / 改名 / 移动后任务会指向不存在的文件，开机就不会启动。
    /// 启动时在后台核对一次，路径不对就按当前路径重新注册（只在任务已存在时）。
    /// </summary>
    public static async Task RepairAutoStartPathAsync()
    {
        try
        {
            if (!await Task.Run(IsAutoStartEnabledSync)) return;
            var r = await ProcessRunner.PowerShellAsync("try { (Get-ScheduledTask -TaskPath '\\YiWeiPCToolbox\\' -TaskName '后台托盘启动' -ErrorAction Stop).Actions[0].Execute } catch { '' }", 30_000);
            var path = r.StdOut.Trim();
            var exe = Environment.ProcessPath ?? "";
            if (path.Length == 0 || exe.Length == 0 || string.Equals(Path.GetFullPath(path), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return;
            Logger.Info($"开机自启任务指向旧路径（{path}），改为当前程序路径");
            await SetAutoStartAsync(true);
        }
        catch (Exception e) { Logger.Warn("核对开机自启任务失败：" + e.Message); }
    }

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
