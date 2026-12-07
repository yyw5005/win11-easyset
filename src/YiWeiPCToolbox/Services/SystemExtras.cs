using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

// ═════════════════════════════ 开机时间分析 ═════════════════════════════

public sealed record BootRecord(DateTime Time, long BootMs, long MainPathMs, long PostBootMs);
public sealed record BootDegradation(DateTime Time, string Kind, string Name, long TotalMs, long DegradeMs);

/// <summary>
/// 开机时间分析：读取 Windows 自带的「诊断-性能」事件日志（Microsoft-Windows-Diagnostics-Performance/Operational）。
/// 事件 100 记录每次开机用时；101~110 记录拖慢开机的程序、驱动和服务。读取需要管理员权限。
/// </summary>
public static class BootAnalysisService
{
    private const string Log = "Microsoft-Windows-Diagnostics-Performance/Operational";

    private static Dictionary<string, string> Data(EventRecord e)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (Match m in Regex.Matches(e.ToXml(), @"<Data Name='([^']+)'>([^<]*)</Data>"))
                d[m.Groups[1].Value] = WebUtility.HtmlDecode(m.Groups[2].Value);
        }
        catch { }
        return d;
    }

    private static long L(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) && long.TryParse(v, out var n) ? n : 0;

    public static (List<BootRecord> Boots, string? Error) ReadBoots(int max)
    {
        var list = new List<BootRecord>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(Log, PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true });
            for (var i = 0; i < max; i++)
            {
                using var e = reader.ReadEvent();
                if (e == null) break;
                var d = Data(e);
                var boot = L(d, "BootTime");
                if (boot <= 0) continue;
                list.Add(new BootRecord(e.TimeCreated ?? DateTime.MinValue, boot, L(d, "MainPathBootTime"), L(d, "BootPostBootTime")));
            }
            return (list, null);
        }
        catch (UnauthorizedAccessException) { return (list, "需要以管理员身份运行才能读取开机记录"); }
        catch (EventLogNotFoundException) { return (list, "本机没有「诊断-性能」日志"); }
        catch (Exception e) { return (list, "无法读取：" + e.Message); }
    }

    public static (List<BootDegradation> Items, string? Error) ReadDegradations(int max)
    {
        var list = new List<BootDegradation>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(Log, PathType.LogName, "*[System[(EventID>=101 and EventID<=110)]]") { ReverseDirection = true });
            for (var i = 0; i < max * 3 && list.Count < max; i++)
            {
                using var e = reader.ReadEvent();
                if (e == null) break;
                var d = Data(e);
                var kind = e.Id switch
                {
                    101 => "程序", 102 => "驱动", 103 => "服务", 104 => "设备", 105 => "核心组件", 106 => "后台优化", 107 => "应用程序", 108 => "缓存", 109 => "设备", 110 => "登录",
                    _ => "其他",
                };
                var name = d.GetValueOrDefault("FriendlyName") is { Length: > 0 } f ? f : d.GetValueOrDefault("Name") ?? d.GetValueOrDefault("FileName") ?? "未知";
                list.Add(new BootDegradation(e.TimeCreated ?? DateTime.MinValue, kind, name, L(d, "TotalTime"), L(d, "DegradationTime")));
            }
            return (list, null);
        }
        catch (UnauthorizedAccessException) { return (list, "需要以管理员身份运行"); }
        catch (EventLogNotFoundException) { return (list, "本机没有「诊断-性能」日志"); }
        catch (Exception e) { return (list, "无法读取：" + e.Message); }
    }
}

// ═════════════════════════════ 其他系统功能 ═════════════════════════════

public sealed record NetStep(string Title, Controls.StepState State, string Detail, string? FixLabel = null, Func<Task<string?>>? Fix = null);

public sealed record SlimItem(string Id, string Title, string Desc, long? Size, string Status, string? ActionLabel, bool Danger = false);

public sealed record PrivacyItem(string Id, string Title, string Desc, int? Count, bool Undoable);
public sealed record PrivacyCleanResult(string Message, List<string> Cleaned, List<string> Locked, Dictionary<string, string> Failed);

public sealed record KnownFolder(string Name, Guid Id, string DefaultName, string Current);

public sealed record LockInfo(int Pid, string App, string Service);

public sealed record WifiProfile(string Name, string File);

public sealed record WifiNetwork(string Ssid, int Signal, string Auth);

public sealed record DiskBenchResult(string Name, double MBps, string Note);

public sealed record ActivationInfo(string Os, string Name, string Description, int LicenseStatus, string StatusText, string PartialKey, string Channel, int GraceMinutes, string? Error);

/// <summary>
/// v1.5 新增的系统工具实现：全部使用 Windows 自带的命令、接口和注册表，不下载、不内置任何第三方程序。
/// 修改系统的操作都写入「操作历史」：注册表修改先快照、可撤销；命令类修改记录原值并注册对应的撤销方法；
/// 删除文件等无法撤销的操作在确认框里事先说明，并以「不可撤销」记入历史。
/// </summary>
public static partial class SystemExtras
{
    private static string Sys(string exe) => Path.Combine(ProcessRunner.System32, exe);

