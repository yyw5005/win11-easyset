using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public sealed record ComponentStoreReport(string ExplorerSize, string ActualSize, string SharedWithWindows, string Backups,
    string Cache, string LastCleanup, int? Reclaimable, bool? CleanupRecommended);

public sealed partial class DriverPackage : ObservableObject
{
    public required string Inf { get; init; }            // oem12.inf
    public required string OriginalName { get; init; }   // nvlddmkm.inf
    public string Provider { get; init; } = "";
    public string Class { get; init; } = "";
    public string Version { get; init; } = "";
    public string Date { get; init; } = "";
    public bool InUse { get; set; }
    public bool IsOld { get; set; }
    [ObservableProperty] private bool _isChecked;
    public string Title => $"{OriginalName}（{Inf}）";
    public string Sub => string.Join(" · ", new[] { Provider, Class, "版本 " + Version, Date }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string StateText => InUse ? "正在使用" : IsOld ? "旧版本，可删除" : "未使用";
}

public sealed record InstalledUpdate(string Id, string Description, string InstalledOn);

/// <summary>
/// 系统维护：组件存储分析与清理、SFC / DISM 系统修复、驱动备份与旧驱动清理、已安装更新、休眠与虚拟内存。
/// 全部调用 Windows 自带的 dism.exe / sfc.exe / pnputil.exe / powercfg.exe / PowerShell，实时输出到控制台。
/// </summary>
public static class MaintenanceService
{
    private static string Dism => Path.Combine(ProcessRunner.System32, "dism.exe");
    private const int TwoHours = 7_200_000;

    static MaintenanceService()
    {
        HistoryService.RegisterUndo("power", async e =>
        {
            if (e.Data.TryGetValue("hibernate", out var was))
                await SetHibernateCoreAsync(was == "on");
            else
                throw new FriendlyException("该记录无法自动撤销。");
        });
    }

    public static void EnsureRegistered() { }

    // ───────────── 组件存储 ─────────────

    public static async Task<(ComponentStoreReport? Report, string Summary)> AnalyzeComponentStoreAsync(Action<string> output, CancellationToken ct)
    {
        output("中文说明：正在分析组件存储（WinSxS 文件夹）的真实占用，通常需要 1~5 分钟。");
        var r = await ProcessRunner.RunAsync(Dism, "/Online /Cleanup-Image /AnalyzeComponentStore /English", TwoHours, null, output, ct);
        var o = r.StdOut;
        string Get(string label)
        {
            var m = Regex.Match(o, Regex.Escape(label) + @"\s*:\s*(.+)");
            return m.Success ? m.Groups[1].Value.Trim() : "无法读取";
        }
        if (!r.Ok) return (null, $"分析失败（退出码 {r.ExitCode}）。请确认以管理员身份运行。");
        var reclaim = int.TryParse(Get("Number of Reclaimable Packages"), out var n) ? n : (int?)null;
        var rec = Get("Component Store Cleanup Recommended");
        var rep = new ComponentStoreReport(
            Get("Windows Explorer Reported Size of Component Store"),
            Get("Actual Size of Component Store"),
            Get("Shared with Windows"),
            Get("Backups and Disabled Features"),
            Get("Cache and Temporary Data"),
            Get("Date of Last Cleanup"),
            reclaim,
            rec.StartsWith("Yes", StringComparison.OrdinalIgnoreCase) ? true : rec.StartsWith("No", StringComparison.OrdinalIgnoreCase) ? false : null);
        var summary = $"分析完成：实际占用 {rep.ActualSize}，其中与系统共享 {rep.SharedWithWindows}，可回收的旧组件包 {(reclaim?.ToString() ?? "未知")} 个，" +
                      (rep.CleanupRecommended == true ? "建议清理。" : rep.CleanupRecommended == false ? "暂不需要清理。" : "是否建议清理：无法读取。");
        return (rep, summary);
    }

