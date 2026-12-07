using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

// 一维PC工具箱 冒烟测试：
//   YiWeiSmokeTest.exe <程序 exe 路径> <输出目录>
// 以 --smoke-test 启动程序（程序内所有确认框自动取消，不做任何系统修改），用 UI 自动化逐个点开顶栏模块与侧栏子页面、
// 打开设置、切换深浅色与液态玻璃 / 简洁、搜索、触发只读扫描、切换壁纸分类；每一步截图；
// 汇总程序日志里的未处理异常 / 绑定错误 / 切页超过 5 秒 / 界面卡顿，以及 UIA 粗检的「控件超出窗口」「按钮重叠」。任何一项即失败（退出码 1）。

namespace YiWeiSmokeTest;

internal static class Program
{
    private static string _out = "";
    private static string _log = "";
    private static string _cmd = "";
    private static Process? _proc;
    private static AutomationElement? _win;
    private static int _shot;
    private static readonly List<string> Layout = new();
    private static readonly List<string> Steps = new();
    private static readonly List<string> Errors = new();

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 2) { Console.WriteLine("用法：YiWeiSmokeTest <exe> <输出目录>"); return 2; }
        var exe = Path.GetFullPath(args[0]);
        _out = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(_out);
        _log = Path.Combine(_out, "app-smoke.log");
        _cmd = Path.Combine(_out, "commands.txt");
        File.WriteAllText(_cmd, "");
        try { Run(exe); }
        catch (Exception e) { Errors.Add("测试程序异常：" + e); }
        finally
        {
            try { Cmd("exit"); Thread.Sleep(2500); } catch { }
            try { if (_proc is { HasExited: false }) _proc.Kill(true); } catch { }
        }
        return Report();
    }

    private static void Run(string exe)
    {
        var psi = new ProcessStartInfo(exe, $"--smoke-test \"--smoke-log={_log}\" \"--smoke-cmd={_cmd}\"") { UseShellExecute = true };
        _proc = Process.Start(psi) ?? throw new Exception("无法启动程序");
        // 单文件程序先自解压，首次启动可能要 10 秒以上
        if (!WaitLog("READY", 120)) throw new Exception("120 秒内主窗口没有就绪（日志里没有 READY）");
        _win = FindWindow(60) ?? throw new Exception("UI 自动化找不到主窗口");
        Step("主窗口就绪");
        Cmd("size:1280x860");
        Thread.Sleep(1500);
        Focus();
        Shot("首页");

        // ① 顶栏模块 + 每个模块的侧栏子页面
        var modules = FindAll(e => e.Current.AutomationId.StartsWith("module_"), ControlType.Button);
        Step($"顶栏模块 {modules.Count} 个：" + string.Join("、", modules.Select(m => m.Current.Name)));
        if (modules.Count < 6) Errors.Add($"只找到 {modules.Count} 个顶栏模块（应为 8 个）");
        foreach (var m in modules)
        {
            var mName = m.Current.Name;
            Invoke(m);
            Thread.Sleep(2500);
            Shot($"模块-{mName}");
            CheckLayout($"模块-{mName}");
            var subs = FindAll(e => e.Current.AutomationId.StartsWith("subnav_"), ControlType.Button);
            foreach (var s in subs)
            {
                string sName;
                try { sName = s.Current.Name; } catch { continue; }
                Invoke(s);
                Thread.Sleep(2200);
                Shot($"{mName}-{sName}");
                CheckLayout($"{mName}-{sName}");
            }
        }

        // ② 没有侧栏的页面：一键体检（触发真实只读扫描）
        Cmd("health:run");
        Thread.Sleep(30000);
        Shot("一键体检-扫描后");
        CheckLayout("一键体检");
        Cmd("scroll:end");
        Thread.Sleep(800);
        Shot("一键体检-底部");

        // ③ 打开设置（通过标题栏菜单）
        var menu = FindAll(e => e.Current.AutomationId == "MenuButton", ControlType.Button).FirstOrDefault();
        if (menu != null)
        {
            Invoke(menu);
            Thread.Sleep(800);
            var item = AutomationElement.RootElement.FindFirst(TreeScope.Descendants,
                new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem), new PropertyCondition(AutomationElement.NameProperty, "设置")));
            if (item != null) { Invoke(item); Thread.Sleep(2000); Shot("设置"); CheckLayout("设置"); Cmd("scroll:end"); Thread.Sleep(800); Shot("设置-底部"); }
            else Errors.Add("标题栏菜单里找不到「设置」");
        }
        else Errors.Add("找不到标题栏菜单按钮 MenuButton");

        // ④ 深浅色、液态玻璃 / 简洁
        foreach (var (cmd, label) in new[] { ("theme:dark", "深色"), ("effects:simple", "深色简洁"), ("theme:light", "浅色简洁"), ("effects:glass", "浅色玻璃") })
        {
            Cmd(cmd);
            Thread.Sleep(1500);
            foreach (var page in new[] { "DashboardPage", "DriverPage", "TaskbarEffectPage", "SoftwarePage" })
            {
                Cmd("nav:" + page);
                Thread.Sleep(2000);
                Shot($"{label}-{page}");
            }
        }

        // ⑤ 搜索
        foreach (var kw in new[] { "清理", "qlj", "驱动", "任务栏透明", "winget" })
        {
            Cmd("search:" + kw);
            Thread.Sleep(1200);
            Shot("搜索-" + kw);
        }
        Cmd("searchclear");

        // ⑥ 只读扫描与列表：驱动、启动项、系统管理器、软件管家来源检测
        foreach (var page in new[] { "DriverPage", "StartupPage", "SystemManagerPage", "SoftwarePage", "SoftwareUpdatePage", "AdBlockPage" })
        {
            Cmd("nav:" + page);
            Thread.Sleep(12000);
            Shot("扫描-" + page);
            CheckLayout("扫描-" + page);
        }

        // ⑦ 壁纸各分类
        foreach (var cat in new[] { "local", "bing", "spotlight", "landscape", "mac", "photo", "fav", "history" })
        {
            Cmd("wallpaper:" + cat);
            Thread.Sleep(6000);
            Shot("壁纸-" + cat);
        }

        // ⑧ 窄窗口
        Cmd("size:1000x700");
        Thread.Sleep(1500);
        foreach (var page in new[] { "DashboardPage", "HealthCheckPage", "DriverPage", "TaskbarEffectPage" })
        {
            Cmd("nav:" + page);
            Thread.Sleep(2000);
            Shot("窄窗口-" + page);
            CheckLayout("窄窗口-" + page);
        }
        Step("全部步骤完成");
    }

    // ───────────── 工具 ─────────────

    private static void Step(string s) { Steps.Add($"{DateTime.Now:HH:mm:ss} {s}"); Console.WriteLine(s); }

    private static void Cmd(string c) => File.AppendAllText(_cmd, c + "\n", new UTF8Encoding(false));

    private static string ReadLog()
    {
        try
        {
            using var fs = new FileStream(_log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new StreamReader(fs, Encoding.UTF8);
            return r.ReadToEnd();
        }
        catch { return ""; }
    }

    private static bool WaitLog(string kind, int seconds)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (ReadLog().Contains("\t" + kind + "\t")) return true;
            if (_proc is { HasExited: true }) { Errors.Add($"程序提前退出，退出码 {_proc.ExitCode}"); return false; }
            Thread.Sleep(500);
        }
        return false;
    }

    private static AutomationElement? FindWindow(int seconds)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            var w = AutomationElement.RootElement.FindFirst(TreeScope.Children,
                new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, _proc!.Id), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)));
            if (w != null) return w;
            // 单文件程序可能由子进程承载窗口：按标题找
            w = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "一维PC工具箱"));
            if (w != null) return w;
            Thread.Sleep(1000);
        }
        return null;
    }

    private static List<AutomationElement> FindAll(Func<AutomationElement, bool> pred, ControlType type)
    {
        var all = _win!.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        var list = new List<AutomationElement>();
        foreach (AutomationElement e in all) { try { if (pred(e)) list.Add(e); } catch { } }
        return list;
    }

    private static void Invoke(AutomationElement e)
    {
        try
        {
            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) ((InvokePattern)p).Invoke();
            else if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var s)) ((SelectionItemPattern)s).Select();
        }
        catch (Exception ex) { Errors.Add($"点击「{SafeName(e)}」失败：{ex.Message}"); }
    }

    private static string SafeName(AutomationElement e) { try { return e.Current.Name; } catch { return "?"; } }

    private static void Focus()
    {
        try
        {
            var h = new IntPtr(_win!.Current.NativeWindowHandle);
            ShowWindow(h, 9);
            SetForegroundWindow(h);
        }
        catch { }
    }

    private static void Shot(string name)
    {
        try
        {
            Focus();
            Thread.Sleep(250);
            var r = _win!.Current.BoundingRectangle;
            var w = (int)Math.Max(1, r.Width); var h = (int)Math.Max(1, r.Height);
            using var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen((int)r.Left, (int)r.Top, 0, 0, new Size(w, h));
            _shot++;
            var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c));
            bmp.Save(Path.Combine(_out, $"{_shot:000}-{safe}.png"), ImageFormat.Png);
        }
        catch (Exception e) { Errors.Add($"截图 {name} 失败：{e.Message}"); }
    }

    /// <summary>
    /// UIA 粗检：可见的按钮 / 文字 / 输入框右边缘超出窗口（横向溢出）；两个可见按钮重叠超过较小者面积的 40%。
    /// 只看窗口内容区（标题栏以下、状态栏以上），离屏（滚出可视区）的元素不算。
    /// </summary>
    private static void CheckLayout(string page)
    {
        try
        {
            var win = _win!.Current.BoundingRectangle;
            var content = new System.Windows.Rect(win.Left, win.Top + 150, win.Width, Math.Max(0, win.Height - 150 - 32));
            var buttons = new List<(string Name, System.Windows.Rect R)>();
            foreach (var type in new[] { ControlType.Button, ControlType.Text, ControlType.Edit, ControlType.ComboBox })
            {
                foreach (AutomationElement e in _win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)))
                {
                    System.Windows.Rect r; string n;
                    try { if (e.Current.IsOffscreen) continue; r = e.Current.BoundingRectangle; n = e.Current.Name; } catch { continue; }
                    if (r.IsEmpty || r.Width < 2 || r.Height < 2) continue;
                    if (!r.IntersectsWith(content)) continue;
                    if (r.Right > win.Right + 2 || r.Left < win.Left - 2)
                        Layout.Add($"{page}：「{Trim(n)}」（{type.ProgrammaticName.Replace("ControlType.", "")}）超出窗口 {r.Left:0},{r.Top:0} {r.Width:0}×{r.Height:0}");
                    if (type == ControlType.Button && r.Width < win.Width * 0.8) buttons.Add((n, r));
                }
            }
            for (var i = 0; i < buttons.Count; i++)
                for (var j = i + 1; j < buttons.Count; j++)
                {
                    var a = buttons[i].R; var b = buttons[j].R;
                    var x = System.Windows.Rect.Intersect(a, b);
                    if (x.IsEmpty) continue;
                    var small = Math.Min(a.Width * a.Height, b.Width * b.Height);
                    // 一个按钮完全包含另一个（如卡片整体可点 + 里面的按钮）不算重叠
                    if (a.Contains(b) || b.Contains(a)) continue;
                    if (x.Width * x.Height > small * 0.4)
                        Layout.Add($"{page}：按钮「{Trim(buttons[i].Name)}」与「{Trim(buttons[j].Name)}」重叠");
                }
        }
        catch (Exception e) { Layout.Add($"{page}：布局检查失败 {e.Message}"); }
    }

    private static string Trim(string s) => s.Length > 30 ? s[..30] + "…" : s;

    private static int Report()
    {
        var log = ReadLog();
        var lines = log.Split('\n').Where(l => l.Length > 0).ToList();
        string[] bad = { "EXCEPTION", "BINDING", "SLOW", "HANG" };
        var appIssues = lines.Where(l => bad.Any(b => l.Contains("\t" + b + "\t"))).ToList();
        var crashDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YiWeiPCToolbox", "logs");
        var crashes = Directory.Exists(crashDir) ? Directory.GetFiles(crashDir, "crash*").ToList() : new List<string>();
        var layout = Layout.Distinct().ToList();
        var fail = Errors.Count > 0 || appIssues.Count > 0 || crashes.Count > 0 || layout.Count > 0;
        var sb = new StringBuilder();
        sb.AppendLine($"# 冒烟测试报告（{(fail ? "失败" : "通过")}）");
        sb.AppendLine($"- 截图：{_shot} 张");
        try { var wa = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea; sb.AppendLine($"- 屏幕工作区：{wa?.Width}×{wa?.Height}"); } catch { }
        sb.AppendLine($"- 系统：{Environment.OSVersion}（{RuntimeInformation.OSDescription}）");
        sb.AppendLine($"- 程序日志问题：{appIssues.Count}；崩溃记录：{crashes.Count}；布局问题：{layout.Count}；测试错误：{Errors.Count}");
        sb.AppendLine("\n## 测试错误"); foreach (var e in Errors) sb.AppendLine("- " + e);
        sb.AppendLine("\n## 程序日志问题（异常 / 绑定错误 / 切页超过 5 秒 / 卡顿）"); foreach (var l in appIssues) sb.AppendLine("- " + l.Trim());
        sb.AppendLine("\n## 已知 WPF 模板动画残留（只记录，不判失败）"); foreach (var l in lines.Where(l => l.Contains("\tWPFANIM\t"))) sb.AppendLine("- " + l.Trim());
        sb.AppendLine("\n## 崩溃记录"); foreach (var c in crashes) sb.AppendLine("- " + c + "\n```\n" + SafeRead(c) + "\n```");
        sb.AppendLine("\n## 布局问题（UIA 粗检）"); foreach (var l in layout) sb.AppendLine("- " + l);
        sb.AppendLine("\n## 页面耗时"); foreach (var l in lines.Where(l => l.Contains("\tPAGE\t") || l.Contains("\tDATA\t"))) sb.AppendLine("- " + l.Trim());
        sb.AppendLine("\n## 步骤"); foreach (var s in Steps) sb.AppendLine("- " + s);
        File.WriteAllText(Path.Combine(_out, "report.md"), sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine(sb.ToString());
        return fail ? 1 : 0;
    }

    private static string SafeRead(string p) { try { var t = File.ReadAllText(p); return t.Length > 4000 ? t[..4000] : t; } catch { return ""; } }
}