    private static void OneWay(string title, string to, string from = "—") =>
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = title, FromLabel = from, ToLabel = to });

    static SystemExtras()
    {
        // 电源设置索引（混合睡眠等）：恢复原来的交流 / 直流值
        HistoryService.RegisterUndo("powercfg_idx", async e =>
        {
            var sub = e.Data["sub"]; var set = e.Data["set"];
            await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setacvalueindex SCHEME_CURRENT {sub} {set} {e.Data["ac"]}", "恢复电源设置");
            await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setdcvalueindex SCHEME_CURRENT {sub} {set} {e.Data["dc"]}", "恢复电源设置");
            await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/setactive SCHEME_CURRENT");
        });
        // 休眠文件类型
        HistoryService.RegisterUndo("hibertype", async e =>
            await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), "/h /type " + e.Data["type"], "恢复休眠文件类型"));
        // 保留存储
        HistoryService.RegisterUndo("reservedstorage", async e =>
            await ProcessRunner.RunCheckedAsync(Sys("dism.exe"), "/Online /Set-ReservedStorageState /State:" + e.Data["state"], "恢复保留存储", 600_000));
        // CompactOS
        HistoryService.RegisterUndo("compactos", async e =>
            await ProcessRunner.RunCheckedAsync(Sys("compact.exe"), "/compactos:" + e.Data["mode"], "恢复系统压缩状态", 3600_000));
        // 用户文件夹位置
        HistoryService.RegisterUndo("knownfolder", async e =>
        {
            var id = Guid.Parse(e.Data["id"]);
            var old = e.Data["old"];
            var cur = e.Data["new"];
            if (e.Data.GetValueOrDefault("moved") == "1") await MoveFilesAsync(cur, old, null);
            SetKnownFolder(id, old);
        });
        // Wi-Fi 配置：从导出的 xml 加回来
        HistoryService.RegisterUndo("wlanprofile", async e =>
        {
            var file = e.Data["file"];
            if (!File.Exists(file)) throw new FriendlyException("Wi-Fi 配置备份文件不存在，无法撤销。");
            await ProcessRunner.RunCheckedAsync(Sys("netsh.exe"), $"wlan add profile filename={ProcessRunner.QuoteArg(file)} user=all", "恢复 Wi-Fi 配置");
        });
        // 设备启用 / 禁用（触摸屏）
        HistoryService.RegisterUndo("pnpdevice", async e =>
        {
            var ids = e.Data["ids"].Split('|', StringSplitOptions.RemoveEmptyEntries);
            var verb = e.Data["enabled"] == "1" ? "Enable-PnpDevice" : "Disable-PnpDevice";
            var r = await ProcessRunner.PowerShellAsync(string.Join(";", ids.Select(i => $"{verb} -InstanceId '{i.Replace("'", "''")}' -Confirm:$false -ErrorAction Stop")) + ";'OK'", 60_000);
            if (!r.StdOut.Contains("OK")) throw new FriendlyException("恢复设备状态失败：" + ProcessRunner.Shorten(r.Combined));
        });
        // 受控文件夹访问：恢复原来的设置
        HistoryService.RegisterUndo("mpcfa", async e =>
        {
            var r = await ProcessRunner.PowerShellAsync($"try {{ Set-MpPreference -EnableControlledFolderAccess {e.Data["old"]} -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", 60_000);
            if (!r.StdOut.Contains("OK")) throw new FriendlyException("恢复失败：" + r.StdOut.Trim());
        });
        // 网卡 IP：恢复为自动获取
        HistoryService.RegisterUndo("netip_dhcp", async e => await SetDhcpAsync(int.Parse(e.Data["ifindex"]), record: false));
    }

    public static void EnsureRegistered() { }

    // ───────────────────────── 断网诊断 ─────────────────────────

    /// <summary>按「网卡 → 连接 → IP → 网关 → DNS → 外网 → 代理 / hosts」逐步检查，每一步都是实际测量。</summary>
    public static async IAsyncEnumerable<NetStep> DiagnoseNetworkAsync()
    {
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                        && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                        && !n.Description.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                        && !n.Description.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (nics.Count == 0)
        {
            yield return new NetStep("网卡", Controls.StepState.Fail, "没有找到可用的网卡，可能是网卡驱动没有安装或被禁用。", "检查驱动", () => { Shell.Navigate(typeof(Views.Pages.DriverPage)); return Task.FromResult<string?>(null); });
            yield break;
        }
        yield return new NetStep("网卡", Controls.StepState.Done, string.Join("；", nics.Take(3).Select(n => $"{n.Name}（{n.Description}）")));

        var up = nics.Where(n => n.OperationalStatus == OperationalStatus.Up).ToList();
        if (up.Count == 0)
        {
            yield return new NetStep("连接", Controls.StepState.Fail, "所有网卡都未连接：请检查网线是否插好，或在右下角连接 Wi-Fi。", "打开网络设置", () => { ProcessRunner.ShellOpen("ms-settings:network"); return Task.FromResult<string?>(null); });
            yield break;
        }
        yield return new NetStep("连接", Controls.StepState.Done, "已连接：" + string.Join("、", up.Select(n => n.Name)));

        var ipv4 = up.SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => (n, a.Address)))
                     .Where(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).ToList();
        var good = ipv4.Where(x => !x.Address.ToString().StartsWith("169.254.")).ToList();
        if (good.Count == 0)
        {
            yield return new NetStep("IP 地址", Controls.StepState.Fail, ipv4.Count > 0 ? "只拿到 169.254 开头的地址：没有从路由器获取到 IP（DHCP 失败）。" : "没有 IPv4 地址。",
                "重新获取 IP", async () =>
                {
                    await ProcessRunner.RunAsync(Sys("ipconfig.exe"), "/release", 60_000);
                    await ProcessRunner.RunAsync(Sys("ipconfig.exe"), "/renew", 90_000);
                    return "已重新获取 IP，请重新诊断。";
                });
            yield break;
        }
        yield return new NetStep("IP 地址", Controls.StepState.Done, string.Join("；", good.Select(g => $"{g.n.Name}：{g.Address}")));

        var gw = up.SelectMany(n => n.GetIPProperties().GatewayAddresses.Select(g => g.Address))
                   .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        if (gw == null)
            yield return new NetStep("路由器（网关）", Controls.StepState.Warn, "没有默认网关，可能连接的是不能上网的局域网。");
        else
        {
            var ok = false; long ms = 0;
            using (var p = new Ping())
                for (var i = 0; i < 3 && !ok; i++)
                {
                    try { var r = await p.SendPingAsync(gw, 1000); ok = r.Status == IPStatus.Success; ms = r.RoundtripTime; } catch { }
                }
            yield return ok ? new NetStep("路由器（网关）", Controls.StepState.Done, $"{gw} 响应正常，延迟 {ms} ms")
                            : new NetStep("路由器（网关）", Controls.StepState.Warn, $"{gw} 没有响应 ping（部分路由器会屏蔽 ping，不一定是故障）。");
        }

        string? dnsErr = null;
        var dnsSw = Stopwatch.StartNew();
        try
        {
            var t = Dns.GetHostAddressesAsync("www.baidu.com");
            if (await Task.WhenAny(t, Task.Delay(5000)) != t) dnsErr = "解析超时";
            else if (t.Result.Length == 0) dnsErr = "没有解析结果";
        }
        catch (Exception e) { dnsErr = e.Message; }
        if (dnsErr != null)
        {
            yield return new NetStep("DNS 域名解析", Controls.StepState.Fail, $"无法解析 www.baidu.com（{dnsErr}）：DNS 服务器可能有问题。", "刷新 DNS 缓存",
                async () => { await ProcessRunner.RunAsync(Sys("ipconfig.exe"), "/flushdns"); return "已刷新 DNS 缓存。还不行可以在「网络修复与设置」里换一个 DNS。"; });
            yield break;
        }
        yield return new NetStep("DNS 域名解析", Controls.StepState.Done, $"解析正常（{dnsSw.ElapsedMilliseconds} ms）");

        string? webErr = null;
        var webSw = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseProxy = true }) { Timeout = TimeSpan.FromSeconds(8) };
            var txt = await http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt");
            if (!txt.Contains("Microsoft Connect Test")) webErr = "返回内容被篡改（可能连接的是需要网页登录的 Wi-Fi）";
        }
        catch (Exception e)
        {
            // 微软探测地址不通时再试一个国内常用站点
            try
            {
                using var http2 = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                using var resp = await http2.GetAsync("https://www.baidu.com/", HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) webErr = $"访问失败（HTTP {(int)resp.StatusCode}）";
            }
            catch { webErr = e.Message; }
        }
        yield return webErr == null
            ? new NetStep("访问网页", Controls.StepState.Done, $"可以正常访问网页（{webSw.ElapsedMilliseconds} ms）")
            : new NetStep("访问网页", Controls.StepState.Fail, $"能解析域名，但打不开网页：{webErr}。可能是代理、防火墙或网页登录认证。", "网络一键修复",
                async () => await QuickToolsService.RepairNetworkAsync(null));

        var inet = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var proxyOn = RegistryHelper.GetDword(inet, "ProxyEnable") == 1 || (RegistryHelper.GetString(inet, "AutoConfigURL") ?? "").Length > 0;
        yield return proxyOn
            ? new NetStep("代理设置", Controls.StepState.Warn, "系统代理已开启：" + (RegistryHelper.GetString(inet, "ProxyServer") ?? RegistryHelper.GetString(inet, "AutoConfigURL") ?? "") + "。代理软件退出后没还原，会导致打不开网页。",
                "查看并处理", () => { Shell.Navigate(typeof(Views.Pages.HijackCheckPage)); return Task.FromResult<string?>(null); })
            : new NetStep("代理设置", Controls.StepState.Done, "未使用代理");
    }

    // ───────────────────────── C 盘瘦身 ─────────────────────────

    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string SysDrive => Path.GetPathRoot(Win) ?? "C:\\";
    private static string LocalApp => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static long DirSize(string dir)
    {
        long total = 0;
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts)) { try { total += f.Length; } catch { } }
        }
        catch { }
        return total;
    }

    private static readonly string[] ShaderDirs = { @"D3DSCache", @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"AMD\DxCache", @"AMD\GLCache", @"AMD\DxcCache", @"Intel\ShaderCache" };

    private static IEnumerable<string> LogFiles()
    {
        var cutoff = DateTime.Now.AddDays(-7);
        foreach (var (dir, pattern) in new[] { (Path.Combine(Win, "Logs", "CBS"), "*.*"), (Path.Combine(Win, "Logs", "DISM"), "*.*"), (Path.Combine(Win, "LiveKernelReports"), "*.dmp") })
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
            catch { continue; }
            foreach (var f in files)
            {
                // 正在使用的 CBS.log / dism.log 不动，只清理 7 天前的旧日志与归档
                var n = Path.GetFileName(f);
                if (n.Equals("CBS.log", StringComparison.OrdinalIgnoreCase) || n.Equals("dism.log", StringComparison.OrdinalIgnoreCase)) continue;
                DateTime t;
                try { t = File.GetLastWriteTime(f); } catch { continue; }
                if (t < cutoff) yield return f;
            }
        }
    }

    /// <summary>分析各项可释放空间（只读）。读不到的写「无法读取」，不做估算。</summary>
    public static async Task<List<SlimItem>> AnalyzeSlimAsync()
    {
        var list = new List<SlimItem>();
        await Task.Run(() =>
        {
            var old = Path.Combine(SysDrive, "Windows.old");
            list.Add(Directory.Exists(old)
                ? new SlimItem("winold", "旧系统文件（Windows.old）", "大版本升级后留下的旧系统，用于 10 天内回退。删除后无法再回退到旧版本。", DirSize(old), "存在", "删除", true)
                : new SlimItem("winold", "旧系统文件（Windows.old）", "大版本升级后留下的旧系统。", 0, "不存在，无需处理", null));

            var hib = MaintenanceService.SystemFileSize("hiberfil.sys");
            var hibOn = MaintenanceService.IsHibernateEnabled();
            list.Add(hibOn == true
                ? new SlimItem("hiber", "休眠文件（hiberfil.sys）", "改为「精简」类型：保留快速启动，但不能手动休眠；大约缩小到原来的一半多。可撤销。", hib, hib == null ? "大小无法读取" : "完整类型或精简类型（系统不提供查询）", "改为精简")
                : new SlimItem("hiber", "休眠文件（hiberfil.sys）", "休眠已关闭，没有休眠文件。", 0, "休眠已关闭", null));

            long shader = 0;
            foreach (var d in ShaderDirs) { var p = Path.Combine(LocalApp, d); if (Directory.Exists(p)) shader += DirSize(p); }
            list.Add(new SlimItem("shader", "显卡着色器缓存", "游戏和显卡驱动生成的缓存（D3D、NVIDIA、AMD、Intel），删除后游戏首次启动会重新生成，可能稍卡。", shader, shader > 0 ? "可清理" : "没有缓存", shader > 0 ? "清理" : null));

            long logs = 0;
            foreach (var f in LogFiles()) { try { logs += new FileInfo(f).Length; } catch { } }
            list.Add(new SlimItem("logs", "旧系统日志与内核报告", "C:\\Windows\\Logs\\CBS、DISM 中 7 天前的日志，以及 LiveKernelReports 里的内核诊断转储。", logs, logs > 0 ? "可清理" : "没有可清理的旧日志", logs > 0 ? "清理" : null));
        });

        var rs = await ProcessRunner.RunAsync(Sys("dism.exe"), "/Online /Get-ReservedStorageState", 60_000);
        var enabled = Regex.IsMatch(rs.StdOut, @"(Enabled|已启用|启用)", RegexOptions.IgnoreCase) && !Regex.IsMatch(rs.StdOut, @"(Disabled|已禁用|禁用)", RegexOptions.IgnoreCase);
        var disabled = Regex.IsMatch(rs.StdOut, @"(Disabled|已禁用|禁用)", RegexOptions.IgnoreCase);
        list.Add(!rs.Ok ? new SlimItem("reserved", "保留存储", "系统为更新预留的空间（通常约 7 GB）。", null, "无法读取（" + ProcessRunner.Shorten(rs.Combined, 60) + "）", null)
            : enabled ? new SlimItem("reserved", "保留存储", "系统为更新预留的空间（通常约 7 GB，具体大小系统不提供查询）。关闭后空间还给你，但磁盘快满时更新可能失败。可撤销；有更新正在安装时无法更改。", null, "已启用", "关闭")
            : new SlimItem("reserved", "保留存储", "系统为更新预留的空间。", 0, disabled ? "已关闭" : "状态无法识别：" + ProcessRunner.Shorten(rs.StdOut.Trim(), 60), disabled ? "重新开启" : null));

        var co = await ProcessRunner.RunAsync(Sys("compact.exe"), "/compactos:query", 60_000);
        var coText = co.StdOut.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).LastOrDefault() ?? "无法读取";
        list.Add(new SlimItem("compactos", "系统文件压缩（CompactOS）", "用 Windows 自带的 compact 压缩系统文件，可释放数 GB（压缩前无法精确预估），对性能影响很小；过程需要 10~30 分钟。可撤销（解除压缩）。",
            null, coText, "开启压缩"));
        return list;
    }

    public static async Task<string> ApplySlimAsync(string id, Action<string>? log)
    {
        switch (id)
        {
            case "winold":
            {
                // 用系统自带的磁盘清理「以前的 Windows 安装」项删除（会正确处理权限），不自己强删
                const string vc = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Previous Installations";
                if (!RegistryHelper.KeyExists(vc)) throw new FriendlyException("本机磁盘清理没有「以前的 Windows 安装」项，请在「设置 → 系统 → 存储 → 临时文件」里删除。");
                RegistryHelper.SetRaw(vc, "StateFlags0099", 2, RegistryValueKind.DWord);
                try
                {
                    log?.Invoke("> cleanmgr.exe /sagerun:99（只勾选「以前的 Windows 安装」）");
                    await ProcessRunner.RunAsync(Sys("cleanmgr.exe"), "/sagerun:99", 3600_000);
                }
                finally { try { RegistryHelper.DeleteValue(vc, "StateFlags0099"); } catch { } }
                OneWay("删除旧系统文件（Windows.old）", "已删除（不可撤销）");
                return Directory.Exists(Path.Combine(SysDrive, "Windows.old")) ? "磁盘清理已运行，但 Windows.old 仍然存在（可能部分文件正被占用），重启后再试。" : "Windows.old 已删除。";
            }
            case "hiber":
                await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), "/h /type reduced", "缩小休眠文件");
                HistoryService.Add(new HistoryEntry { Kind = "hibertype", Title = "休眠文件改为精简类型", FromLabel = "完整", ToLabel = "精简", Data = new() { ["type"] = "full" } });
                return "休眠文件已改为精简类型（快速启动仍可用，手动休眠不可用）。可在操作历史撤销。";
            case "shader":
            {
                long freed = 0; int skipped = 0;
                foreach (var d in ShaderDirs)
                {
                    var p = Path.Combine(LocalApp, d);
                    if (!Directory.Exists(p)) continue;
                    foreach (var f in Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    {
                        try { var len = new FileInfo(f).Length; File.Delete(f); freed += len; } catch { skipped++; }
                    }
                }
                OneWay("清理显卡着色器缓存", $"释放 {SystemInfoService.FormatBytes(freed)}（不可撤销，缓存会自动重新生成）");
                return $"已释放 {SystemInfoService.FormatBytes(freed)}" + (skipped > 0 ? $"，{skipped} 个文件正被占用已跳过（关闭游戏后可再清理）。" : "。");
            }
            case "logs":
            {
                long freed = 0; int skipped = 0;
                foreach (var f in LogFiles().ToList())
                {
                    try { var len = new FileInfo(f).Length; File.Delete(f); freed += len; } catch { skipped++; }
                }
                OneWay("清理旧系统日志与内核报告", $"释放 {SystemInfoService.FormatBytes(freed)}（不可撤销）");
                return $"已释放 {SystemInfoService.FormatBytes(freed)}" + (skipped > 0 ? $"，{skipped} 个文件正被占用已跳过。" : "。");
            }
            case "reserved":
            {
                var rs = await ProcessRunner.RunAsync(Sys("dism.exe"), "/Online /Get-ReservedStorageState", 60_000);
                var nowDisabled = Regex.IsMatch(rs.StdOut, @"(Disabled|已禁用|禁用)", RegexOptions.IgnoreCase);
                var target = nowDisabled ? "Enabled" : "Disabled";
                var r = await ProcessRunner.RunAsync(Sys("dism.exe"), "/Online /Set-ReservedStorageState /State:" + target, 600_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
                if (!r.Ok) throw new FriendlyException("更改保留存储失败：" + ProcessRunner.Shorten(r.Combined) + "（有更新正在安装或等待重启时无法更改）");
                HistoryService.Add(new HistoryEntry { Kind = "reservedstorage", Title = nowDisabled ? "开启保留存储" : "关闭保留存储", FromLabel = nowDisabled ? "关闭" : "开启", ToLabel = nowDisabled ? "开启" : "关闭", Data = new() { ["state"] = nowDisabled ? "Disabled" : "Enabled" } });
                return nowDisabled ? "已重新开启保留存储。" : "已关闭保留存储，空间会在系统整理后释放。可在操作历史撤销。";
            }
            case "compactos":
            {
                var before = new DriveInfo(SysDrive).AvailableFreeSpace;
                log?.Invoke("> compact.exe /compactos:always（需要 10~30 分钟，请不要关闭程序）");
                var r = await ProcessRunner.RunAsync(Sys("compact.exe"), "/compactos:always", 3 * 3600_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
                if (!r.Ok) throw new FriendlyException("系统压缩失败：" + ProcessRunner.Shorten(r.Combined));
                var after = new DriveInfo(SysDrive).AvailableFreeSpace;
                HistoryService.Add(new HistoryEntry { Kind = "compactos", Title = "开启系统文件压缩（CompactOS）", FromLabel = "未压缩", ToLabel = "已压缩", Data = new() { ["mode"] = "never" } });
                return $"系统文件压缩完成，实际多出 {SystemInfoService.FormatBytes(Math.Max(0, after - before))} 可用空间。可在操作历史撤销。";
            }
        }
        throw new FriendlyException("未知项目");
    }

    // ───────────────────────── 隐私痕迹清理 ─────────────────────────

    private static string Recent => Environment.GetFolderPath(Environment.SpecialFolder.Recent);
    private const string ExplorerCU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer";

    private static string[] RecentFiles() => Directory.Exists(Recent) ? Directory.GetFiles(Recent, "*.lnk", SearchOption.TopDirectoryOnly) : Array.Empty<string>();

    private static string[] JumpLists() => new[] { "AutomaticDestinations", "CustomDestinations" }
        .Select(d => Path.Combine(Recent, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d)).ToArray();

    private static string[] ThumbCache()
    {
        var d = Path.Combine(LocalApp, "Microsoft", "Windows", "Explorer");
        return Directory.Exists(d) ? Directory.GetFiles(d, "thumbcache_*.db") : Array.Empty<string>();
    }

    private static int RegCount(string key) => RegistryHelper.ValueNames(key).Count(n => !n.Equals("MRUList", StringComparison.OrdinalIgnoreCase) && !n.Equals("MRUListEx", StringComparison.OrdinalIgnoreCase));

    public static List<PrivacyItem> ScanPrivacy() => new()
    {
        new("recent", "最近使用的文件", "开始菜单与资源管理器「最近」里的文件记录（只删记录，不删文件本身）", Safe(() => RecentFiles().Length), false),
        new("jump", "任务栏跳转列表", "右键任务栏图标时显示的最近打开记录", Safe(() => JumpLists().Length), false),
        new("run", "「运行」对话框历史", "Win+R 输入过的命令", Safe(() => RegCount(ExplorerCU + @"\RunMRU")), true),
        new("typed", "资源管理器地址栏历史", "在地址栏输入过的路径", Safe(() => RegCount(ExplorerCU + @"\TypedPaths")), true),
        new("search", "资源管理器搜索记录", "在资源管理器里搜索过的关键词", Safe(() => RegCount(ExplorerCU + @"\WordWheelQuery")), true),
        new("thumb", "缩略图缓存", "图片、视频的预览缓存（会自动重新生成；正在使用的会跳过）", Safe(() => ThumbCache().Length), false),
        new("clip", "剪贴板历史", "Win+V 里保存的剪贴板历史（固定的项目会保留）", null, false),
    };

    private static int? Safe(Func<int> f) { try { return f(); } catch { return null; } }

    /// <summary>
    /// v1.11.0：逐项清理，返回每项结果——成功的项可以从列表里移除；系统拒绝（权限 / 组策略 / 剪贴板历史被策略关闭）的项
    /// 记为「系统已锁定」（键 privacy:{id}），以后不再默认勾选、也不再弹错误；其它失败写明原因留在列表里。
    /// </summary>
    public static async Task<PrivacyCleanResult> CleanPrivacyEachAsync(IReadOnlyCollection<string> ids)
    {
        var done = new List<string>();
        var ok = new List<string>();
        var locked = new List<string>();
        var failed = new Dictionary<string, string>();
        int Del(IEnumerable<string> files, out int denied)
        {
            var n = 0; var d = 0;
            foreach (var f in files) { try { File.Delete(f); n++; } catch (UnauthorizedAccessException) { d++; } catch { } }
            denied = d; return n;
        }
        foreach (var (id, label, unit, list) in new (string, string, string, Func<string[]>)[] { ("recent", "最近使用的文件", "条", RecentFiles), ("jump", "跳转列表", "个", JumpLists), ("thumb", "缩略图缓存", "个", ThumbCache) })
        {
            if (!ids.Contains(id)) continue;
            try
            {
                var files = list();
                var n = Del(files, out var denied);
                done.Add($"{label} {n} {unit}");
                if (files.Length > 0 && n == 0 && denied == files.Length) { locked.Add(id); LockedSettings.Mark("privacy:" + id); }
                else { ok.Add(id); LockedSettings.Clear("privacy:" + id); }
            }
            catch (Exception e) { failed[id] = e.Message; }
        }
        foreach (var (id, sub, label) in new[] { ("run", "RunMRU", "运行历史"), ("typed", "TypedPaths", "地址栏历史"), ("search", "WordWheelQuery", "搜索记录") })
        {
            if (!ids.Contains(id)) continue;
            var key = ExplorerCU + "\\" + sub;
            if (!RegistryHelper.KeyExists(key)) { ok.Add(id); continue; }
            try
            {
                await TweakEngine.RecordRegistryChangeAsync("清除" + label, "有记录", "已清除", new[] { RegTarget.Tree(key) },
                    () => { RegistryHelper.DeleteKeyTree(key); return Task.CompletedTask; });
                done.Add(label + "（可撤销）");
                ok.Add(id);
                LockedSettings.Clear("privacy:" + id);
            }
            catch (Exception e) when (LockedSettings.IsLockError(e)) { locked.Add(id); LockedSettings.Mark("privacy:" + id); }
            catch (Exception e) { failed[id] = e.Message; }
        }
        if (ids.Contains("clip"))
        {
            try
            {
                if (Windows.ApplicationModel.DataTransfer.Clipboard.ClearHistory()) { done.Add("剪贴板历史"); ok.Add("clip"); LockedSettings.Clear("privacy:clip"); }
                else { locked.Add("clip"); LockedSettings.Mark("privacy:clip"); }
            }
            catch (Exception e) { failed["clip"] = e.Message; }
        }
        var fileParts = new[] { "recent", "jump", "thumb", "clip" }.Where(ok.Contains).ToList();
        if (fileParts.Count > 0) OneWay("隐私痕迹清理", string.Join("、", done.Where(d => !d.Contains("可撤销"))) + "（不可撤销）");
        var msg = done.Count > 0 ? "已清理：" + string.Join("、", done) + "。" : "";
        if (locked.Count > 0) msg += $"{locked.Count} 项{LockedSettings.ShortText}。";
        if (failed.Count > 0) msg += $"{failed.Count} 项失败，原因写在该项下面。";
        return new PrivacyCleanResult(msg.Length > 0 ? msg : "没有需要清理的内容。", ok, locked, failed);
    }

    // ───────────────────────── 用户文件夹位置 ─────────────────────────

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    [DllImport("shell32.dll")]
    private static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] string path);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static readonly (string Name, Guid Id, string DefaultName)[] FolderDefs =
    {
        ("桌面", new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), "Desktop"),
        ("文档", new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), "Documents"),
        ("下载", new Guid("374DE290-123F-4565-9164-39C4925E467B"), "Downloads"),
        ("图片", new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"), "Pictures"),
        ("音乐", new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"), "Music"),
        ("视频", new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), "Videos"),
    };

    public static string? GetKnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private static void SetKnownFolder(Guid id, string path)
    {
        Directory.CreateDirectory(path);
        var hr = SHSetKnownFolderPath(id, 0, IntPtr.Zero, path);
        if (hr != 0) throw new FriendlyException($"系统拒绝修改文件夹位置（错误码 0x{hr:X8}）。");
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED：通知资源管理器刷新
    }

    public static List<KnownFolder> ReadFolders() =>
        FolderDefs.Select(f => new KnownFolder(f.Name, f.Id, f.DefaultName, GetKnownFolder(f.Id) ?? "无法读取")).ToList();

    public static string DefaultFolderPath(string defaultName) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), defaultName);

    /// <summary>把文件夹改到新位置（可选同时移动现有文件）。写入操作历史，撤销时改回原位置并把文件搬回去。</summary>
    public static async Task<string> MoveFolderAsync(KnownFolder f, string target, bool moveFiles, Action<string>? log)
    {
        target = Path.GetFullPath(target.Trim());
        var cur = f.Current;
        if (string.Equals(target.TrimEnd('\\'), cur.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new FriendlyException("新位置与当前位置相同。");
        if (target.StartsWith(cur.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new FriendlyException("新位置不能在原文件夹里面。");
        if (Path.GetPathRoot(target)?.TrimEnd('\\').Equals(target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true)
            throw new FriendlyException("不能直接用磁盘根目录，请在磁盘里新建一个文件夹（例如 D:\\" + f.DefaultName + "）。");
        var winDir = Win.TrimEnd('\\') + "\\";
        if (target.StartsWith(winDir, StringComparison.OrdinalIgnoreCase) || target.Contains(@"\Program Files", StringComparison.OrdinalIgnoreCase))
            throw new FriendlyException("不能放在系统目录或程序目录里。");
        var drive = new DriveInfo(Path.GetPathRoot(target)!);
        if (!drive.IsReady || drive.DriveType != DriveType.Fixed) throw new FriendlyException("目标必须是本机固定硬盘（不能是 U 盘、网络盘或光驱）。");

        SetKnownFolder(f.Id, target);
        if (moveFiles && Directory.Exists(cur)) await MoveFilesAsync(cur, target, log);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "knownfolder", Title = $"「{f.Name}」文件夹位置", FromLabel = cur, ToLabel = target,
            Data = new() { ["id"] = f.Id.ToString(), ["old"] = cur, ["new"] = target, ["moved"] = moveFiles ? "1" : "0" },
        });
        return $"「{f.Name}」已改到 {target}" + (moveFiles ? "，原有文件已搬过去" : "") + "。可在操作历史撤销。部分程序需要重新打开才会使用新位置。";
    }

    /// <summary>用系统自带的 robocopy 搬移文件（/MOVE：复制成功后删除原文件；不跟随联接点）。</summary>
    private static async Task MoveFilesAsync(string from, string to, Action<string>? log)
    {
        Directory.CreateDirectory(to);
        log?.Invoke($"> robocopy \"{from}\" \"{to}\" /E /MOVE /R:1 /W:1 /XJ");
        var r = await ProcessRunner.RunAsync(Sys("robocopy.exe"), $"{ProcessRunner.QuoteArg(from)} {ProcessRunner.QuoteArg(to)} /E /MOVE /R:1 /W:1 /XJ /NP /NFL /NDL", 6 * 3600_000, null,
            l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
        // robocopy 退出码 0~7 表示成功（含部分「额外文件」等提示），8 及以上表示有文件复制失败
        if (r.ExitCode >= 8) throw new FriendlyException($"部分文件没有搬过去（robocopy 退出码 {r.ExitCode}），可能正被占用。位置已经修改，剩下的文件还在 {from}。");
        // /MOVE 会删除空的源文件夹，默认位置需要保留
        try { Directory.CreateDirectory(from); } catch { }
    }

    // ───────────────────────── 文件解锁（Restart Manager） ─────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS { public int dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint handle, int flags, StringBuilder key);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint handle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint handle, uint nFiles, string[] files, uint nApps, IntPtr apps, uint nServices, string[]? services);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[]? info, ref uint reasons);

    /// <summary>找出正在占用文件（或文件夹里文件）的进程。使用 Windows 自带的「重新启动管理器」接口，只读。</summary>
    public static List<LockInfo> FindLockers(string path)
    {
        var files = File.Exists(path) ? new[] { path }
            : Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Take(3000).ToArray()
            : throw new FriendlyException("文件或文件夹不存在。");
        if (files.Length == 0) return new();
        var key = new StringBuilder(64);
        if (RmStartSession(out var h, 0, key) != 0) throw new FriendlyException("无法启动系统查询（Restart Manager）。");
        try
        {
            var rc = RmRegisterResources(h, (uint)files.Length, files, 0, IntPtr.Zero, 0, null);
            if (rc != 0) throw new FriendlyException($"无法查询占用情况（错误码 {rc}）。");
            uint needed, count = 0, reasons = 0;
            rc = RmGetList(h, out needed, ref count, null, ref reasons);
            if (rc == 0) return new();
            if (rc != 234) throw new FriendlyException($"无法查询占用情况（错误码 {rc}）。"); // 234 = ERROR_MORE_DATA
            var arr = new RM_PROCESS_INFO[needed];
            count = needed;
            rc = RmGetList(h, out needed, ref count, arr, ref reasons);
            if (rc != 0) throw new FriendlyException($"无法查询占用情况（错误码 {rc}）。");
            return arr.Take((int)count).Select(p => new LockInfo(p.Process.dwProcessId, p.strAppName, p.strServiceShortName ?? "")).ToList();
        }
        finally { RmEndSession(h); }
    }

    // ───────────────────────── Wi-Fi ─────────────────────────

    /// <summary>已保存的 Wi-Fi：读取系统保存的配置文件（需要管理员）。</summary>
    public static List<WifiProfile> ReadWifiProfiles()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Wlansvc", "Profiles", "Interfaces");
        var list = new List<WifiProfile>();
        if (!Directory.Exists(root)) return list;
        foreach (var f in Directory.EnumerateFiles(root, "*.xml", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            try
            {
                var m = Regex.Match(File.ReadAllText(f), @"<name>([^<]*)</name>");
                if (m.Success) list.Add(new WifiProfile(WebUtility.HtmlDecode(m.Groups[1].Value), f));
            }
            catch { }
        }
        return list.GroupBy(p => p.Name).Select(g => g.First()).OrderBy(p => p.Name).ToList();
    }

    /// <summary>查看已保存 Wi-Fi 的密码（netsh wlan show profile key=clear，只显示本机已保存的）。</summary>
    public static async Task<string> WifiPasswordAsync(string name)
    {
        var r = await ProcessRunner.RunAsync(Sys("netsh.exe"), $"wlan show profile name={ProcessRunner.QuoteArg(name)} key=clear", 30_000);
        var m = Regex.Match(r.StdOut, @"(Key Content|关键内容|金钥内容)\s*:\s*(.+)");
        if (m.Success) return m.Groups[2].Value.Trim();
        return Regex.IsMatch(r.StdOut, @"(Security key|安全密钥)\s*:\s*(Absent|不存在)", RegexOptions.IgnoreCase) ? "（开放网络，没有密码）" : "无法读取（需要以管理员身份运行）";
    }

    /// <summary>删除已保存的 Wi-Fi：先导出备份（含密码，存在本机数据目录），可在操作历史撤销。</summary>
    public static async Task<string> DeleteWifiAsync(string name)
    {
        var dir = Path.Combine(AppInfo.BackupDir, "wifi", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        await ProcessRunner.RunAsync(Sys("netsh.exe"), $"wlan export profile name={ProcessRunner.QuoteArg(name)} folder={ProcessRunner.QuoteArg(dir)} key=clear", 30_000);
        var file = Directory.GetFiles(dir, "*.xml").FirstOrDefault();
        await ProcessRunner.RunCheckedAsync(Sys("netsh.exe"), $"wlan delete profile name={ProcessRunner.QuoteArg(name)}", "删除 Wi-Fi 配置");
        if (file != null)
            HistoryService.Add(new HistoryEntry { Kind = "wlanprofile", Title = "删除已保存的 Wi-Fi：" + name, FromLabel = "已保存", ToLabel = "已删除", Data = new() { ["file"] = file } });
        else OneWay("删除已保存的 Wi-Fi：" + name, "已删除（导出备份失败，不可撤销）");
        return file != null ? $"已删除「{name}」，备份已保存，可在操作历史撤销。" : $"已删除「{name}」（备份导出失败，无法撤销）。";
    }

    /// <summary>附近的 Wi-Fi 与信号强度（netsh wlan show networks mode=bssid）。</summary>
    public static async Task<(List<WifiNetwork> List, string? Error)> ScanWifiAsync()
    {
        var r = await ProcessRunner.RunAsync(Sys("netsh.exe"), "wlan show networks mode=bssid", 30_000);
        if (!r.Ok) return (new(), ProcessRunner.Shorten(r.Combined, 160));
        var list = new List<WifiNetwork>();
        string? ssid = null; string auth = ""; int best = -1;
        void Flush() { if (ssid != null) list.Add(new WifiNetwork(ssid.Length == 0 ? "（隐藏网络）" : ssid, best, auth)); }
        foreach (var raw in r.StdOut.Split('\n'))
        {
            var l = raw.Trim();
            var m = Regex.Match(l, @"^SSID \d+\s*:\s*(.*)$");
            if (m.Success) { Flush(); ssid = m.Groups[1].Value.Trim(); auth = ""; best = -1; continue; }
            var a = Regex.Match(l, @"^(Authentication|身份验证)\s*:\s*(.+)$");
            if (a.Success) { auth = a.Groups[2].Value.Trim(); continue; }
            var s = Regex.Match(l, @"^(Signal|信号)\s*:\s*(\d+)%");
            if (s.Success && int.TryParse(s.Groups[2].Value, out var v)) best = Math.Max(best, v);
        }
        Flush();
        return (list.OrderByDescending(x => x.Signal).ToList(), list.Count == 0 ? "没有搜索到 Wi-Fi（电脑没有无线网卡，或无线网卡已关闭）" : null);
    }

    // ───────────────────────── 磁盘测速 ─────────────────────────

    private const FileOptions NoBuffering = (FileOptions)0x20000000;

    /// <summary>
    /// 磁盘测速：在所选磁盘写一个临时文件，用「无缓存」方式测顺序读写（1 MB 块）和 4K 随机读写（单队列），测完删除临时文件。
    /// progress 回调参数：(项目名, 实时 MB/s)。
    /// </summary>
    public static async Task<List<DiskBenchResult>> BenchDiskAsync(string driveRoot, long sizeBytes, Action<string, double>? progress, CancellationToken ct)
    {
        var di = new DriveInfo(driveRoot);
        if (!di.IsReady) throw new FriendlyException("磁盘未就绪。");
        if (di.AvailableFreeSpace < sizeBytes + 512L * 1024 * 1024) throw new FriendlyException($"可用空间不足，测速需要至少 {SystemInfoService.FormatBytes(sizeBytes + 512L * 1024 * 1024)}。");
        var dir = Path.Combine(driveRoot, "YiWeiPCToolbox_DiskTest");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "test.bin");
        var results = new List<DiskBenchResult>();
        try
        {
            await Task.Run(() =>
            {
                const int block = 1 << 20;
                const int small = 4096;
                IntPtr buf = IntPtr.Zero;
                try
                {
                    unsafe { buf = (IntPtr)NativeMemory.AlignedAlloc(block, 4096); }
                    var rnd = new Random(1);
                    var tmp = new byte[block];
                    rnd.NextBytes(tmp);
                    Marshal.Copy(tmp, 0, buf, block);

                    // 顺序写
                    using (var h = File.OpenHandle(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None, NoBuffering | FileOptions.WriteThrough, sizeBytes))
                    {
                        var sw = Stopwatch.StartNew();
                        long done = 0; var last = 0L;
                        while (done < sizeBytes)
                        {
                            ct.ThrowIfCancellationRequested();
                            unsafe { RandomAccess.Write(h, new ReadOnlySpan<byte>((void*)buf, block), done); }
                            done += block;
                            if (sw.ElapsedMilliseconds - last > 200) { last = sw.ElapsedMilliseconds; progress?.Invoke("顺序写入", done / 1048576.0 / sw.Elapsed.TotalSeconds); }
                        }
                        results.Add(new DiskBenchResult("顺序写入（1 MB 块）", sizeBytes / 1048576.0 / sw.Elapsed.TotalSeconds, ""));
                    }
                    // 顺序读
                    using (var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.None, NoBuffering))
                    {
                        var sw = Stopwatch.StartNew();
                        long done = 0; var last = 0L;
                        while (done < sizeBytes)
                        {
                            ct.ThrowIfCancellationRequested();
                            unsafe { RandomAccess.Read(h, new Span<byte>((void*)buf, block), done); }
                            done += block;
                            if (sw.ElapsedMilliseconds - last > 200) { last = sw.ElapsedMilliseconds; progress?.Invoke("顺序读取", done / 1048576.0 / sw.Elapsed.TotalSeconds); }
                        }
                        results.Add(new DiskBenchResult("顺序读取（1 MB 块）", sizeBytes / 1048576.0 / sw.Elapsed.TotalSeconds, ""));
                    }
                    var blocks = sizeBytes / small;
                    // 4K 随机读 / 写：各测 5 秒
                    foreach (var write in new[] { false, true })
                    {
                        using var h = File.OpenHandle(file, FileMode.Open, write ? FileAccess.ReadWrite : FileAccess.Read, FileShare.None, NoBuffering | (write ? FileOptions.WriteThrough : 0));
                        var sw = Stopwatch.StartNew();
                        long ops = 0; var last = 0L;
                        while (sw.ElapsedMilliseconds < 5000)
                        {
                            ct.ThrowIfCancellationRequested();
                            var off = rnd.NextInt64(blocks) * small;
                            unsafe
                            {
                                if (write) RandomAccess.Write(h, new ReadOnlySpan<byte>((void*)buf, small), off);
                                else RandomAccess.Read(h, new Span<byte>((void*)buf, small), off);
                            }
                            ops++;
                            if (sw.ElapsedMilliseconds - last > 200) { last = sw.ElapsedMilliseconds; progress?.Invoke(write ? "4K 随机写入" : "4K 随机读取", ops * small / 1048576.0 / sw.Elapsed.TotalSeconds); }
                        }
                        var mbps = ops * small / 1048576.0 / sw.Elapsed.TotalSeconds;
                        results.Add(new DiskBenchResult(write ? "4K 随机写入" : "4K 随机读取", mbps, $"{ops / sw.Elapsed.TotalSeconds:0} 次/秒（IOPS）"));
                    }
                }
                finally
                {
                    unsafe { if (buf != IntPtr.Zero) NativeMemory.AlignedFree((void*)buf); }
                }
            }, ct);
        }
        finally
        {
            try { File.Delete(file); } catch { }
            try { Directory.Delete(dir, false); } catch { }
        }
        return results;
    }

    // ───────────────────────── 激活助手（只做合法操作） ─────────────────────────

    private const string WindowsAppId = "55c92734-d682-4d71-983e-d6ec3f16059f";

    public static ActivationInfo ReadActivation()
    {
        var os = Convert.ToString(Wmi.First(@"root\CIMV2", "SELECT Caption FROM Win32_OperatingSystem", "Caption")) ?? "Windows";
        try
        {
            var rows = Wmi.Query(@"root\CIMV2",
                $"SELECT Name, Description, LicenseStatus, PartialProductKey, ProductKeyChannel, GracePeriodRemaining FROM SoftwareLicensingProduct WHERE ApplicationID='{WindowsAppId}' AND PartialProductKey IS NOT NULL", 20_000);
            if (rows.Count == 0) return new ActivationInfo(os, "", "", -1, "无法读取（没有找到已安装的产品密钥）", "", "", 0, null);
            var r = rows[0];
            var st = Convert.ToInt32(r.GetValueOrDefault("LicenseStatus") ?? -1);
            var text = st switch
            {
                0 => "未激活", 1 => "已激活", 2 => "初始宽限期", 3 => "附加宽限期（硬件变更）", 4 => "非正版宽限期", 5 => "通知状态（未激活，功能受限）", 6 => "扩展宽限期",
                _ => "未知状态",
            };
            return new ActivationInfo(os, Convert.ToString(r.GetValueOrDefault("Name")) ?? "", Convert.ToString(r.GetValueOrDefault("Description")) ?? "", st, text,
                Convert.ToString(r.GetValueOrDefault("PartialProductKey")) ?? "", Convert.ToString(r.GetValueOrDefault("ProductKeyChannel")) ?? "",
                Convert.ToInt32(r.GetValueOrDefault("GracePeriodRemaining") ?? 0), null);
        }
        catch (Exception e) { return new ActivationInfo(os, "", "", -1, "无法读取", "", "", 0, e.Message); }
    }

    public static string ChannelText(string channel) => channel switch
    {
        "Retail" => "零售版（自己购买的密钥，或数字许可证）",
        "OEM:DM" => "OEM 预装（主板内置密钥 / 数字许可证）",
        "OEM:NONSLP" or "OEM:COA_NSLP" or "OEM:COA_SLP" or "OEM:SLP" => "OEM 预装",
        "Volume:GVLK" => "批量许可（KMS 客户端密钥，需单位的 KMS 服务器）",
        "Volume:MAK" => "批量许可（MAK 多次激活密钥）",
        "" => "无法读取",
        _ => channel,
    };

    /// <summary>运行系统自带的 slmgr.vbs（/dli 基本信息、/xpr 到期时间）。</summary>
    public static async Task<string> SlmgrAsync(string arg)
    {
        var r = await ProcessRunner.RunAsync(Sys("cscript.exe"), $"//nologo {ProcessRunner.QuoteArg(Sys("slmgr.vbs"))} {arg}", 60_000);
        return r.Combined.Trim().Length > 0 ? r.Combined.Trim() : "无输出";
    }

    public static bool IsValidKeyFormat(string key) => Regex.IsMatch(key.Trim().ToUpperInvariant(), @"^[0-9A-Z]{5}(-[0-9A-Z]{5}){4}$");

    /// <summary>用用户自己的产品密钥激活：slmgr /ipk 安装密钥 → /ato 联网激活。不连接任何第三方激活服务器。</summary>
    public static async Task<string> InstallKeyAsync(string key, Action<string>? log)
    {
        key = key.Trim().ToUpperInvariant();
        if (!IsValidKeyFormat(key)) throw new FriendlyException("密钥格式不对：应为 5 组、每组 5 位的字母或数字，用「-」隔开。");
        var before = ReadActivation();
        log?.Invoke("> slmgr.vbs /ipk *****-*****-*****-*****-" + key[^5..]);
        var ipk = await SlmgrAsync("/ipk " + key);
        log?.Invoke(ipk);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "oneway", Title = "更换 Windows 产品密钥", FromLabel = before.PartialKey.Length > 0 ? "末 5 位 " + before.PartialKey : "无",
            ToLabel = "末 5 位 " + key[^5..] + "（不可自动撤销：如需换回，请重新输入原来的完整密钥）",
        });
        log?.Invoke("> slmgr.vbs /ato");
        var ato = await SlmgrAsync("/ato");
        log?.Invoke(ato);
        var after = ReadActivation();
        return after.LicenseStatus == 1 ? "激活成功：" + after.StatusText : "密钥已安装，但激活未完成：" + after.StatusText + "。请检查网络，或打开系统的激活疑难解答。";
    }

    // ───────────────────────── 常见问题修复（工具中心） ─────────────────────────

    private const string KbdClass = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4D36E96B-E325-11CE-BFC1-08002BE10318}";

    public static string? KeyboardFilterStatus()
    {
        var v = RegistryHelper.GetValue(KbdClass, "UpperFilters");
        if (v is string[] arr) return arr.Any(x => x.Equals("kbdclass", StringComparison.OrdinalIgnoreCase)) ? $"当前：正常（{string.Join("、", arr)}）" : $"当前：异常（{string.Join("、", arr)}，缺少 kbdclass）";
        return v == null ? "当前：异常（UpperFilters 不存在）" : null;
    }

    /// <summary>键盘失灵（设备管理器代码 19 / 重置后键盘不能用）：把键盘类 UpperFilters 恢复为 kbdclass。重启后生效，可撤销。</summary>
    public static async Task<string> FixKeyboardAsync()
    {
        var cur = RegistryHelper.GetValue(KbdClass, "UpperFilters") as string[];
        var extra = cur?.Where(x => !x.Equals("kbdclass", StringComparison.OrdinalIgnoreCase)).ToArray() ?? Array.Empty<string>();
        if (cur != null && cur.Any(x => x.Equals("kbdclass", StringComparison.OrdinalIgnoreCase)) && extra.Length == 0)
            return "键盘过滤驱动设置正常，不需要修复。如果键盘仍不可用，请检查驱动或硬件。";
        await TweakEngine.RecordRegistryChangeAsync("修复键盘失灵（UpperFilters）", cur == null ? "不存在" : string.Join(",", cur), "kbdclass",
            new[] { RegTarget.Values(KbdClass, "UpperFilters") },
            () => { RegistryHelper.SetRaw(KbdClass, "UpperFilters", new[] { "kbdclass" }, RegistryValueKind.MultiString); return Task.CompletedTask; });
        return "已恢复为 kbdclass，重启电脑后生效（可在操作历史撤销）。" + (extra.Length > 0 ? $"已移除的其他过滤驱动：{string.Join("、", extra)}（如果是厂商键盘软件需要的，撤销即可恢复）。" : "");
    }

    private const string NcsiKey = @"HKLM\SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet";
    private const string NcsiPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\NetworkConnectivityStatusIndicator";

    /// <summary>网络图标显示叹号（「无 Internet」）但能上网：把网络连接探测设置恢复为 Windows 默认值并重启网络位置服务。</summary>
    public static async Task<string> FixNcsiAsync()
    {
        var values = new (string Name, object Val, RegistryValueKind Kind)[]
        {
            ("EnableActiveProbing", 1, RegistryValueKind.DWord),
            ("ActiveWebProbeHost", "www.msftconnecttest.com", RegistryValueKind.String),
            ("ActiveWebProbePath", "connecttest.txt", RegistryValueKind.String),
            ("ActiveWebProbeContent", "Microsoft Connect Test", RegistryValueKind.String),
            ("ActiveWebProbeHostV6", "ipv6.msftconnecttest.com", RegistryValueKind.String),
            ("ActiveWebProbePathV6", "connecttest.txt", RegistryValueKind.String),
            ("ActiveWebProbeContentV6", "Microsoft Connect Test", RegistryValueKind.String),
            ("ActiveDnsProbeHost", "dns.msftncsi.com", RegistryValueKind.String),
            ("ActiveDnsProbeContent", "131.107.255.255", RegistryValueKind.String),
            ("ActiveDnsProbeHostV6", "dns.msftncsi.com", RegistryValueKind.String),
            ("ActiveDnsProbeContentV6", "fd3e:4f5a:5b81::1", RegistryValueKind.String),
        };
        await TweakEngine.RecordRegistryChangeAsync("修复网络图标叹号（恢复连接探测默认值）", "已修改", "Windows 默认值",
            new[] { RegTarget.Values(NcsiKey, values.Select(v => v.Name).ToArray()), RegTarget.Values(NcsiPolicy, "NoActiveProbe") },
            () =>
            {
                foreach (var v in values) RegistryHelper.SetRaw(NcsiKey, v.Name, v.Val, v.Kind);
                try { RegistryHelper.DeleteValue(NcsiPolicy, "NoActiveProbe"); } catch { }
                return Task.CompletedTask;
            });
        await ProcessRunner.PowerShellAsync("try { Restart-Service -Name NlaSvc -Force -ErrorAction Stop } catch {}", 60_000);
        return "已恢复网络连接探测的默认设置并重启网络位置服务（可在操作历史撤销）。叹号一般在 1 分钟内消失；仍有叹号请用「断网诊断」。";
    }

    private const string SubSleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
    private const string HybridSleep = "94ac6d29-73ce-41a6-809f-6363ba21b47e";

    private static async Task<(int Ac, int Dc)?> ReadPowerIndexAsync(string sub, string setting)
    {
        var r = await ProcessRunner.RunAsync(Sys("powercfg.exe"), $"/q SCHEME_CURRENT {sub} {setting}", 30_000);
        var m = Regex.Matches(r.StdOut, @":\s*0x([0-9a-fA-F]{8})\s*$", RegexOptions.Multiline);
        if (m.Count < 2) return null;
        return (Convert.ToInt32(m[^2].Groups[1].Value, 16), Convert.ToInt32(m[^1].Groups[1].Value, 16));
    }

    public static async Task<string?> HybridSleepStatusAsync()
    {
        var v = await ReadPowerIndexAsync(SubSleep, HybridSleep);
        return v is { } x ? $"当前：插电{(x.Ac == 1 ? "开启" : "关闭")} · 电池{(x.Dc == 1 ? "开启" : "关闭")}" : "当前：本机电源方案没有混合睡眠选项（现代待机机型不支持）";
    }

    public static async Task<string> SetHybridSleepAsync(bool on)
    {
        var cur = await ReadPowerIndexAsync(SubSleep, HybridSleep) ?? throw new FriendlyException("本机电源方案没有「混合睡眠」选项（现代待机机型或不支持睡眠的电脑没有这个选项）。");
        var v = on ? 1 : 0;
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setacvalueindex SCHEME_CURRENT {SubSleep} {HybridSleep} {v}", "设置混合睡眠");
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setdcvalueindex SCHEME_CURRENT {SubSleep} {HybridSleep} {v}", "设置混合睡眠");
        await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/setactive SCHEME_CURRENT");
        HistoryService.Add(new HistoryEntry
        {
            Kind = "powercfg_idx", Title = on ? "开启混合睡眠" : "关闭混合睡眠", FromLabel = $"插电 {cur.Ac} / 电池 {cur.Dc}", ToLabel = $"插电 {v} / 电池 {v}",
            Data = new() { ["sub"] = SubSleep, ["set"] = HybridSleep, ["ac"] = cur.Ac.ToString(), ["dc"] = cur.Dc.ToString() },
        });
        return (on ? "已开启混合睡眠：睡眠时同时把内存写入硬盘，断电也不丢失工作。" : "已关闭混合睡眠。") + "可在操作历史撤销。";
    }

    /// <summary>睡眠能力（powercfg /a）：现代待机（S0）、传统睡眠（S3）、休眠支持情况，原样显示系统输出。</summary>
    public static async Task<string> SleepStatesAsync()
    {
        var r = await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/a", 30_000);
        var text = r.Combined.Trim();
        var modern = Regex.IsMatch(text, @"S0.*(Low Power Idle|低电量空闲|低功耗空闲)", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"(not available|不可用)[\s\S]{0,80}S0", RegexOptions.IgnoreCase);
        return (modern ? "判断：这台电脑支持「现代待机」（S0 低功耗空闲），睡眠时可以保持联网、收消息。\n\n" : "") + text;
    }

    /// <summary>把蓝屏转储文件（Minidump）复制到桌面文件夹，方便发给技术人员。</summary>
    public static string ExportMinidumps()
    {
        var src = Path.Combine(Win, "Minidump");
        var files = Directory.Exists(src) ? Directory.GetFiles(src, "*.dmp") : Array.Empty<string>();
        if (files.Length == 0) return "没有找到蓝屏转储文件（C:\\Windows\\Minidump 为空）。可在「系统与电源」里把转储设置为「小内存转储」。";
        var dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"蓝屏转储_{DateTime.Now:yyyyMMdd_HHmm}");
        Directory.CreateDirectory(dst);
        foreach (var f in files) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        ProcessRunner.ShellOpen(dst);
        return $"已把 {files.Length} 个转储文件复制到桌面「{Path.GetFileName(dst)}」文件夹。";
    }

    /// <summary>
    /// 系统信息收集：系统信息、驱动列表、已装程序、最近 7 天的系统 / 应用日志、CBS 与驱动安装日志，打包成桌面上的 zip。
    /// 只在用户点击时生成，不上传任何地方。
    /// </summary>
    public static async Task<string> CollectSystemInfoAsync(Action<string>? log)
    {
        var name = $"系统信息_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmm}";
        var tmp = Path.Combine(Path.GetTempPath(), name);
        Directory.CreateDirectory(tmp);
        async Task Save(string file, string exe, string args, int timeout = 300_000)
        {
            log?.Invoke($"> {exe} {args}");
            var r = await ProcessRunner.RunAsync(Sys(exe), args, timeout);
            await File.WriteAllTextAsync(Path.Combine(tmp, file), r.Combined, new UTF8Encoding(true));
        }
        await Save("systeminfo.txt", "systeminfo.exe", "");
        await Save("驱动列表.txt", "driverquery.exe", "/v /fo list");
        await Save("网络配置.txt", "ipconfig.exe", "/all");
        await Save("电源睡眠能力.txt", "powercfg.exe", "/a");
        log?.Invoke("> 导出最近 7 天的系统 / 应用日志（wevtutil）");
        foreach (var lg in new[] { "System", "Application" })
            await ProcessRunner.RunAsync(Sys("wevtutil.exe"), $"epl {lg} {ProcessRunner.QuoteArg(Path.Combine(tmp, lg + ".evtx"))} \"/q:*[System[TimeCreated[timediff(@SystemTime) <= 604800000]]]\"", 300_000);
        foreach (var (src, dst) in new[] { (Path.Combine(Win, "Logs", "CBS", "CBS.log"), "CBS.log"), (Path.Combine(Win, "INF", "setupapi.dev.log"), "setupapi.dev.log") })
        {
            try { File.Copy(src, Path.Combine(tmp, dst), true); } catch (Exception e) { log?.Invoke($"复制 {dst} 失败：{e.Message}"); }
        }
        log?.Invoke("> 已安装程序列表");
        var apps = new StringBuilder();
        foreach (var root in new[] { @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall" })
            foreach (var sub in RegistryHelper.SubKeyNames(root))
            {
                var n = RegistryHelper.GetString(root + "\\" + sub, "DisplayName");
                if (!string.IsNullOrWhiteSpace(n)) apps.AppendLine($"{n}\t{RegistryHelper.GetString(root + "\\" + sub, "DisplayVersion")}\t{RegistryHelper.GetString(root + "\\" + sub, "Publisher")}");
            }
        await File.WriteAllTextAsync(Path.Combine(tmp, "已安装程序.txt"), apps.ToString(), new UTF8Encoding(true));
        var zip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".zip");
        if (File.Exists(zip)) File.Delete(zip);
        ZipFile.CreateFromDirectory(tmp, zip, CompressionLevel.Optimal, false, Encoding.UTF8);
        try { Directory.Delete(tmp, true); } catch { }
        ProcessRunner.ShellOpen("explorer.exe", "/select," + ProcessRunner.QuoteArg(zip));
        return $"已生成桌面上的「{Path.GetFileName(zip)}」。里面含电脑名、用户名、已装软件等信息，只发给你信任的技术人员。";
    }

    /// <summary>触摸屏启用 / 禁用（作用于「符合 HID 标准的触摸屏」类设备）。可撤销。</summary>
    public static async Task<string> SetTouchscreenAsync(bool enable)
    {
        const string find = "Get-PnpDevice -Class HIDClass -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match 'touch screen|触摸屏|觸控式螢幕' }";
        var r = await ProcessRunner.PowerShellAsync($"@({find} | ForEach-Object {{ $_.InstanceId }}) -join '|'", 60_000);
        var ids = r.StdOut.Trim();
        if (ids.Length == 0) throw new FriendlyException("没有找到触摸屏设备（这台电脑可能没有触摸屏）。");
        var verb = enable ? "Enable-PnpDevice" : "Disable-PnpDevice";
        var r2 = await ProcessRunner.PowerShellAsync($"try {{ {find} | {verb} -Confirm:$false -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", 60_000);
        if (!r2.StdOut.Contains("OK")) throw new FriendlyException((enable ? "启用" : "禁用") + "触摸屏失败：" + r2.StdOut.Trim());
        HistoryService.Add(new HistoryEntry
        {
            Kind = "pnpdevice", Title = enable ? "启用触摸屏" : "禁用触摸屏", FromLabel = enable ? "禁用" : "启用", ToLabel = enable ? "启用" : "禁用",
            Data = new() { ["ids"] = ids, ["enabled"] = enable ? "0" : "1" },
        });
        return (enable ? "触摸屏已启用。" : "触摸屏已禁用（键盘鼠标不受影响）。") + "可在操作历史撤销。";
    }

    public static async Task<string> RebootToAdvancedStartupAsync()
    {
        await ProcessRunner.RunCheckedAsync(Sys("shutdown.exe"), "/r /o /t 5 /c \"一维PC工具箱：重启进入高级启动选项\"", "重启到高级启动");
        return "电脑将在 5 秒后重启并进入「高级启动」菜单（可选择安全模式、启动修复、UEFI 设置等）。";
    }

    /// <summary>驱动还原：把之前备份的驱动文件夹（含 .inf）装回系统（pnputil /add-driver /subdirs /install）。</summary>
    public static async Task<string> RestoreDriversAsync(string folder, Action<string>? log)
    {
        if (!Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Any()) throw new FriendlyException("这个文件夹里没有驱动文件（.inf）。请选择之前「驱动备份」生成的文件夹。");
        log?.Invoke($"> pnputil /add-driver \"{folder}\\*.inf\" /subdirs /install");
        var r = await ProcessRunner.RunAsync(Sys("pnputil.exe"), $"/add-driver {ProcessRunner.QuoteArg(Path.Combine(folder, "*.inf"))} /subdirs /install", 3600_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
        OneWay("驱动还原：" + folder, "已安装（如需删除，请到「系统维护 → 驱动」里删除对应驱动包）");
        return r.Ok ? "驱动还原完成，部分设备可能需要重启后生效。" : $"驱动还原结束（退出码 {r.ExitCode}），部分驱动可能没有装上，详见上面的输出。";
    }

    /// <summary>
    /// Windows 更新修复：停止更新相关服务 → 把 SoftwareDistribution 与 catroot2 改名备份（不删除）→ 重新启动服务。
    /// 改名后的旧文件夹保留，确认更新正常后可手动删除。
    /// </summary>
    public static async Task<string> RepairWindowsUpdateAsync(Action<string>? log)
    {
        var services = new[] { "wuauserv", "bits", "cryptsvc", "msiserver" };
        foreach (var s in services) { log?.Invoke($"> net stop {s}"); await ProcessRunner.RunAsync(Sys("net.exe"), $"stop {s} /y", 120_000); }
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
        var renamed = new List<string>();
        foreach (var dir in new[] { Path.Combine(Win, "SoftwareDistribution"), Path.Combine(ProcessRunner.System32, "catroot2") })
        {
            if (!Directory.Exists(dir)) continue;
            var bak = dir + ".bak" + stamp;
            try { Directory.Move(dir, bak); renamed.Add(bak); log?.Invoke($"已改名：{dir} → {bak}"); }
            catch (Exception e) { log?.Invoke($"改名失败：{dir}（{e.Message}），可能服务没有完全停止"); }
        }
        foreach (var s in Enumerable.Reverse(services)) { log?.Invoke($"> net start {s}"); await ProcessRunner.RunAsync(Sys("net.exe"), $"start {s}", 120_000); }
        OneWay("Windows 更新修复", renamed.Count > 0 ? "已重建更新缓存，旧文件夹保留为：" + string.Join("；", renamed) : "已重启更新服务");
        return renamed.Count > 0 ? "已重建 Windows 更新缓存，请重新检查更新。旧的缓存文件夹已改名保留，确认正常后可以删除。" : "已重启更新相关服务，但缓存文件夹没能改名（可能被占用），重启电脑后再试。";
    }

    /// <summary>WinGet（应用安装程序）修复：按微软文档重新注册 App Installer 包。</summary>
    public static async Task<string> RepairWingetAsync(Action<string>? log)
    {
        // v1.11.0：注册后用实际运行「winget --version」验证（WingetLocator），所有页面的提示同步刷新
        var st = await WingetLocator.RepairRegistrationAsync(log);
        OneWay("WinGet 修复", "已重新注册应用安装程序");
        if (st.Ready) return $"WinGet 可以使用了，版本 {st.Version}。";
        return "已重新注册应用安装程序，但 winget 命令仍不可用。" + WingetService.MissingHint;
    }

    // ── 受控文件夹访问（防勒索） ──
    public static async Task<string?> ControlledFolderStatusAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("try { (Get-MpPreference -ErrorAction Stop).EnableControlledFolderAccess } catch { 'ERR' }", 30_000);
        return r.StdOut.Trim() switch { "0" => "当前：关闭", "1" => "当前：开启", "2" => "当前：仅审核", "6" => "当前：仅阻止磁盘修改", _ => "当前：无法读取（可能已由第三方杀毒软件接管）" };
    }

    public static async Task<string> EnableControlledFolderAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("try { (Get-MpPreference -ErrorAction Stop).EnableControlledFolderAccess } catch { 'ERR' }", 30_000);
        var old = r.StdOut.Trim();
        if (old == "1") return "受控文件夹访问已经是开启状态。";
        if (!int.TryParse(old, out _)) throw new FriendlyException("无法读取 Defender 设置（可能已由第三方杀毒软件接管防护）。");
        var r2 = await ProcessRunner.PowerShellAsync("try { Set-MpPreference -EnableControlledFolderAccess Enabled -ErrorAction Stop; 'OK' } catch { 'ERR:' + $_.Exception.Message }", 60_000);
        if (!r2.StdOut.Contains("OK")) throw new FriendlyException("开启失败：" + r2.StdOut.Trim());
        HistoryService.Add(new HistoryEntry { Kind = "mpcfa", Title = "开启受控文件夹访问（防勒索）", FromLabel = old == "0" ? "关闭" : "值 " + old, ToLabel = "开启", Data = new() { ["old"] = old } });
        return "已开启：文档、图片、桌面等文件夹只允许受信任的程序修改。被误拦的程序可在 Windows 安全中心里「允许应用通过受控文件夹访问」。可在操作历史撤销。";
    }

    // ── 防休眠 ──
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    public static bool AwakeOn { get; private set; }
    private static System.Windows.Threading.DispatcherTimer? _awakeTimer;

    /// <summary>防休眠：本程序运行期间让电脑不睡眠、屏幕不关闭（minutes = 0 表示一直保持，直到手动关闭或退出程序）。不修改任何系统设置。</summary>
    public static string SetAwake(bool on, int minutes = 0)
    {
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;
        _awakeTimer?.Stop();
        _awakeTimer = null;
        if (!on)
        {
            SetThreadExecutionState(ES_CONTINUOUS);
            AwakeOn = false;
            return "已关闭防休眠，电脑恢复按电源设置睡眠。";
        }
        SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        AwakeOn = true;
        if (minutes > 0)
        {
            _awakeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
            _awakeTimer.Tick += (_, _) => { SetAwake(false); Shell.Toast.Info("防休眠", "设定时间已到，已恢复正常睡眠。"); };
            _awakeTimer.Start();
        }
        return minutes > 0 ? $"已开启防休眠，{minutes} 分钟内电脑不会睡眠、屏幕不会关闭。" : "已开启防休眠：在关闭本功能或退出程序之前，电脑不会睡眠、屏幕不会关闭。";
    }

    // ── 静态 IP ──
    public sealed record NicInfo(int Index, string Name, string Desc, bool Dhcp, string Ip, int Prefix, string Gateway, string Dns);

    public static async Task<List<NicInfo>> ReadNicsAsync()
    {
        const string ps = """
            try {
              $list = @(Get-NetAdapter -Physical -ErrorAction Stop | Where-Object Status -eq 'Up' | ForEach-Object {
                $i = Get-NetIPInterface -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue
                $a = Get-NetIPAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1
                $g = Get-NetRoute -InterfaceIndex $_.ifIndex -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Select-Object -First 1
                $d = (Get-DnsClientServerAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses -join ','
                [pscustomobject]@{ Index = $_.ifIndex; Name = $_.Name; Desc = $_.InterfaceDescription; Dhcp = ([string]$i.Dhcp -eq 'Enabled');
                  Ip = [string]$a.IPAddress; Prefix = [int]$a.PrefixLength; Gateway = [string]$g.NextHop; Dns = [string]$d } })
              ConvertTo-Json -InputObject $list -Compress
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(ps, 60_000);
        var t = r.StdOut.Trim();
        if (t.StartsWith("ERR:") || t.Length == 0) throw new FriendlyException("读取网卡信息失败：" + (t.Length > 4 ? t[4..] : "无输出"));
        using var doc = JsonDocument.Parse(t);
        return doc.RootElement.EnumerateArray().Select(e => new NicInfo(e.GetProperty("Index").GetInt32(), e.GetProperty("Name").GetString() ?? "", e.GetProperty("Desc").GetString() ?? "",
            e.GetProperty("Dhcp").GetBoolean(), e.GetProperty("Ip").GetString() ?? "", e.GetProperty("Prefix").GetInt32(), e.GetProperty("Gateway").GetString() ?? "", e.GetProperty("Dns").GetString() ?? "")).ToList();
    }

    public static async Task<string> SetStaticIpAsync(NicInfo nic, string ip, int prefix, string gateway, string dns1, string dns2)
    {
        foreach (var (v, n) in new[] { (ip, "IP 地址"), (gateway, "网关") })
            if (!IPAddress.TryParse(v, out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) throw new FriendlyException($"{n}格式不对：{v}");
        if (prefix is < 8 or > 30) throw new FriendlyException("子网前缀长度应在 8~30 之间（常见的 255.255.255.0 对应 24）。");
        var dns = new[] { dns1, dns2 }.Where(d => d.Trim().Length > 0).Select(d => d.Trim()).ToList();
        foreach (var d in dns) if (!IPAddress.TryParse(d, out _)) throw new FriendlyException("DNS 格式不对：" + d);
        var idx = nic.Index;
        var script = $$"""
            try {
              Set-NetIPInterface -InterfaceIndex {{idx}} -Dhcp Disabled -ErrorAction Stop
              Get-NetIPAddress -InterfaceIndex {{idx}} -AddressFamily IPv4 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false -ErrorAction SilentlyContinue
              Get-NetRoute -InterfaceIndex {{idx}} -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue
              New-NetIPAddress -InterfaceIndex {{idx}} -IPAddress '{{ip}}' -PrefixLength {{prefix}} -DefaultGateway '{{gateway}}' -ErrorAction Stop | Out-Null
              {{(dns.Count > 0 ? $"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses {string.Join(",", dns.Select(d => "'" + d + "'"))} -ErrorAction Stop" : "")}}
              'OK'
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("设置静态 IP 失败：" + r.StdOut.Trim() + "（如果网络断开，可用「改回自动获取」恢复）");
        var before = nic.Dhcp ? "自动获取" : $"静态 {nic.Ip}/{nic.Prefix}";
        if (nic.Dhcp)
            HistoryService.Add(new HistoryEntry { Kind = "netip_dhcp", Title = $"「{nic.Name}」设置静态 IP", FromLabel = before, ToLabel = $"{ip}/{prefix} 网关 {gateway}", Data = new() { ["ifindex"] = idx.ToString() } });
        else OneWay($"「{nic.Name}」设置静态 IP", $"{ip}/{prefix} 网关 {gateway}", before + "（原来就是静态地址，撤销请手动改回）");
        return $"已为「{nic.Name}」设置静态 IP {ip}/{prefix}，网关 {gateway}" + (dns.Count > 0 ? $"，DNS {string.Join("、", dns)}" : "") + "。";
    }

    public static async Task<string> SetDhcpAsync(int ifIndex, bool record = true)
    {
        var script = $$"""
            try {
              Get-NetIPAddress -InterfaceIndex {{ifIndex}} -AddressFamily IPv4 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false -ErrorAction SilentlyContinue
              Get-NetRoute -InterfaceIndex {{ifIndex}} -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue
              Set-NetIPInterface -InterfaceIndex {{ifIndex}} -Dhcp Enabled -ErrorAction Stop
              Set-DnsClientServerAddress -InterfaceIndex {{ifIndex}} -ResetServerAddresses -ErrorAction Stop
              'OK'
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("改回自动获取失败：" + r.StdOut.Trim());
        await ProcessRunner.RunAsync(Sys("ipconfig.exe"), "/renew", 90_000);
        if (record) OneWay("网卡改回自动获取 IP", "自动获取（DHCP）");
        return "已改回自动获取 IP 和 DNS。";
    }

    /// <summary>系统还原点列表（Get-ComputerRestorePoint，只读）。</summary>
    public static async Task<string> ListRestorePointsAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("try { $l = @(Get-ComputerRestorePoint -ErrorAction Stop); if ($l.Count -eq 0) { 'NONE' } else { $l | ForEach-Object { '{0}  {1}  {2}' -f $_.ConvertToDateTime($_.CreationTime).ToString('yyyy-MM-dd HH:mm'), $_.SequenceNumber, $_.Description } } } catch { 'ERR:' + $_.Exception.Message }", 60_000);
        var t = r.StdOut.Trim();
        if (t == "NONE") return "没有系统还原点。可以在页面底部「创建还原点」新建一个。";
        if (t.StartsWith("ERR:")) return "无法读取还原点：" + t[4..] + "（系统保护可能已关闭）";
        return "时间              编号  说明\n" + t;
    }

    /// <summary>
    /// 系统可靠性历史（Windows 自带「可靠性监视器」的数据，WMI Win32_ReliabilityStabilityMetrics / Win32_ReliabilityRecords，只读）。
    /// 返回最近 30 天每天的稳定性指数（1~10）和最近的故障记录；读不到如实返回原因。
    /// </summary>
    public static async Task<string> ReliabilityReportAsync()
    {
        const string ps = """
            try {
              $since = (Get-Date).AddDays(-30)
              $dmtf = [Management.ManagementDateTimeConverter]::ToDmtfDateTime($since)
              $m = @(Get-CimInstance -ClassName Win32_ReliabilityStabilityMetrics -Filter "TimeGenerated >= '$dmtf'" -ErrorAction Stop | Sort-Object TimeGenerated)
              if ($m.Count -eq 0) { 'NOMETRIC' } else {
                $m | Group-Object { $_.TimeGenerated.ToString('yyyy-MM-dd') } | ForEach-Object { 'M|' + $_.Name + '|' + ('{0:0.0}' -f ($_.Group | Select-Object -Last 1).SystemStabilityIndex) }
              }
              $r = @(Get-CimInstance -ClassName Win32_ReliabilityRecords -Filter "TimeGenerated >= '$dmtf'" -ErrorAction Stop | Sort-Object TimeGenerated -Descending | Select-Object -First 40)
              $r | ForEach-Object { $msg = ([string]$_.Message) -replace '\s+', ' '; if ($msg.Length -gt 120) { $msg = $msg.Substring(0,120) + '…' }
                'R|' + $_.TimeGenerated.ToString('MM-dd HH:mm') + '|' + [string]$_.ProductName + '|' + [string]$_.SourceName + '|' + $msg }
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(ps, 120_000);
        var lines = r.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var err = lines.FirstOrDefault(l => l.StartsWith("ERR:"));
        if (err != null) return "无法读取可靠性数据：" + err[4..] + "\n可能是「可靠性监视器」的计划任务（RacTask）被禁用，或系统不支持。";
        var sb = new StringBuilder();
        var metrics = lines.Where(l => l.StartsWith("M|")).Select(l => l.Split('|')).ToList();
        if (metrics.Count == 0) sb.AppendLine("稳定性指数：无法读取（最近 30 天没有数据，可能 RacTask 计划任务被禁用）。");
        else
        {
            var last = metrics[^1];
            sb.AppendLine($"当前稳定性指数：{last[2]} / 10（{last[1]}）。10 表示最近没有任何故障，指数越低说明最近崩溃、失败越多。");
            sb.AppendLine();
            sb.AppendLine("最近 30 天每天的稳定性指数：");
            foreach (var m in metrics) sb.AppendLine($"  {m[1]}  {m[2]}");
        }
        var recs = lines.Where(l => l.StartsWith("R|")).Select(l => l.Split('|', 5)).ToList();
        sb.AppendLine();
        if (recs.Count == 0) sb.AppendLine("最近 30 天没有可靠性事件记录。");
        else
        {
            sb.AppendLine($"最近的事件（最多 40 条）：");
            foreach (var x in recs) sb.AppendLine($"  {x[1]}  {(x[2].Length > 0 ? x[2] : x[3])}：{(x.Length > 4 ? x[4] : "")}");
        }
        return sb.ToString().TrimEnd();
    }
}
