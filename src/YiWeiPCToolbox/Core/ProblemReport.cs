using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.8.0 崩溃兜底与「问题报告」。
/// • 程序崩溃（未处理异常）时把完整异常写到 logs\crash-时间.txt，下次启动提示一次。
/// • 「导出问题报告」把最近 3 天日志、崩溃记录、系统与程序信息、最近 50 条操作历史（只有标题和时间，不含注册表快照）打包成 zip 放到桌面。
///   不包含任何密码、Wi-Fi 密钥、浏览器数据；用户目录路径替换成 %USERPROFILE%。
/// </summary>
public static class ProblemReport
{
    /// <summary>导出前给用户看的内容清单。</summary>
    public const string Contents =
        "• 最近 3 天的程序日志和崩溃记录\n" +
        "• 系统版本（是否 LTSC）、本程序版本、.NET 运行时、显卡名称、内存大小、屏幕数量与缩放\n" +
        "• 本程序的设置（主题、任务栏效果等，不含任何账号密码）\n" +
        "• 最近 50 条操作历史（只有时间、标题和「修改前 → 修改后」，不含注册表内容）\n\n" +
        "不包含：密码、Wi-Fi 密钥、浏览器数据、个人文件。用户文件夹路径会替换成 %USERPROFILE%。";

    /// <summary>记录一次崩溃（未处理异常）。不能抛出任何异常。</summary>
    public static void WriteCrash(Exception? e, string source)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{AppInfo.AppName} {AppInfo.VersionText} 崩溃记录");
            sb.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"来源：{source}");
            sb.AppendLine($"系统：{RuntimeInformation.OSDescription}（内部版本 {Environment.OSVersion.Version.Build}）");
            sb.AppendLine();
            sb.AppendLine(e?.ToString() ?? "（没有异常信息）");
            File.WriteAllText(Path.Combine(AppInfo.LogDir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.txt"), Scrub(sb.ToString()), Encoding.UTF8);
        }
        catch { }
    }

    /// <summary>比 since 更新的崩溃记录文件（用于启动时提示）。</summary>
    public static List<FileInfo> CrashesSince(DateTime? since)
    {
        try
        {
            return new DirectoryInfo(AppInfo.LogDir).EnumerateFiles("crash-*.txt")
                .Where(f => since == null || f.LastWriteTime > since.Value)
                .OrderByDescending(f => f.LastWriteTime).ToList();
        }
        catch { return new(); }
    }

    /// <summary>生成问题报告 zip，返回文件路径。</summary>
    public static async Task<string> ExportAsync()
    {
        var info = await Task.Run(BuildSystemInfo);
        var history = HistoryService.Entries.Take(50).Select(h => new
        {
            时间 = h.Time.ToString("yyyy-MM-dd HH:mm:ss"),
            类型 = h.Kind,
            标题 = h.Title,
            修改 = h.Change,
            已撤销 = h.Undone,
        }).ToList();
        var historyJson = JsonSerializer.Serialize(history, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        return await Task.Run(() =>
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop)) desktop = AppInfo.DataDir;
            var path = Path.Combine(desktop, $"一维PC工具箱-问题报告-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);
            void AddText(string name, string text)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(true));
                w.Write(text);
            }
            AddText("系统与程序信息.txt", info);
            AddText("最近操作历史.json", Scrub(historyJson));
            try
            {
                if (File.Exists(AppInfo.SettingsFile)) AddText("程序设置.json", Scrub(File.ReadAllText(AppInfo.SettingsFile)));
            }
            catch { }
            var cutoff = DateTime.Now.Date.AddDays(-2);
            foreach (var f in new DirectoryInfo(AppInfo.LogDir).EnumerateFiles())
            {
                var isLog = f.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) && f.LastWriteTime >= cutoff;
                var isCrash = f.Name.StartsWith("crash-", StringComparison.OrdinalIgnoreCase) && f.LastWriteTime >= DateTime.Now.AddDays(-30);
                if (!isLog && !isCrash) continue;
                try
                {
                    // 日志正在被写入，用共享读取
                    using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var r = new StreamReader(fs);
                    AddText("logs/" + f.Name, Scrub(r.ReadToEnd()));
                }
                catch { }
            }
            Logger.Success("已导出问题报告：" + path);
            return path;
        });
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();

    private static string BuildSystemInfo()
    {
        var sb = new StringBuilder();
        void L(string k, string? v) => sb.AppendLine($"{k}：{(string.IsNullOrWhiteSpace(v) ? "无法读取" : v)}");
        const string nt = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        L("报告时间", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        L("程序版本", AppInfo.VersionText);
        L("程序位置", Environment.ProcessPath);
        L("系统名称", RegistryHelper.GetString(nt, "ProductName"));
        L("版本类型（EditionID）", RegistryHelper.GetString(nt, "EditionID"));
        L("是否 LTSC", SystemActions.IsLtsc ? "是" : "否");
        L("功能更新版本", RegistryHelper.GetString(nt, "DisplayVersion") ?? RegistryHelper.GetString(nt, "ReleaseId"));
        L("内部版本", $"{SystemActions.OsBuild}.{RegistryHelper.GetDword(nt, "UBR")}");
        L("系统描述", RuntimeInformation.OSDescription);
        L(".NET 运行时", RuntimeInformation.FrameworkDescription);
        L("进程架构", RuntimeInformation.ProcessArchitecture.ToString());
        L("管理员权限", SystemActions.IsAdmin() ? "是" : "否");
        L("界面语言", System.Globalization.CultureInfo.CurrentUICulture.Name);
        try
        {
            L("屏幕数量", GetSystemMetrics(80).ToString()); // SM_CMONITORS
            L("主屏缩放", $"{GetDpiForSystem() * 100 / 96}%");
        }
        catch { L("屏幕数量", null); }
        try
        {
            var gpus = Wmi.Query(@"root\cimv2", "SELECT Name, DriverVersion FROM Win32_VideoController", 10_000)
                .Select(r => $"{r.GetValueOrDefault("Name")}（驱动 {r.GetValueOrDefault("DriverVersion")}）");
            L("显卡", string.Join("；", gpus));
        }
        catch { L("显卡", null); }
        try
        {
            var mem = Wmi.Query(@"root\cimv2", "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", 10_000).FirstOrDefault();
            L("内存", mem != null && double.TryParse(mem.GetValueOrDefault("TotalPhysicalMemory")?.ToString(), out var m) ? $"{m / 1073741824:0.0} GB" : null);
        }
        catch { L("内存", null); }
        var s = AppSettings.Current;
        L("任务栏效果", $"{s.TaskbarMode}（最大化：{s.TaskbarMaximizedMode}，开始菜单：{s.TaskbarStartMode}，间隔 {s.TaskbarKeepAliveMs} ms，引擎{(Services.TaskbarEngine.IsRunning ? "运行中" : "未运行")}）");
        L("悬浮监控", s.FloatingMonitor ? $"开（{s.FloatingMode}）" : "关");
        L("操作历史条数", HistoryService.Entries.Count.ToString());
        return Scrub(sb.ToString());
    }

    /// <summary>把用户目录替换成 %USERPROFILE%，避免报告里出现用户名。</summary>
    private static string Scrub(string text)
    {
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            var user = Environment.UserName;
            if (user.Length >= 3) text = text.Replace("\\" + user + "\\", "\\%USERNAME%\\", StringComparison.OrdinalIgnoreCase);
        }
        catch { }
        return text;
    }
}
