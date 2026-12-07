using System.Runtime.InteropServices;
using System.Text;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

/// <summary>任务栏效果模式（v1.8.0 新增 Opaque「纯色不透明」）。</summary>
public enum TaskbarMode { Default, Clear, Acrylic, Blur, Tinted, Opaque }

/// <summary>任务栏所处的状态：桌面 / 普通、该屏有最大化窗口、开始菜单（含搜索、通知中心等系统弹出面板）打开。</summary>
public enum TaskbarState { Desktop, Maximized, StartOpen }

/// <summary>某个状态下使用的效果：模式 + 颜色（ARGB）。</summary>
public readonly record struct TaskbarRule(TaskbarMode Mode, uint Argb);

/// <summary>引擎配置（不可变，整体替换，线程安全）。</summary>
public sealed record TaskbarConfig(TaskbarRule Desktop, TaskbarRule Maximized, TaskbarRule StartOpen, int KeepAliveMs);

/// <summary>引擎运行状态快照，给界面显示用。</summary>
public sealed record TaskbarEngineStatus(bool Running, int TaskbarCount, int MaximizedMonitors, bool StartOpen, DateTime LastApply);

/// <summary>
/// v1.8.0 任务栏效果引擎（自行实现，不注入资源管理器）。
///
/// 为什么要重做：v1.7 只靠界面线程上 500ms 的定时器重设 ACCENT_POLICY，资源管理器在鼠标悬停、开始菜单 / 搜索 / 通知中心打开、
/// 窗口最大化、切换前台窗口时会立刻把外观改回去，于是出现闪烁、变回默认、颜色不对；界面线程忙时（扫描、加载列表）定时器还会停顿。
///
/// 现在的做法：
/// 1. 独立的后台线程 + 自己的消息循环，与主窗口完全无关（主窗口卡住、隐藏到托盘都不影响）。
/// 2. SetWinEventHook（进程外回调）监听：前台窗口切换、窗口显示 / 隐藏 / 最小化 / 还原 / 位置变化、窗口隐身（虚拟桌面）。
///    事件到达后立即重新计算状态并重设，不等定时器。
/// 3. 兜底保持：只在当前效果不是「系统默认」时，按设定间隔（默认 50ms）重设一次，抵消鼠标悬停等没有事件可监听的重置。
///    没有公开接口能读出任务栏当前的 ACCENT_POLICY，所以无法「只在被重置时重设」；重设相同的值开销很小。
/// 4. 分状态规则：桌面 / 有窗口最大化 / 开始菜单打开 各自可选效果；多显示器分别判断每块屏幕上有没有最大化窗口。
/// 5. 状态为「系统默认」时：设 ACCENT_DISABLED 后给任务栏发 WM_DWMCOMPOSITIONCHANGED，让资源管理器按自己的样式重绘，然后不再干预。
/// </summary>
public static class TaskbarEngine
{
    // ───────────── Win32 ─────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[]? handles, uint ms, uint wakeMask, uint flags);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);

    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_DISABLED = 0, ACCENT_ENABLE_GRADIENT = 1, ACCENT_ENABLE_TRANSPARENTGRADIENT = 2, ACCENT_ENABLE_BLURBEHIND = 3, ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
    private const uint WINEVENT_OUTOFCONTEXT = 0;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B, EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;
    private const int OBJID_WINDOW = 0, CHILDID_SELF = 0;
    private const uint QS_ALLINPUT = 0x04FF, MWMO_INPUTAVAILABLE = 0x0004, PM_REMOVE = 1, WM_QUIT = 0x0012, WM_NULL = 0, WM_APP_REFRESH = 0x8000 + 21;
    private const uint WM_DWMCOMPOSITIONCHANGED = 0x031E, SMTO_ABORTIFHUNG = 0x0002;
    private const uint MONITOR_DEFAULTTONEAREST = 2, GA_ROOT = 2, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int DWMWA_CLOAKED = 14;

    // ───────────── 状态 ─────────────
    private static volatile TaskbarConfig? _config;
    private static Thread? _thread;
    private static uint _threadId;
    private static volatile bool _stop;
    private static volatile TaskbarEngineStatus _status = new(false, 0, 0, false, DateTime.MinValue);

