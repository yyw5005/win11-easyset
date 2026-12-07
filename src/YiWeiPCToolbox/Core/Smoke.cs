using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.11.0 冒烟测试模式（隐藏参数 --smoke-test，只给 CI 用）：
/// • 不做任何系统修改：所有确认对话框自动按「取消」返回，不启动任务栏效果、不检查程序更新、不弹改名提示 / 崩溃提示 / 管理员提示；
/// • 把未处理异常、数据绑定错误（PresentationTraceSources）、页面首次加载超过 5 秒写进日志文件（--smoke-log=路径），测试程序据此判定失败；
/// • 读命令文件（--smoke-cmd=路径，每行一条，处理过的行不再执行）：nav:页面类名 / theme:light|dark / effects:glass|simple / search:关键词 / wallpaper:分类 / health:run，
///   用于 UI 自动化不方便点到的操作（只读操作）。
/// </summary>
public static class Smoke
{
    public static bool Enabled { get; private set; }
    private static string? _log;
    private static string? _cmd;
    private static int _cmdDone;
    private static readonly object Gate = new();

    public static void Init(string[] args)
    {
        Enabled = args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        if (!Enabled) return;
        _log = args.FirstOrDefault(a => a.StartsWith("--smoke-log=", StringComparison.OrdinalIgnoreCase))?[12..].Trim('"')
               ?? Path.Combine(Path.GetTempPath(), "yiwei-smoke.log");
        _cmd = args.FirstOrDefault(a => a.StartsWith("--smoke-cmd=", StringComparison.OrdinalIgnoreCase))?[12..].Trim('"');
        try { File.WriteAllText(_log, ""); } catch { }
        Write("START", $"{AppInfo.VersionText} build {Environment.OSVersion.Version}");
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener());
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
    }

    public static void Write(string kind, string text)
    {
        if (!Enabled || _log == null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_log, $"{DateTime.Now:HH:mm:ss.fff}\t{kind}\t{text.Replace('\n', ' ').Replace('\r', ' ')}\n", Encoding.UTF8); } catch { }
        }
    }

    public static void Exception(string where, Exception e) => Write("EXCEPTION", where + "：" + e);

    /// <summary>页面首次数据加载（扫描等异步操作）耗时，只记录不判失败（界面会先显示骨架屏）。</summary>
    public static void PageLoaded(string page, TimeSpan t) => Write("DATA", $"{page}\t{t.TotalMilliseconds:0}ms");

    /// <summary>切页到界面空闲（页面已经画出来、可以操作）的耗时，超过 5 秒记为 SLOW（判失败）。</summary>
    public static void PageShown(string page, TimeSpan t) => Write(t.TotalSeconds > 5 ? "SLOW" : "PAGE", $"{page}\t{t.TotalMilliseconds:0}ms");

    /// <summary>界面线程卡顿监视：后台每 500ms 投递一次空操作，超过 2 秒没被处理记为 HANG（判失败）。</summary>
    public static void StartWatchdog(Dispatcher d)
    {
        if (!Enabled) return;
        var th = new Thread(() =>
        {
            while (true)
            {
                var sw = Stopwatch.StartNew();
                var op = d.BeginInvoke(DispatcherPriority.Send, new Action(() => { }));
                if (op.Wait(TimeSpan.FromSeconds(30)) != DispatcherOperationStatus.Completed) Write("HANG", "界面线程 30 秒没有响应");
                else if (sw.Elapsed.TotalSeconds > 2) Write("HANG", $"界面线程卡住 {sw.Elapsed.TotalMilliseconds:0}ms");
                Thread.Sleep(500);
            }
        }) { IsBackground = true, Name = "SmokeWatchdog" };
        th.Start();
    }

    private sealed class BindingListener : TraceListener
    {
        private readonly StringBuilder _sb = new();
        public override void Write(string? message) => _sb.Append(message);
        public override void WriteLine(string? message)
        {
            _sb.Append(message);
            var s = _sb.ToString();
            _sb.Clear();
            // 只记录真正的绑定错误（找不到属性 / 转换失败），忽略 WPF-UI 模板里常见的「找不到 RelativeSource 祖先」这类暂时性警告
            if (s.Contains("BindingExpression path error") || s.Contains("Cannot convert") || s.Contains("ConvertBack cannot"))
                Smoke.Write("BINDING", s);
        }
    }

    /// <summary>启动命令文件轮询（界面线程，每 300ms）。</summary>
    public static void StartCommands(Action<string, string> handler)
    {
        if (!Enabled || _cmd == null) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        t.Tick += (_, _) =>
        {
            string[] lines;
            try { if (!File.Exists(_cmd)) return; lines = File.ReadAllLines(_cmd, Encoding.UTF8); } catch { return; }
            for (; _cmdDone < lines.Length; _cmdDone++)
            {
                var l = lines[_cmdDone].Trim();
                if (l.Length == 0) continue;
                var i = l.IndexOf(':');
                var verb = i > 0 ? l[..i] : l;
                var arg = i > 0 ? l[(i + 1)..] : "";
                Write("CMD", l);
                try { handler(verb, arg); Write("CMD_OK", l); }
                catch (Exception e) { Exception("命令 " + l, e); }
            }
        };
        t.Start();
    }
}
