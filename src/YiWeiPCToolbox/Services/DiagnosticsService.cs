using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

// ───────────────────────── 电池健康 ─────────────────────────

public sealed record BatteryInfo(string Name, string Manufacturer, string Chemistry, long DesignMWh, long FullMWh, int? Cycles)
{
    /// <summary>健康度 = 满充容量 ÷ 设计容量。读不到时为 null。</summary>
    public double? HealthPercent => DesignMWh > 0 && FullMWh > 0 ? FullMWh * 100.0 / DesignMWh : null;
}

public sealed record BatteryHistoryPoint(DateTime Start, long FullMWh, long DesignMWh);

public sealed record BatteryReport(List<BatteryInfo> Batteries, List<BatteryHistoryPoint> History, string HtmlPath);

/// <summary>
/// 电池健康：调用系统自带的 powercfg /batteryreport 生成 XML 报告并解析（与「电池报告」完全同源，不做任何估算）。
/// </summary>
public static class BatteryService
{
    public static async Task<BatteryReport?> ReadAsync()
    {
        var dir = Path.Combine(AppInfo.CacheDir, "battery");
        Directory.CreateDirectory(dir);
        var xml = Path.Combine(dir, "battery-report.xml");
        var html = Path.Combine(dir, "battery-report.html");
        try { File.Delete(xml); } catch { }
        var powercfg = Path.Combine(ProcessRunner.System32, "powercfg.exe");
        var r = await ProcessRunner.RunAsync(powercfg, $"/batteryreport /xml /output \"{xml}\"", 60_000);
        if (!File.Exists(xml))
            throw new FriendlyException("生成电池报告失败：" + ProcessRunner.Shorten(r.Combined));
        _ = ProcessRunner.RunAsync(powercfg, $"/batteryreport /output \"{html}\"", 60_000);

        var doc = XDocument.Load(xml);
        static string V(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim() ?? "";
        static long L(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

        var batteries = doc.Descendants().Where(e => e.Name.LocalName == "Battery").Select(b =>
        {
            var cycles = int.TryParse(V(b, "CycleCount"), out var c) && c > 0 ? c : (int?)null;
            return new BatteryInfo(V(b, "Id"), V(b, "Manufacturer"), V(b, "Chemistry"), L(V(b, "DesignCapacity")), L(V(b, "FullChargeCapacity")), cycles);
        }).ToList();
        if (batteries.Count == 0) return null;

        var history = new List<BatteryHistoryPoint>();
        foreach (var h in doc.Descendants().Where(e => e.Name.LocalName == "HistoryEntry"))
        {
            var start = (string?)h.Attribute("LocalStartDate") ?? (string?)h.Attribute("StartDate");
            if (!DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
            var full = L((string?)h.Attribute("FullChargeCapacity") ?? "");
            var design = L((string?)h.Attribute("DesignCapacity") ?? "");
            if (full > 0 && design > 0) history.Add(new BatteryHistoryPoint(t, full, design));
        }
        return new BatteryReport(batteries, history.OrderBy(p => p.Start).ToList(), html);
    }
}

// ───────────────────────── 蓝屏与异常关机 ─────────────────────────

public sealed record CrashEvent(DateTime Time, string Kind, string Detail, int EventId);

public sealed record MiniDump(string Path, DateTime Time, long Size);

/// <summary>
/// 蓝屏与异常关机记录：读取 Windows「系统」日志中的真实事件：
/// 1001（BugCheck，蓝屏后重启记录的停止代码）、41（Kernel-Power，未正常关机就重启，如断电、死机长按电源）、6008（上次意外关机）。
/// 另外列出 C:\Windows\Minidump 中的蓝屏转储文件（只列出，不分析）。
/// </summary>
public static class CrashLogService
{
    public static Task<List<CrashEvent>> ReadEventsAsync(int max = 200) => Task.Run(() =>
    {
        var list = new List<CrashEvent>();
        const string query = "*[System[(EventID=41 or EventID=6008 or EventID=1001)]]";
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true });
        for (var i = 0; i < max * 3 && list.Count < max; i++)
        {
            using var e = reader.ReadEvent();
            if (e == null) break;
            var provider = e.ProviderName ?? "";
            var time = e.TimeCreated ?? DateTime.MinValue;
            switch (e.Id)
            {
                case 1001 when provider.Contains("WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase) || provider.Equals("BugCheck", StringComparison.OrdinalIgnoreCase):
                {
                    var code = e.Properties.Count > 0 ? Convert.ToString(e.Properties[0].Value, CultureInfo.InvariantCulture) ?? "" : "";
                    list.Add(new CrashEvent(time, "蓝屏", code.Length > 0 ? "停止代码：" + code : Describe(e), 1001));
                    break;
                }
                case 41 when provider.Contains("Kernel-Power", StringComparison.OrdinalIgnoreCase):
                {
                    var bug = e.Properties.Count > 0 ? Convert.ToInt64(e.Properties[0].Value, CultureInfo.InvariantCulture) : 0;
                    list.Add(new CrashEvent(time, "异常重启",
                        bug != 0 ? $"系统没有正常关机就重新启动；当时的停止代码 0x{bug:X}（通常伴随蓝屏）" : "系统没有正常关机就重新启动（可能是断电、死机后长按电源键或强制重启）", 41));
                    break;
                }
                case 6008:
                    list.Add(new CrashEvent(time, "意外关机", "上一次关机是意外关机", 6008));
                    break;
            }
        }
        return list;
    });

    private static string Describe(EventRecord e)
    {
        try { return ProcessRunner.Shorten(e.FormatDescription() ?? "", 200); }
        catch { return "（无法读取事件说明）"; }
    }

    public static List<MiniDump> ReadDumps()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
        try
        {
            return Directory.Exists(dir)
                ? new DirectoryInfo(dir).GetFiles("*.dmp").OrderByDescending(f => f.LastWriteTime).Select(f => new MiniDump(f.FullName, f.LastWriteTime, f.Length)).ToList()
                : new List<MiniDump>();
        }
        catch { return new List<MiniDump>(); }
    }
}

// ───────────────────────── 空文件夹 ─────────────────────────

/// <summary>
/// 空文件夹查找：只把「不含任何文件、子文件夹也全部为空」的文件夹算作空文件夹。
/// 跳过：符号链接 / 交接点、带「系统」属性的文件夹、Windows 与 Program Files 等系统目录。
/// </summary>
public static class EmptyFolderService
{
    private static readonly string[] Protected =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    };