    // 以下字段只在引擎线程上访问
    private static readonly List<WinEventProc> HookProcs = new(); // 防止委托被回收
    private static readonly List<IntPtr> Hooks = new();
    private static readonly Dictionary<IntPtr, TaskbarRule?> Applied = new(); // 每个任务栏上一次设置的规则（null = 已交回系统）
    private static List<IntPtr> _taskbars = new();
    private static readonly HashSet<IntPtr> MaxMonitors = new();
    private static IntPtr _startMonitor;
    private static bool _stateDirty = true, _applyNow = true;
    private static long _lastEnumTick, _lastStateTick, _lastKeepAliveTick;
    private static readonly Dictionary<uint, string> ProcNameCache = new();

    public static bool IsRunning => _thread != null && !_stop;
    public static TaskbarEngineStatus Status => _status;

    /// <summary>启动引擎（已在运行则只更新配置）。</summary>
    public static void Start(TaskbarConfig config)
    {
        _config = config;
        if (_thread != null && !_stop) { Wake(); return; }
        // 上一个引擎线程还没完全退出：先等它结束，避免它的收尾把新线程的状态改掉
        var old = _thread;
        if (old != null && old.IsAlive)
        {
            if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            try { old.Join(1500); } catch { }
        }
        _stop = false;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "YiWei.TaskbarEngine", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(2000);
    }

    /// <summary>只更新配置（滑块拖动时调用，开销极小）。</summary>
    public static void Update(TaskbarConfig config)
    {
        _config = config;
        Wake();
    }

    /// <summary>资源管理器重启、显示器变化后调用：重新查找任务栏窗口。</summary>
    public static void Refresh()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_APP_REFRESH, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>停止引擎并把所有任务栏交回系统默认外观。</summary>
    public static void Stop()
    {
        var t = _thread;
        // 引擎没在运行（从没启动过，或已经停止并恢复过）：什么都不做，不去碰任务栏
        if (t == null) return;
        _stop = true;
        var tid = _threadId;
        if (tid != 0) PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        try { t.Join(1500); } catch { }
        _thread = null;
        // 正常情况下引擎线程退出时已经把任务栏交回系统；线程没能及时退出时这里兜底一次
        if (t.IsAlive) foreach (var tb in FindTaskbars()) RestoreStock(tb);
        _status = new TaskbarEngineStatus(false, 0, 0, false, DateTime.MinValue);
    }

    private static void Wake()
    {
        _applyNow = true;
        if (_threadId != 0) PostThreadMessage(_threadId, WM_NULL, IntPtr.Zero, IntPtr.Zero);
    }