    public static async Task<string> CleanupComponentStoreAsync(bool resetBase, Action<string> output, CancellationToken ct)
    {
        output(resetBase
            ? "中文说明：正在清理组件存储并「重置基础」（ResetBase）。完成后已安装的更新将无法卸载。"
            : "中文说明：正在清理被新版本取代的旧组件（StartComponentCleanup），不影响系统使用。");
        var args = "/Online /Cleanup-Image /StartComponentCleanup /English" + (resetBase ? " /ResetBase" : "");
        var r = await ProcessRunner.RunAsync(Dism, args, TwoHours, null, output, ct);
        var msg = r.Ok ? "组件存储清理完成。" : $"清理失败（退出码 {r.ExitCode}），详见下方原始输出。";
        Logger.Write(r.Ok ? LogLevel.Success : LogLevel.Error, (resetBase ? "组件存储深度清理（ResetBase）：" : "组件存储清理：") + msg);
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = resetBase ? "组件存储深度清理（ResetBase）" : "组件存储清理", FromLabel = "—", ToLabel = r.Ok ? "完成" : "失败" });
        return msg;
    }

    // ───────────── 系统修复 ─────────────

    /// <summary>SFC 系统文件检查（sfc /scannow）。sfc 重定向输出时使用 UTF-16 编码。</summary>
    public static async Task<string> RunSfcAsync(Action<string> output, CancellationToken ct)
    {
        output("中文说明：SFC 系统文件检查会校验并修复受保护的系统文件，通常需要 10~30 分钟，请不要关闭本程序。");
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "sfc.exe"), "/scannow", TwoHours, Encoding.Unicode,
            line => output(line.Replace("\0", "")), ct);
        var o = r.StdOut.Replace("\0", "");
        string summary;
        if (Regex.IsMatch(o, "did not find any integrity violations|未找到任何完整性冲突|未发现任何完整性冲突", RegexOptions.IgnoreCase))
            summary = "检查完成：没有发现损坏的系统文件。";
        else if (Regex.IsMatch(o, "successfully repaired|成功修复", RegexOptions.IgnoreCase))
            summary = "检查完成：发现损坏的文件并已成功修复，建议重启电脑。";
        else if (Regex.IsMatch(o, "unable to fix|无法修复", RegexOptions.IgnoreCase))
            summary = "检查完成：发现损坏的文件但部分无法修复。建议先运行「DISM 修复系统映像」，再重新运行 SFC。";
        else if (Regex.IsMatch(o, "pending|挂起|重新启动", RegexOptions.IgnoreCase))
            summary = "有挂起的系统修复操作，请重启电脑后再运行。";
        else
            summary = r.Ok ? "SFC 已结束，请查看下方原始输出。" : $"SFC 执行失败（退出码 {r.ExitCode}），请确认以管理员身份运行。";
        Logger.Info("SFC 系统文件检查：" + summary);
        return summary;
    }

    /// <summary>DISM 检查（ScanHealth）或修复（RestoreHealth）系统映像。</summary>
    public static async Task<string> RunDismHealthAsync(bool restore, Action<string> output, CancellationToken ct)
    {
        output(restore
            ? "中文说明：DISM 修复系统映像（RestoreHealth）会通过 Windows 更新下载正常文件替换损坏组件，需要联网，通常 10~30 分钟。"
            : "中文说明：DISM 检查系统映像（ScanHealth）只检查组件存储是否损坏，不做修改。");
        var r = await ProcessRunner.RunAsync(Dism, $"/Online /Cleanup-Image /{(restore ? "RestoreHealth" : "ScanHealth")} /English", TwoHours, null, output, ct);
        var o = r.StdOut;
        string summary;
        if (o.Contains("No component store corruption detected", StringComparison.OrdinalIgnoreCase)) summary = "检查完成：组件存储没有损坏。";
        else if (o.Contains("The restore operation completed successfully", StringComparison.OrdinalIgnoreCase)) summary = "修复完成：系统映像已修复，建议再运行一次 SFC 并重启。";
        else if (o.Contains("component store is repairable", StringComparison.OrdinalIgnoreCase)) summary = "检查完成：组件存储有损坏但可以修复，请运行「DISM 修复系统映像」。";
        else if (o.Contains("source files could not be found", StringComparison.OrdinalIgnoreCase)) summary = "修复失败：找不到修复所需的源文件（需要联网或 Windows 安装镜像）。";
        else summary = r.Ok ? "DISM 已结束，请查看下方原始输出。" : $"DISM 执行失败（退出码 {r.ExitCode}），请确认以管理员身份运行。";
        Logger.Info((restore ? "DISM 修复系统映像：" : "DISM 检查系统映像：") + summary);
        return summary;
    }

    // ───────────── 驱动 ─────────────

    private sealed class DrvDto
    {
        public string? Driver { get; set; }
        public string? OriginalFileName { get; set; }
        public string? ProviderName { get; set; }
        public string? ClassName { get; set; }
        public string? Version { get; set; }
        public string? Date { get; set; }
    }

    /// <summary>读取第三方驱动包（Get-WindowsDriver），并标记正在使用的（Win32_PnPSignedDriver）与旧版本。</summary>
    public static async Task<List<DriverPackage>> LoadDriversAsync()
    {
        const string script = """
            $d = Get-WindowsDriver -Online -ErrorAction Stop | ForEach-Object { [pscustomobject]@{ Driver=$_.Driver; OriginalFileName=[IO.Path]::GetFileName($_.OriginalFileName);
              ProviderName=$_.ProviderName; ClassName=$_.ClassName; Version=[string]$_.Version; Date=$(if($_.Date){$_.Date.ToString('yyyy-MM-dd')}else{''}) } }
            $used = @(Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue | Where-Object { $_.InfName } | ForEach-Object { $_.InfName.ToLower() } | Sort-Object -Unique)
            [pscustomobject]@{ Drivers=@($d); Used=$used } | ConvertTo-Json -Depth 4 -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 240_000);
        var json = r.StdOut.Trim();
        if (json.Length == 0 || !json.StartsWith("{")) throw new FriendlyException("读取驱动列表失败：" + ProcessRunner.Shorten(r.StdErr.Length > 0 ? r.StdErr : r.StdOut));
        using var doc = JsonDocument.Parse(json);
        var drivers = doc.RootElement.GetProperty("Drivers").Deserialize<List<DrvDto>>() ?? new();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("Used", out var u) && u.ValueKind == JsonValueKind.Array)
            foreach (var x in u.EnumerateArray()) if (x.GetString() is { } s) used.Add(s);
        var list = drivers.Where(d => !string.IsNullOrEmpty(d.Driver)).Select(d => new DriverPackage
        {
            Inf = d.Driver!,
            OriginalName = d.OriginalFileName ?? "",
            Provider = d.ProviderName ?? "",
            Class = d.ClassName ?? "",
            Version = d.Version ?? "",
            Date = d.Date ?? "",
            InUse = used.Contains(d.Driver!),
        }).ToList();
        // 同一个原始 inf 名称有多个包：未使用且版本不是最新的，视为旧版本
        foreach (var g in list.GroupBy(d => (d.OriginalName.ToLowerInvariant(), d.Provider.ToLowerInvariant())).Where(g => g.Count() > 1))
        {
            var newest = g.OrderByDescending(d => Version.TryParse(d.Version, out var v) ? v : new Version(0, 0)).First();
            foreach (var d in g)
                if (!d.InUse && d != newest) { d.IsOld = true; d.IsChecked = true; }
        }
        return list.OrderByDescending(d => d.IsOld).ThenBy(d => d.Class).ThenBy(d => d.OriginalName).ToList();
    }

    public static async Task<string> BackupDriversAsync(string folder, Action<string> output, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        output($"中文说明：正在把所有第三方驱动导出到「{folder}」。重装系统后可用设备管理器或 pnputil 从该文件夹安装。");
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "pnputil.exe"), $"/export-driver * {ProcessRunner.QuoteArg(folder)}", TwoHours, null, output, ct);
        var msg = r.Ok ? $"驱动备份完成，保存在：{folder}" : $"驱动备份失败（退出码 {r.ExitCode}）";
        Logger.Write(r.Ok ? LogLevel.Success : LogLevel.Error, msg);
        return msg;
    }

    /// <summary>删除驱动包（不带 /force，正在使用的驱动会被系统拒绝删除）。</summary>
    public static async Task<(int Ok, int Fail)> DeleteDriversAsync(IEnumerable<DriverPackage> items, Action<string> output, CancellationToken ct)
    {
        int ok = 0, fail = 0;
        foreach (var d in items)
        {
            if (ct.IsCancellationRequested) break;
            if (d.InUse) { output($"跳过 {d.Title}：正在使用"); fail++; continue; }
            output($"正在删除 {d.Title}…");
            var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "pnputil.exe"), $"/delete-driver {d.Inf}", 120_000, null, output, ct);
            if (r.Ok) { ok++; output($"已删除 {d.Title}"); }
            else { fail++; output($"删除失败 {d.Title}（退出码 {r.ExitCode}，可能仍有设备在使用）"); }
        }
        if (ok > 0)
        {
            HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"删除旧驱动包 {ok} 个", FromLabel = "存在", ToLabel = "已删除" });
            Logger.Success($"删除旧驱动包：成功 {ok} 个，失败 {fail} 个");
        }
        return (ok, fail);
    }

    // ───────────── 已安装更新 ─────────────

    public static async Task<List<InstalledUpdate>> LoadUpdatesAsync()
    {
        const string script = """
            $h = Get-HotFix -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Id=$_.HotFixID; Description=$_.Description;
              InstalledOn=$(if($_.InstalledOn){$_.InstalledOn.ToString('yyyy-MM-dd')}else{''}) } }
            if ($h) { @($h) | ConvertTo-Json -Compress } else { '[]' }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        var json = r.StdOut.Trim();
        if (json.StartsWith("{")) json = "[" + json + "]";
        if (!json.StartsWith("[")) throw new FriendlyException("读取已安装更新失败：" + ProcessRunner.Shorten(r.StdErr));
        var list = JsonSerializer.Deserialize<List<InstalledUpdate>>(json) ?? new();
        return list.Select(u => u with { Description = TranslateKind(u.Description) })
            .OrderByDescending(u => u.InstalledOn).ToList();
    }

    private static string TranslateKind(string d) => d switch
    {
        "Update" => "更新",
        "Security Update" => "安全更新",
        "Hotfix" => "修补程序",
        _ => d,
    };

    /// <summary>用系统自带的 wusa 卸载更新（会弹出系统确认窗口）。</summary>
    public static void UninstallUpdate(InstalledUpdate u)
    {
        var kb = Regex.Match(u.Id, @"\d+").Value;
        if (kb.Length == 0) throw new FriendlyException("无法识别更新编号。");
        ProcessRunner.ShellOpen(Path.Combine(ProcessRunner.System32, "wusa.exe"), $"/uninstall /kb:{kb}");
        Logger.Info($"已启动卸载更新 {u.Id}");
    }

    /// <summary>
    /// Windows 更新代理查询结果。
    /// Required：「需要安装」的更新（不含可选更新与病毒库定义更新），只有它参与体检扣分；
    /// Optional：可选更新（BrowseOnly=1，例如预览版累积更新、.NET 预览），只作提示；
    /// Definitions：Defender 病毒库等定义更新（系统会自动安装），只计数不扣分。
    /// 标题各最多保留 5 条，供用户与「设置 → Windows 更新」核对。
    /// </summary>
    public sealed record PendingUpdates(int Required, IReadOnlyList<string> RequiredTitles,
        int Optional, IReadOnlyList<string> OptionalTitles, int Definitions);

    /// <summary>「定义更新」分类（Definition Updates）的固定分类 ID。</summary>
    private const string DefinitionUpdatesCategory = "E0789628-CE08-4437-BE74-2495B842F43B";

    /// <summary>通过 Windows 更新代理查询待安装的软件更新（需要联网，可能较慢）。Result 为 null 表示无法读取。</summary>
    public static async Task<(PendingUpdates? Result, string Note)> CountPendingUpdatesAsync()
    {
        // 只查「软件」类更新，驱动更新由驱动页单独查询（DriverUpdateService，条件不变）。
        // 逐条分类：BrowseOnly=1 为可选更新；分类含「定义更新」的为病毒库定义，二者都不算「待安装」。
        var script = """
            try {
              $s = New-Object -ComObject Microsoft.Update.Session
              $r = $s.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Software'")
              $req = @(); $opt = @(); $def = 0
              foreach ($u in $r.Updates) {
                $isDef = $false
                foreach ($c in $u.Categories) { if ($c.CategoryID -ieq '__DEF__') { $isDef = $true } }
                $bo = $false; try { $bo = [bool]$u.BrowseOnly } catch { }
                if ($isDef) { $def++ }
                elseif ($bo) { $opt += [string]$u.Title }
                else { $req += [string]$u.Title }
              }
              'JSON:' + (@{ Req = @($req); Opt = @($opt); Def = $def } | ConvertTo-Json -Compress -Depth 3)
            } catch { 'ERR:' + $_.Exception.Message }
            """.Replace("__DEF__", DefinitionUpdatesCategory);
        try
        {
            var r = await ProcessRunner.PowerShellAsync(script, 150_000);
            var o = r.StdOut.Trim();
            var at = o.IndexOf("JSON:", StringComparison.Ordinal);
            if (at >= 0)
            {
                using var doc = JsonDocument.Parse(o[(at + 5)..].Trim());
                var root = doc.RootElement;
                static List<string> Titles(JsonElement root, string name)
                {
                    var list = new List<string>();
                    if (!root.TryGetProperty(name, out var e)) return list;
                    if (e.ValueKind == JsonValueKind.Array)
                        list.AddRange(e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? ""));
                    else if (e.ValueKind == JsonValueKind.String) list.Add(e.GetString() ?? "");
                    return list.Where(t => t.Length > 0).ToList();
                }
                var req = Titles(root, "Req");
                var opt = Titles(root, "Opt");
                var def = root.TryGetProperty("Def", out var d) && d.TryGetInt32(out var dn) ? dn : 0;
                return (new PendingUpdates(req.Count, req.Take(5).ToList(), opt.Count, opt.Take(5).ToList(), def),
                    "来自 Windows 更新代理的实时查询");
            }
            return (null, "无法读取：" + (o.Contains("ERR:") ? o[(o.IndexOf("ERR:") + 4)..].Trim() : "Windows 更新服务没有返回结果"));
        }
        catch (Exception e)
        {
            return (null, "无法读取：" + e.Message);
        }
    }

    /// <summary>等待重启的来源说明（与 IsRebootPending 判定逻辑一致，只用于在详情里显示是哪一项）。</summary>
    public static string RebootPendingSource()
    {
        var parts = new List<string>();
        if (RegistryHelper.KeyExists(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            parts.Add("Windows 更新");
        if (RegistryHelper.KeyExists(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            parts.Add("组件服务（CBS）");
        return string.Join("、", parts);
    }

    public static bool IsRebootPending() =>
        RegistryHelper.KeyExists(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") ||
        RegistryHelper.KeyExists(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");

    // ───────────── 休眠与虚拟内存 ─────────────

    public static bool? IsHibernateEnabled()
    {
        var v = RegistryHelper.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
        return v == null ? null : v != 0;
    }

    /// <summary>系统盘根目录下隐藏系统文件的大小（hiberfil.sys / pagefile.sys / swapfile.sys）。读不到返回 null。</summary>
    public static long? SystemFileSize(string name)
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var fi = new DirectoryInfo(root).EnumerateFiles(name, new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }).FirstOrDefault();
            return fi?.Length;
        }
        catch { return null; }
    }

    public static async Task SetHibernateAsync(bool on)
    {
        var was = IsHibernateEnabled();
        await SetHibernateCoreAsync(on);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "power", Title = "休眠功能", FromLabel = was == true ? "开启" : "关闭", ToLabel = on ? "开启" : "关闭",
            Data = new() { ["hibernate"] = was == true ? "on" : "off" },
        });
    }

    private static async Task SetHibernateCoreAsync(bool on)
    {
        await ProcessRunner.RunCheckedAsync(Path.Combine(ProcessRunner.System32, "powercfg.exe"), on ? "/hibernate on" : "/hibernate off", on ? "开启休眠" : "关闭休眠");
        Logger.Success(on ? "已开启休眠" : "已关闭休眠（hiberfil.sys 已删除，快速启动随之失效）");
    }

    public sealed record PageFileInfo(bool? AutoManaged, List<(string Name, int AllocatedMb, int CurrentMb, int PeakMb)> Files);

    public static PageFileInfo ReadPageFile()
    {
        var auto = Wmi.First(@"root\CIMV2", "SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem", "AutomaticManagedPagefile") as bool?;
        var files = Wmi.Query(@"root\CIMV2", "SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage")
            .Select(d => (Convert.ToString(d.GetValueOrDefault("Name")) ?? "", Convert.ToInt32(d.GetValueOrDefault("AllocatedBaseSize") ?? 0),
                Convert.ToInt32(d.GetValueOrDefault("CurrentUsage") ?? 0), Convert.ToInt32(d.GetValueOrDefault("PeakUsage") ?? 0)))
            .ToList();
        return new PageFileInfo(auto, files);
    }

    public static async Task SetPageFileAutoAsync()
    {
        var r = await ProcessRunner.PowerShellAsync(
            "try { Get-CimInstance Win32_ComputerSystem | Set-CimInstance -Property @{AutomaticManagedPagefile=$true} -ErrorAction Stop; 'OK' } catch { 'ERR:' + $_.Exception.Message }");
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("设置失败：" + r.StdOut.Trim());
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "虚拟内存改为系统自动管理", FromLabel = "手动", ToLabel = "自动（重启后生效）" });
        Logger.Success("虚拟内存已改为系统自动管理，重启后生效");
    }
}