    public static bool IsProtected(string path) =>
        Protected.Where(p => p.Length > 0).Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || Path.GetPathRoot(path)?.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true;

    public static Task<List<string>> FindAsync(string root, IProgress<int>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var result = new List<string>();
        var scanned = 0;
        bool Walk(string dir)
        {
            ct.ThrowIfCancellationRequested();
            if (++scanned % 200 == 0) progress?.Report(scanned);
            DirectoryInfo info;
            try
            {
                info = new DirectoryInfo(dir);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Attributes.HasFlag(FileAttributes.System)) return false;
                if (IsProtected(dir)) return false;
                if (info.EnumerateFiles().Any()) { foreach (var s in info.EnumerateDirectories()) Walk(s.FullName); return false; }
            }
            catch { return false; } // 无权限 / 被占用：当作非空，不处理
            var allEmpty = true;
            try
            {
                foreach (var s in info.EnumerateDirectories())
                    if (!Walk(s.FullName)) allEmpty = false;
            }
            catch { return false; }
            if (allEmpty) result.Add(dir);
            return allEmpty;
        }
        try
        {
            foreach (var s in new DirectoryInfo(root).EnumerateDirectories()) Walk(s.FullName);
        }
        catch (UnauthorizedAccessException) { throw new FriendlyException("没有权限读取这个文件夹。"); }
        progress?.Report(scanned);
        // 只保留最外层的空文件夹（删除外层会一并删除里面的空子文件夹）
        var set = result.OrderBy(p => p.Length).ToList();
        var top = new List<string>();
        foreach (var p in set)
            if (!top.Any(t => p.StartsWith(t.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) top.Add(p);
        return top.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }, ct);
}

// ───────────────────────── 睡眠与唤醒 ─────────────────────────

public sealed record PowerSection(string Title, string Hint, List<string> Lines);

/// <summary>睡眠与唤醒诊断：直接运行系统自带的 powercfg 查询命令，原样显示结果（中文系统下 powercfg 本身输出中文）。</summary>
public static class SleepDiagService
{
    public static async Task<List<PowerSection>> ReadAsync()
    {
        var powercfg = Path.Combine(ProcessRunner.System32, "powercfg.exe");
        async Task<List<string>> Run(string args)
        {
            var r = await ProcessRunner.RunAsync(powercfg, args, 30_000);
            var text = (r.StdOut + "\n" + r.StdErr).Replace("\r", "");
            return text.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0).ToList();
        }
        var t1 = Run("/requests");
        var t2 = Run("/lastwake");
        var t3 = Run("/waketimers");
        var t4 = Run("/devicequery wake_armed");
        await Task.WhenAll(t1, t2, t3, t4);
        return new List<PowerSection>
        {
            new("正在阻止睡眠的程序或设备", "下面列出的项目会让电脑无法自动睡眠或关闭屏幕；显示「无」表示没有。", SummarizeRequests(t1.Result)),
            new("上一次是被什么唤醒的", "电脑从睡眠中醒来的原因（上一次）。", SummarizeLastWake(t2.Result)),
            new("已设置的唤醒定时器", "会在指定时间把电脑从睡眠中唤醒的任务。", SummarizeTimers(t3.Result)),
            new("允许唤醒电脑的设备", "这些设备（如鼠标、键盘、网卡）可以把电脑从睡眠中唤醒；可在「设备管理器 → 电源管理」中关闭。", SummarizeDevices(t4.Result)),
        };
    }

    // v1.11.0：英文系统上 powercfg 输出英文；「什么都没有」的结果换成一句中文结论，有内容时仍原样显示
    private static bool IsNone(string l) => l.Trim().TrimEnd('.', '。') is "None" or "无" or "NONE";

    public static List<string> SummarizeRequests(List<string> lines)
    {
        var body = lines.Where(l => !l.TrimEnd().EndsWith(':') && !l.TrimEnd().EndsWith('：')).ToList();
        return body.Count > 0 && body.All(IsNone) ? new() { "没有程序或设备在阻止睡眠。" } : lines;
    }

    public static List<string> SummarizeLastWake(List<string> lines) =>
        lines.Count > 0 && lines.All(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"(Wake History Count|唤醒历史记录计数)\s*-\s*0"))
            ? new() { "没有唤醒记录（自开机以来没有从睡眠中唤醒过）。" } : lines;

    public static List<string> SummarizeTimers(List<string> lines) =>
        lines.Count == 0 || lines.All(l => l.Contains("no active wake timers", StringComparison.OrdinalIgnoreCase) || l.Contains("没有活动的唤醒"))
            ? new() { "没有已设置的唤醒定时器。" } : lines;

    public static List<string> SummarizeDevices(List<string> lines) =>
        lines.Count == 0 || lines.All(IsNone) ? new() { "没有设备被允许唤醒电脑。" } : lines;
}