    // ───────────── 引擎线程 ─────────────
    private static void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        // 确保线程有消息队列
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        ready.Set();
        try
        {
            InstallHooks();
            Applied.Clear();
            _stateDirty = true;
            _applyNow = true;
            while (!_stop)
            {
                var cfg = _config;
                var wait = (uint)Math.Clamp(cfg?.KeepAliveMs ?? 100, 16, 1000);
                MsgWaitForMultipleObjectsEx(0, null, wait, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE))
                {
                    if (msg.message == WM_QUIT) { _stop = true; break; }
                    if (msg.message == WM_APP_REFRESH) { _lastEnumTick = 0; _stateDirty = true; _applyNow = true; Applied.Clear(); continue; }
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg); // WinEvent 回调在这里执行
                }
                if (_stop) break;
                try { Tick(); }
                catch (Exception e) { Logger.Warn("任务栏效果刷新出错：" + e.Message); Thread.Sleep(200); }
            }
        }
        catch (Exception e)
        {
            Logger.Error("任务栏效果引擎异常退出：" + e.Message);
        }
        finally
        {
            _stop = true; // 线程意外退出时 IsRunning 也要变成 false，下次 Start 会重新创建线程
            foreach (var h in Hooks) UnhookWinEvent(h); // 必须在安装钩子的线程上卸载
            Hooks.Clear();
            HookProcs.Clear();
            foreach (var tb in _taskbars) RestoreStock(tb);
            Applied.Clear();
            _taskbars = new();
            _threadId = 0;
        }
    }

    private static void InstallHooks()
    {
        void Hook(uint min, uint max)
        {
            WinEventProc p = OnWinEvent;
            var h = SetWinEventHook(min, max, IntPtr.Zero, p, 0, 0, WINEVENT_OUTOFCONTEXT);
            if (h != IntPtr.Zero) { Hooks.Add(h); HookProcs.Add(p); }
        }
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE);
        Hook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
        if (Hooks.Count == 0) Logger.Warn("任务栏效果：无法监听窗口事件，只能按间隔保持效果。");
    }

    private static void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // 鼠标指针、光标、子控件的位置变化非常频繁，直接忽略，只关心顶层窗口
        if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || hwnd == IntPtr.Zero) return;
        if (ev == EVENT_OBJECT_LOCATIONCHANGE && GetAncestor(hwnd, GA_ROOT) != hwnd) return;
        _stateDirty = true;
        _applyNow = true;
        // 新的任务栏窗口出现（资源管理器重启、接入新显示器）：下一轮立即重新查找
        if (ev == EVENT_OBJECT_SHOW && !_taskbars.Contains(hwnd) && IsTaskbarClass(hwnd)) _lastEnumTick = 0;
    }

    private static void Tick()
    {
        var cfg = _config;
        if (cfg == null) return;
        var now = Environment.TickCount64;

        // 1) 每秒（或有新任务栏迹象时）重新查找任务栏窗口
        if (now - _lastEnumTick > 1000 || _taskbars.Any(h => !IsWindow(h)))
        {
            var found = FindTaskbars();
            if (!found.SequenceEqual(_taskbars))
            {
                _taskbars = found;
                foreach (var k in Applied.Keys.Where(k => !found.Contains(k)).ToList()) Applied.Remove(k);
                _stateDirty = true;
                _applyNow = true;
            }
            _lastEnumTick = now;
        }

        // 2) 状态：有事件时最多每 15ms 重算一次，没有事件时每 500ms 校正一次（防止漏掉事件）
        if ((_stateDirty && now - _lastStateTick >= 15) || now - _lastStateTick >= 500)
        {
            _stateDirty = false;
            _lastStateTick = now;
            ComputeState();
        }

        // 3) 应用
        var keepAlive = now - _lastKeepAliveTick >= Math.Max(16, cfg.KeepAliveMs) - 5;
        if (!keepAlive && !_applyNow) return;
        _applyNow = false;
        _lastKeepAliveTick = now;
        var applied = false;
        foreach (var tb in _taskbars)
        {
            var state = StateOf(tb);
            var rule = state switch
            {
                TaskbarState.StartOpen => cfg.StartOpen,
                TaskbarState.Maximized => cfg.Maximized,
                _ => cfg.Desktop,
            };
            Applied.TryGetValue(tb, out var last);
            if (rule.Mode == TaskbarMode.Default)
            {
                // 交回系统：只在切换时做一次，之后不再干预（避免和资源管理器打架造成闪烁）
                if (last != null || !Applied.ContainsKey(tb))
                {
                    RestoreStock(tb);
                    Applied[tb] = null;
                    applied = true;
                }
                continue;
            }
            SetAccent(tb, rule);
            Applied[tb] = rule;
            applied = true;
        }
        if (applied || _status.TaskbarCount != _taskbars.Count)
            _status = new TaskbarEngineStatus(true, _taskbars.Count, MaxMonitors.Count, _startMonitor != IntPtr.Zero, DateTime.Now);
    }

    private static TaskbarState StateOf(IntPtr taskbar)
    {
        var mon = MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST);
        if (_startMonitor != IntPtr.Zero && _startMonitor == mon) return TaskbarState.StartOpen;
        return MaxMonitors.Contains(mon) ? TaskbarState.Maximized : TaskbarState.Desktop;
    }

    /// <summary>重新计算：哪些显示器上有最大化窗口、开始菜单 / 搜索 / 通知中心是否打开以及在哪块屏幕。</summary>
    private static void ComputeState()
    {
        // 开始菜单等系统面板：打开时会成为前台窗口（Windows.UI.Core.CoreWindow，属于下列系统进程）
        _startMonitor = IntPtr.Zero;
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && ClassOf(fg) == "Windows.UI.Core.CoreWindow")
        {
            var name = ProcessNameOf(fg);
            if (name is "startmenuexperiencehost.exe" or "searchapp.exe" or "searchui.exe" or "searchhost.exe" or "shellexperiencehost.exe")
                _startMonitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        }

        MaxMonitors.Clear();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || !IsZoomed(h)) return true;
            if (IsCloaked(h)) return true; // 其他虚拟桌面上的窗口、已挂起的应用
            var cls = ClassOf(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            MaxMonitors.Add(MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST));
            return true;
        }, IntPtr.Zero);
    }

    // ───────────── 工具 ─────────────
    private static List<IntPtr> FindTaskbars()
    {
        var list = new List<IntPtr>();
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) list.Add(main);
        var h = IntPtr.Zero;
        while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) list.Add(h);
        return list;
    }

    private static bool IsTaskbarClass(IntPtr h) => ClassOf(h) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(64);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    private static bool IsCloaked(IntPtr h)
    {
        try { return DwmGetWindowAttribute(h, DWMWA_CLOAKED, out var v, 4) == 0 && v != 0; }
        catch { return false; }
    }

    private static string ProcessNameOf(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var pid);
        if (pid == 0) return "";
        if (ProcNameCache.TryGetValue(pid, out var n)) return n;
        var name = "";
        var hp = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hp != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(520);
                var size = sb.Capacity;
                if (QueryFullProcessImageName(hp, 0, sb, ref size)) name = Path.GetFileName(sb.ToString()).ToLowerInvariant();
            }
            finally { CloseHandle(hp); }
        }
        if (ProcNameCache.Count > 256) ProcNameCache.Clear();
        ProcNameCache[pid] = name;
        return name;
    }

    /// <summary>ARGB → ACCENT_POLICY 需要的 ABGR（AABBGGRR）。</summary>
    public static uint ToAbgr(uint argb)
    {
        var a = (argb >> 24) & 0xFF;
        var r = (argb >> 16) & 0xFF;
        var g = (argb >> 8) & 0xFF;
        var b = argb & 0xFF;
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    /// <summary>v1.10.0：亚克力从 Windows 10 1803（17134）才有，更早的系统改用毛玻璃（否则任务栏会变成纯黑或不变）。</summary>
    private static readonly bool AcrylicOk = TaskbarCompat.AcrylicSupported;

    private static AccentPolicy PolicyOf(TaskbarRule rule)
    {
        if (rule.Mode == TaskbarMode.Acrylic && !AcrylicOk) rule = rule with { Mode = TaskbarMode.Blur };
        var abgr = ToAbgr(rule.Argb);
        return rule.Mode switch
        {
            // 全透明：TRANSPARENTGRADIENT + 颜色全 0（Win10 上不需要非零颜色；Flags=2 表示使用 GradientColor）
            TaskbarMode.Clear => new AccentPolicy { AccentState = ACCENT_ENABLE_TRANSPARENTGRADIENT, AccentFlags = 2, GradientColor = 0 },
            // 亚克力：透明度为 0 时资源管理器会出现拖动卡顿和花屏，所以最少为 1
            TaskbarMode.Acrylic => new AccentPolicy { AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND, AccentFlags = 2, GradientColor = (abgr & 0xFF000000) == 0 ? abgr | 0x01000000 : abgr },
            // 毛玻璃：模糊强度由系统固定；Flags=2 时用颜色叠一层色调
            TaskbarMode.Blur => new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND, AccentFlags = (abgr >> 24) == 0 ? 0 : 2, GradientColor = abgr },
            TaskbarMode.Tinted => new AccentPolicy { AccentState = ACCENT_ENABLE_TRANSPARENTGRADIENT, AccentFlags = 2, GradientColor = abgr },
            // 纯色不透明：系统忽略透明度
            TaskbarMode.Opaque => new AccentPolicy { AccentState = ACCENT_ENABLE_GRADIENT, AccentFlags = 2, GradientColor = abgr | 0xFF000000 },
            _ => new AccentPolicy { AccentState = ACCENT_DISABLED },
        };
    }

    private static void SetAccent(IntPtr hwnd, TaskbarRule rule) => SetPolicy(hwnd, PolicyOf(rule));

    private static void SetPolicy(IntPtr hwnd, AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    /// <summary>交回系统默认外观：ACCENT_DISABLED，再通知任务栏按自己的样式重绘（资源管理器无响应时 300ms 放弃，不会卡住）。</summary>
    private static void RestoreStock(IntPtr hwnd)
    {
        try
        {
            if (!IsWindow(hwnd)) return;
            SetPolicy(hwnd, new AccentPolicy { AccentState = ACCENT_DISABLED });
            SendMessageTimeout(hwnd, WM_DWMCOMPOSITIONCHANGED, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 300, out _);
        }
        catch { }
    }
}
