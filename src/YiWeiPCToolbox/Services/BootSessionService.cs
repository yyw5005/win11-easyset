using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.5.1「本次开机」时间。Win10/11 默认开着「快速启动」：点关机其实是让系统内核休眠，下次开机从休眠恢复，
/// 所以 GetTickCount64 / WMI LastBootUpTime 记录的「系统持续运行时间」不会在关机后清零，用户会看到「已开机 4 天」。
/// 这里改为从系统事件日志取最近一次「开机 / 快速启动开机 / 从睡眠或休眠唤醒」的时间：
///   • Microsoft-Windows-Kernel-Boot 事件 27：每次启动都会写，BootType 0 = 完全启动，1 = 快速启动（混合启动），2 = 从休眠恢复；
///   • Microsoft-Windows-Kernel-General 事件 12：操作系统启动；
///   • Microsoft-Windows-Power-Troubleshooter 事件 1：从睡眠 / 休眠唤醒。
/// 取三者里最新的一条。读不到事件日志时返回 null，界面显示「无法读取」。
/// </summary>
public static class BootSessionService
{
    public sealed record Session(DateTime Since, string Kind, TimeSpan SystemUptime, bool FastStartupOn);

    private static Session? _cache;
    private static DateTime _cachedAt;

    public static Session? Get()
    {
        if (_cache != null && DateTime.Now - _cachedAt < TimeSpan.FromMinutes(2)) return _cache;
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        DateTime? best = null;
        var kind = "开机";
        try
        {
            var boot = Latest("*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and (EventID=27)]]", out var bootRec);
            if (boot != null)
            {
                best = boot;
                var type = ReadBootType(bootRec);
                kind = type switch { 1 => "快速启动开机", 2 => "从休眠恢复", 0 => "完全开机", _ => "开机" };
            }
            var general = Latest("*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and (EventID=12)]]", out _);
            if (general != null && (best == null || general > best)) { best = general; kind = "完全开机"; }
            var wake = Latest("*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and (EventID=1)]]", out _);
            if (wake != null && (best == null || wake > best)) { best = wake; kind = "从睡眠唤醒"; }
        }
        catch (Exception e) { Core.Logger.Warn("读取开机事件失败：" + e.Message); }

        if (best == null) return null;
        // 事件时间不会早于系统内核启动时间；万一日志时间异常（超过持续运行时间），按持续运行时间算
        var bootKernel = DateTime.Now - uptime;
        var since = best.Value < bootKernel ? bootKernel : best.Value;
        _cache = new Session(since, kind, uptime, FastStartupEnabled());
        _cachedAt = DateTime.Now;
        return _cache;
    }

    private static DateTime? Latest(string query, out EventRecord? record)
    {
        record = null;
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true });
        var r = reader.ReadEvent();
        if (r == null) return null;
        record = r;
        return r.TimeCreated;
    }

    private static int ReadBootType(EventRecord? r)
    {
        try
        {
            if (r == null) return -1;
            var xml = r.ToXml();
            var m = System.Text.RegularExpressions.Regex.Match(xml, "<Data Name='BootType'>(\\d+)</Data>");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }
        catch { return -1; }
    }

    /// <summary>快速启动是否生效：HiberbootEnabled = 1 且休眠已开启。</summary>
    public static bool FastStartupEnabled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            var hiberboot = Convert.ToInt32(k?.GetValue("HiberbootEnabled") ?? 0) == 1;
            using var p = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            var hib = Convert.ToInt32(p?.GetValue("HibernateEnabled") ?? 1) == 1;
            return hiberboot && hib;
        }
        catch { return false; }
    }

    public static string Short(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}天{t.Hours}小时" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}小时{t.Minutes}分" : $"{Math.Max(0, t.Minutes)}分钟";
}
