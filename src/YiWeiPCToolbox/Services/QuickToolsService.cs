using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// 工具中心的具体实现：全部使用 Windows 自带的命令、服务、注册表、WMI 与系统接口，不下载、不内置任何第三方工具。
/// 写入注册表的操作都先做快照、导出 .reg 备份并写入「操作历史」，可以一键撤销。
/// </summary>
public static class QuickToolsService
{
    private static string Sys(string exe) => Path.Combine(ProcessRunner.System32, exe);

    static QuickToolsService()
    {
        // 电源方案切换的撤销：切回修改前的方案
        HistoryService.RegisterUndo("powerscheme", async e =>
        {
            if (!e.Data.TryGetValue("prev", out var prev) || prev.Length == 0) throw new FriendlyException("没有记录原来的电源方案。");
            await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), "/setactive " + prev, "切换电源方案");
        });
    }

    public static void EnsureRegistered() { }

    /// <summary>注册表修改：快照 + 备份 + 操作历史（可撤销）。</summary>
    private static Task RegChangeAsync(string title, string from, string to, IEnumerable<RegTarget> targets, Action change) =>
        TweakEngine.RecordRegistryChangeAsync(title, from, to, targets, () => { change(); return Task.CompletedTask; });

    private static void OneWay(string title, string to) =>
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = title, FromLabel = "—", ToLabel = to });

    private static async Task<string> RunLog(string file, string args, Action<string>? log, int timeout = 120_000)
    {
        log?.Invoke($"> {Path.GetFileName(file)} {args}");
        var r = await ProcessRunner.RunAsync(file, args, timeout, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
        if (!r.Ok) log?.Invoke($"（退出码 {r.ExitCode}）{ProcessRunner.Shorten(r.StdErr, 200)}");
        return r.StdOut;
    }

    // ───────────────────────── 网络 ─────────────────────────

    /// <summary>网络一键修复：刷新 DNS、重新获取 IP、重置 Winsock 与 TCP/IP。部分项目需要重启才完全生效。</summary>
    public static async Task<string> RepairNetworkAsync(Action<string>? log)
    {
        var ipconfig = Sys("ipconfig.exe");
        var netsh = Sys("netsh.exe");
        await RunLog(ipconfig, "/flushdns", log);
        await RunLog(ipconfig, "/release", log, 60_000);
        await RunLog(ipconfig, "/renew", log, 90_000);
        await RunLog(netsh, "winsock reset", log);
        await RunLog(netsh, "int ip reset", log);
        await RunLog(netsh, "int ipv6 reset", log);
        OneWay("网络一键修复", "已重置 DNS 缓存 / IP / Winsock / TCP-IP");
        return "网络修复完成。Winsock 与 TCP/IP 重置需要重启电脑后才完全生效。";
    }

    public static async Task<string> FlushDnsAsync()
    {
        await ProcessRunner.RunCheckedAsync(Sys("ipconfig.exe"), "/flushdns", "刷新 DNS 缓存");
        return "DNS 缓存已刷新。";
    }

    private const string PolicyExplorerCU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const string PolicyExplorerLM = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    /// <summary>网络图标丢失：删除隐藏网络图标的策略、清除托盘图标记忆、重启网络列表服务与资源管理器。</summary>
    public static async Task<string> FixNetworkIconAsync()
    {
        await RegChangeAsync("修复网络图标丢失", "HideSCANetwork 策略", "已删除",
            new[] { RegTarget.Values(PolicyExplorerCU, "HideSCANetwork"), RegTarget.Values(PolicyExplorerLM, "HideSCANetwork") },
            () =>
            {
                try { RegistryHelper.DeleteValue(PolicyExplorerCU, "HideSCANetwork"); } catch { }
                try { RegistryHelper.DeleteValue(PolicyExplorerLM, "HideSCANetwork"); } catch { }
            });
        await ProcessRunner.PowerShellAsync("foreach($s in 'netprofm','NlaSvc'){ try { Restart-Service -Name $s -Force -ErrorAction Stop } catch {} }", 60_000);
        await SystemActions.RestartExplorerAsync();
        return "已删除隐藏网络图标的策略并重启网络服务与资源管理器。如果仍不显示，请在「设置 → 个性化 → 任务栏 → 其他系统托盘图标」中打开网络图标。";
    }

    // 防火墙规则组使用与系统语言无关的资源名称
    private const string FwDiscovery = "@FirewallAPI.dll,-32752";
    private const string FwFileShare = "@FirewallAPI.dll,-28502";

    public static async Task<string> SetLanSharingAsync(bool on, Action<string>? log)
    {
        var netsh = Sys("netsh.exe");
        var yes = on ? "Yes" : "No";
        await RunLog(netsh, $"advfirewall firewall set rule group=\"{FwDiscovery}\" new enable={yes}", log);
        await RunLog(netsh, $"advfirewall firewall set rule group=\"{FwFileShare}\" new enable={yes}", log);
        if (on)
        {
            foreach (var svc in new[] { "fdPHost", "FDResPub", "SSDPSRV", "upnphost", "LanmanServer", "LanmanWorkstation" })
            {
                await RunLog(Sys("sc.exe"), $"config {svc} start= auto", log);
                await RunLog(Sys("sc.exe"), $"start {svc}", log);
            }
        }
        OneWay(on ? "开启局域网共享" : "关闭局域网共享", on ? "网络发现与文件和打印机共享：已开启" : "网络发现与文件和打印机共享：已关闭");
        return on ? "已开启网络发现与文件和打印机共享（防火墙规则 + 相关服务）。共享只在「专用网络」下生效，公共网络请保持关闭。"
                  : "已关闭网络发现与文件和打印机共享的防火墙规则。";
    }

    private const string LanmanParams = @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters";

    public static async Task<string> SetDefaultSharesAsync(bool enabled)
    {
        await RegChangeAsync(enabled ? "恢复系统默认共享" : "关闭系统默认共享（C$、ADMIN$ 等）", enabled ? "关闭" : "开启", enabled ? "开启" : "关闭",
            new[] { RegTarget.Values(LanmanParams, "AutoShareWks", "AutoShareServer") },
            () =>
            {
                if (enabled)
                {
                    try { RegistryHelper.DeleteValue(LanmanParams, "AutoShareWks"); } catch { }
                    try { RegistryHelper.DeleteValue(LanmanParams, "AutoShareServer"); } catch { }
                }
                else
                {
                    RegistryHelper.SetValue(LanmanParams, "AutoShareWks", 0, RegKind.DWord);
                    RegistryHelper.SetValue(LanmanParams, "AutoShareServer", 0, RegKind.DWord);
                }
            });
        if (!enabled)
            await ProcessRunner.PowerShellAsync("Get-SmbShare -Special $true -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^[A-Z]\\$$|^ADMIN\\$$' } | ForEach-Object { Remove-SmbShare -Name $_.Name -Force -ErrorAction SilentlyContinue }", 60_000);
        return enabled ? "已恢复默认共享，重启电脑后生效。" : "已关闭 C$、D$、ADMIN$ 等默认共享（IPC$ 为系统必需，保留），重启后也不会再自动创建。";
    }

    // ───────────────────────── 移动热点 ─────────────────────────

    public sealed record HotspotInfo(string Ssid, string Passphrase, bool IsOn, int Clients, string? Error);

    private static Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager GetTethering()
    {
        var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()
                      ?? throw new FriendlyException("当前没有可共享的网络连接（电脑本身需要先联网）。");
        return Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
    }

    public static async Task<HotspotInfo> ReadHotspotAsync() => await Task.Run(() =>
    {
        try
        {
            var m = GetTethering();
            var cfg = m.GetCurrentAccessPointConfiguration();
            return new HotspotInfo(cfg.Ssid, cfg.Passphrase,
                m.TetheringOperationalState == Windows.Networking.NetworkOperators.TetheringOperationalState.On, (int)m.ClientCount, null);
        }
        catch (Exception e)
        {
            return new HotspotInfo("", "", false, 0, e is FriendlyException ? e.Message : "无法读取移动热点：" + e.Message);
        }
    });

    public static async Task<string> StartHotspotAsync(string ssid, string pass)
    {
        if (ssid.Trim().Length == 0) throw new FriendlyException("请填写热点名称。");
        if (pass.Length < 8) throw new FriendlyException("密码至少 8 位。");
        var m = GetTethering();
        var cfg = m.GetCurrentAccessPointConfiguration();
        if (cfg.Ssid != ssid || cfg.Passphrase != pass)
        {
            cfg.Ssid = ssid.Trim();
            cfg.Passphrase = pass;
            await m.ConfigureAccessPointAsync(cfg);
        }
        var r = await m.StartTetheringAsync();
        if (r.Status != Windows.Networking.NetworkOperators.TetheringOperationStatus.Success)
            throw new FriendlyException($"开启失败：{TetherText(r.Status)}{(string.IsNullOrEmpty(r.AdditionalErrorMessage) ? "" : "（" + r.AdditionalErrorMessage + "）")}");
        Logger.Success("已开启移动热点：" + ssid);
        return $"移动热点「{ssid}」已开启。";
    }

    public static async Task<string> StopHotspotAsync()
    {
        var m = GetTethering();
        var r = await m.StopTetheringAsync();
        if (r.Status != Windows.Networking.NetworkOperators.TetheringOperationStatus.Success)
            throw new FriendlyException("关闭失败：" + TetherText(r.Status));
        return "移动热点已关闭。";
    }

    private static string TetherText(Windows.Networking.NetworkOperators.TetheringOperationStatus s) => s switch
    {
        Windows.Networking.NetworkOperators.TetheringOperationStatus.WiFiDeviceOff => "无线网卡已关闭",
        Windows.Networking.NetworkOperators.TetheringOperationStatus.MobileBroadbandDeviceOff => "移动宽带设备已关闭",
        Windows.Networking.NetworkOperators.TetheringOperationStatus.EntitlementCheckFailure => "运营商不允许共享",
        Windows.Networking.NetworkOperators.TetheringOperationStatus.OperationInProgress => "上一个操作还在进行中",
        Windows.Networking.NetworkOperators.TetheringOperationStatus.BluetoothDeviceOff => "蓝牙已关闭",
        Windows.Networking.NetworkOperators.TetheringOperationStatus.NetworkLimitedConnectivity => "网络连接受限",
        _ => s.ToString(),
    };

    // ───────────────────────── 打印机 ─────────────────────────

    private const string PrintKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Print";
    private const string PrintRpcPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC";

    /// <summary>共享打印机修复写入的内容（界面上原样展示给用户）。</summary>
    public const string PrinterFixDetails =
        "将做以下修改（都会先备份，可在「操作历史」中撤销）：\n" +
        "1. HKLM\\SYSTEM\\CurrentControlSet\\Control\\Print\n   RpcAuthnLevelPrivacyEnabled = 0（DWORD）\n   —— 解决连接共享打印机报 0x0000011b。需要在「共享打印机的那台电脑」上执行。\n" +
        "2. HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows NT\\Printers\\RPC\n   RpcUseNamedPipeProtocol = 1、RpcProtocols = 7、ForceKerberosForRpc = 0（DWORD）\n   —— Windows 11 22H2 起默认改用 TCP 连接打印服务，与旧系统共享打印机不兼容，常见报错 0x00000709 / 0x0000011b。在「连接打印机的电脑」上执行。\n" +
        "3. 重启「Print Spooler（打印后台处理程序）」服务。\n\n" +
        "说明：第 1 项会降低打印 RPC 的加密要求（微软为修复漏洞 CVE-2021-1678 引入），只建议在可信的家庭 / 办公局域网中使用。";

    public static async Task<string> FixSharedPrinterAsync()
    {
        await RegChangeAsync("共享打印机连接修复（0x0000011b / 0x00000709）", "默认", "已修改",
            new[]
            {
                RegTarget.Values(PrintKey, "RpcAuthnLevelPrivacyEnabled"),
                RegTarget.Values(PrintRpcPolicy, "RpcUseNamedPipeProtocol", "RpcProtocols", "ForceKerberosForRpc"),
            },
            () =>
            {
                RegistryHelper.SetValue(PrintKey, "RpcAuthnLevelPrivacyEnabled", 0, RegKind.DWord);
                RegistryHelper.SetValue(PrintRpcPolicy, "RpcUseNamedPipeProtocol", 1, RegKind.DWord);
                RegistryHelper.SetValue(PrintRpcPolicy, "RpcProtocols", 7, RegKind.DWord);
                RegistryHelper.SetValue(PrintRpcPolicy, "ForceKerberosForRpc", 0, RegKind.DWord);
            });
        await RestartSpoolerAsync(false);
        return "已修改打印机连接相关设置并重启打印服务。请删除原来连接失败的打印机后重新添加。";
    }

    public static async Task<string> RestartSpoolerAsync(bool clearQueue)
    {
        await ProcessRunner.PowerShellAsync("Stop-Service -Name Spooler -Force -ErrorAction SilentlyContinue", 60_000);
        var removed = 0;
        if (clearQueue)
        {
            var dir = Path.Combine(ProcessRunner.System32, "spool", "PRINTERS");
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    try { File.Delete(f); removed++; } catch { }
                }
            }
            catch { }
        }
        var r = await ProcessRunner.PowerShellAsync("Start-Service -Name Spooler -ErrorAction Stop; 'ok'", 60_000);
        if (!r.StdOut.Contains("ok")) throw new FriendlyException("打印服务启动失败：" + ProcessRunner.Shorten(r.StdErr));
        if (clearQueue) OneWay("清空打印队列", $"已删除 {removed} 个卡住的打印任务");
        return clearQueue ? $"已清空打印队列（{removed} 个文件）并重启打印服务。" : "打印服务已重启。";
    }

    // ───────────────────────── 定时关机 ─────────────────────────

    public static async Task<string> ScheduleShutdownAsync(int seconds)
    {
        if (seconds < 60 || seconds > 315_360_000) throw new FriendlyException("时间不正确。");
        await ProcessRunner.RunAsync(Sys("shutdown.exe"), "/a", 10_000); // 先取消已有的计划
        await ProcessRunner.RunCheckedAsync(Sys("shutdown.exe"), $"/s /t {seconds} /c \"一维PC工具箱：定时关机\"", "设置定时关机");
        var at = DateTime.Now.AddSeconds(seconds);
        Logger.Info($"已设置定时关机：{at:MM-dd HH:mm}");
        return $"将在 {at:M月d日 HH:mm} 关机（{FormatSpan(seconds)}后）。到时会自动关闭所有程序，请提前保存工作。";
    }

    public static async Task<string> CancelShutdownAsync()
    {
        var r = await ProcessRunner.RunAsync(Sys("shutdown.exe"), "/a", 10_000);
        return r.ExitCode == 0 ? "已取消定时关机。" : "当前没有计划中的关机。";
    }

    private static string FormatSpan(int s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} 小时 {t.Minutes} 分钟" : $"{t.Minutes} 分钟";
    }

    // ───────────────────────── 电源方案 ─────────────────────────

    public const string SchemeBalanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string SchemeHigh = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string SchemeUltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    public static async Task<string?> ActiveSchemeAsync()
    {
        var r = await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/getactivescheme", 15_000);
        var m = Regex.Match(r.StdOut, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    public static async Task<string> SetSchemeAsync(string which)
    {
        var prev = await ActiveSchemeAsync() ?? "";
        var powercfg = Sys("powercfg.exe");
        string guid, name;
        switch (which)
        {
            case "ultimate":
            {
                // 已经有卓越性能方案就直接用，没有就从系统模板复制一个
                var list = await ProcessRunner.RunAsync(powercfg, "/list", 15_000);
                var existing = Regex.Matches(list.StdOut, @"([0-9a-fA-F\-]{36})\s+\(([^)]*)\)").Cast<Match>()
                    .FirstOrDefault(m => m.Groups[2].Value.Contains("卓越") || m.Groups[2].Value.Contains("Ultimate", StringComparison.OrdinalIgnoreCase));
                if (existing != null) guid = existing.Groups[1].Value;
                else
                {
                    var dup = await ProcessRunner.RunAsync(powercfg, "-duplicatescheme " + SchemeUltimateTemplate, 15_000);
                    var m = Regex.Match(dup.StdOut, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                    if (!m.Success) throw new FriendlyException("这台电脑的系统版本不提供「卓越性能」方案，可以使用「高性能」。");
                    guid = m.Value;
                }
                name = "卓越性能";
                break;
            }
            case "high": guid = SchemeHigh; name = "高性能"; break;
            default: guid = SchemeBalanced; name = "平衡"; break;
        }
        var r = await ProcessRunner.RunAsync(powercfg, "/setactive " + guid, 15_000);
        if (!r.Ok)
        {
            if (which == "high") throw new FriendlyException("切换失败：部分新电脑（现代待机）没有「高性能」方案，可以在「设置 → 电源」里把电源模式调到「最佳性能」。");
            throw new FriendlyException("切换电源方案失败：" + ProcessRunner.Shorten(r.Combined));
        }
        HistoryService.Add(new HistoryEntry { Kind = "powerscheme", Title = "切换电源方案", FromLabel = prev.Length > 0 ? prev[..8] + "…" : "未知", ToLabel = name, Data = { ["prev"] = prev } });
        return $"已切换到「{name}」电源方案。可在「操作历史」中撤销。";
    }

    // ───────────────────────── U 盘（USB 存储）─────────────────────────

    private const string UsbStor = @"HKLM\SYSTEM\CurrentControlSet\Services\USBSTOR";

    public static bool? UsbStorageEnabled()
    {
        var v = RegistryHelper.GetDword(UsbStor, "Start");
        return v == null ? null : v != 4;
    }

    public static async Task<string> SetUsbStorageAsync(bool enabled)
    {
        await RegChangeAsync(enabled ? "启用 U 盘（USB 存储设备）" : "禁用 U 盘（USB 存储设备）", enabled ? "禁用" : "启用", enabled ? "启用" : "禁用",
            new[] { RegTarget.Values(UsbStor, "Start") },
            () => RegistryHelper.SetValue(UsbStor, "Start", enabled ? 3 : 4, RegKind.DWord));
        return enabled ? "已启用 U 盘。重新插拔 U 盘即可使用。" : "已禁用 U 盘等 USB 存储设备（键盘、鼠标不受影响）。已经插着的 U 盘拔出后再插入就无法使用。";
    }

    // ───────────────────────── UAC ─────────────────────────

    private const string UacKey = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    public static string UacLevelText()
    {
        var lua = RegistryHelper.GetDword(UacKey, "EnableLUA");
        var consent = RegistryHelper.GetDword(UacKey, "ConsentPromptBehaviorAdmin");
        var secure = RegistryHelper.GetDword(UacKey, "PromptOnSecureDesktop");
        if (lua == null && consent == null) return "无法读取";
        if (lua == 0) return "已关闭（不推荐）";
        return (consent, secure) switch
        {
            (2, _) => "始终通知（最高）",
            (5, 1) or (5, null) => "仅在应用尝试更改计算机时通知（默认）",
            (5, 0) => "仅在应用尝试更改计算机时通知（不降低桌面亮度）",
            (0, _) => "从不通知",
            _ => $"自定义（ConsentPromptBehaviorAdmin = {consent}）",
        };
    }

    // ───────────────────────── Office ─────────────────────────

    private const string OfficeUpdatePolicy = @"HKLM\SOFTWARE\Policies\Microsoft\office\16.0\common\officeupdate";

    public static async Task<string> SetOfficeAutoUpdateAsync(bool enabled)
    {
        await RegChangeAsync(enabled ? "恢复 Office 自动更新" : "关闭 Office 自动更新", enabled ? "关闭" : "默认", enabled ? "默认" : "关闭",
            new[] { RegTarget.Values(OfficeUpdatePolicy, "enableautomaticupdates", "hideenabledisableupdates") },
            () =>
            {
                if (enabled)
                {
                    try { RegistryHelper.DeleteValue(OfficeUpdatePolicy, "enableautomaticupdates"); } catch { }
                    try { RegistryHelper.DeleteValue(OfficeUpdatePolicy, "hideenabledisableupdates"); } catch { }
                }
                else
                {
                    RegistryHelper.SetValue(OfficeUpdatePolicy, "enableautomaticupdates", 0, RegKind.DWord);
                    RegistryHelper.SetValue(OfficeUpdatePolicy, "hideenabledisableupdates", 1, RegKind.DWord);
                }
            });
        return enabled ? "已恢复 Office（2016 及以后 / Microsoft 365）自动更新。" : "已通过组策略关闭 Office（2016 及以后 / Microsoft 365）自动更新。需要时可以在这里恢复。";
    }

    /// <summary>微软官方「从电脑卸载 Office」说明页（含官方卸载支持工具的下载）。</summary>
    public const string OfficeUninstallUrl = "https://support.microsoft.com/zh-cn/office/9dd49b83-264a-477a-8fcc-2fdf5dbf61d8";

    // ───────────────────────── 应用修复 ─────────────────────────

    public static async Task<string> ReRegisterStoreAsync(Action<string>? log)
    {
        var r = await ProcessRunner.PowerShellAsync(
            "$p = Get-AppxPackage -AllUsers Microsoft.WindowsStore | Select-Object -First 1; " +
            "if (-not $p) { 'NOTFOUND'; exit } " +
            "Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $p.InstallLocation 'AppxManifest.xml') -ErrorAction Stop; 'OK'", 300_000, log);
        if (r.StdOut.Contains("NOTFOUND")) throw new FriendlyException("系统中没有找到 Microsoft Store 应用包。可以运行「wsreset.exe -i」让系统在后台重新安装（需要联网，几分钟后出现在开始菜单）。");
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("重新注册失败：" + ProcessRunner.Shorten(r.StdErr));
        OneWay("重新注册 Microsoft Store", "已完成");
        return "Microsoft Store 已重新注册。";
    }

    public static readonly (string Package, string Name)[] ResettableApps =
    {
        ("Microsoft.WindowsStore", "Microsoft Store"),
        ("Microsoft.Windows.Photos", "照片"),
        ("Microsoft.WindowsCalculator", "计算器"),
        ("Microsoft.WindowsNotepad", "记事本"),
        ("Microsoft.ScreenSketch", "截图工具"),
        ("Microsoft.Paint", "画图"),
        ("Microsoft.ZuneMusic", "媒体播放器"),
        ("Microsoft.WindowsCamera", "相机"),
        ("Microsoft.WindowsAlarms", "时钟"),
        ("Microsoft.MicrosoftStickyNotes", "便笺"),
        ("Microsoft.YourPhone", "手机连接"),
        ("Microsoft.WindowsTerminal", "Windows 终端"),
    };

    /// <summary>重置系统应用（相当于「设置 → 应用 → 高级选项 → 重置」，会清除该应用的数据）。</summary>
    public static async Task<string> ResetAppAsync(string package, string name)
    {
        var r = await ProcessRunner.PowerShellAsync(
            $"$p = Get-AppxPackage -Name '{package.Replace("'", "''")}' | Select-Object -First 1; if (-not $p) {{ 'NOTFOUND'; exit }}; " +
            "if (Get-Command Reset-AppxPackage -ErrorAction SilentlyContinue) { $p | Reset-AppxPackage -ErrorAction Stop; 'OK' } else { 'NOCMD' }", 180_000);
        if (r.StdOut.Contains("NOTFOUND")) throw new FriendlyException($"没有安装「{name}」。");
        if (r.StdOut.Contains("NOCMD"))
        {
            ProcessRunner.ShellOpen("ms-settings:appsfeatures");
            return "当前系统不支持命令行重置，已打开「应用」设置，请在其中找到该应用 → 高级选项 → 重置。";
        }
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("重置失败：" + ProcessRunner.Shorten(r.StdErr));
        OneWay($"重置应用：{name}", "已重置（应用数据已清除）");
        return $"「{name}」已重置。";
    }

    public static async Task<string> RepairSearchAsync(Action<string>? log)
    {
        var r = await ProcessRunner.PowerShellAsync(
            "try { Restart-Service -Name WSearch -Force -ErrorAction Stop; 'SVC' } catch { 'SVCFAIL:' + $_.Exception.Message }; " +
            "Get-Process -Name SearchHost,SearchApp,SearchUI -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; 'DONE'", 120_000, log);
        OneWay("修复 Windows 搜索", "已重启搜索服务与搜索界面");
        return r.StdOut.Contains("SVCFAIL")
            ? "已重启搜索界面，但 Windows Search 服务重启失败（可能已被禁用，可在「服务优化」中改回「自动（延迟启动）」）。"
            : "已重启 Windows Search 服务和搜索界面。如果搜索结果仍不完整，可以点「重建索引」。";
    }

    // ───────────────────────── 运行库检测 ─────────────────────────

    public sealed record RuntimeCheck(string Name, bool? Installed, string Detail, string? WingetId, string? Url, string? Note = null);

    public static Task<List<RuntimeCheck>> CheckRuntimesAsync() => Task.Run(() =>
    {
        var list = new List<RuntimeCheck>();
        var arp = ReadUninstallNames();

        string? VcVersion(string arch)
        {
            var key = arch == "x64"
                ? @"HKLM\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64"
                : @"HKLM\SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\X86";
            return RegistryHelper.GetDword(key, "Installed") == 1 ? RegistryHelper.GetString(key, "Version") ?? "已安装" : null;
        }
        const string vcUrl = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist";
        foreach (var arch in new[] { "x64", "x86" })
        {
            var v = VcVersion(arch);
            list.Add(new RuntimeCheck($"VC++ 2015-2022 运行库（{arch}）", v != null, v ?? "未安装", $"Microsoft.VCRedist.2015+.{arch}", vcUrl,
                arch == "x86" ? "32 位游戏和老软件需要，64 位系统也建议安装" : null));
        }
        foreach (var year in new[] { "2013", "2012", "2010", "2008" })
            foreach (var arch in new[] { "x64", "x86" })
            {
                var hit = arp.FirstOrDefault(n => n.Contains($"Visual C++ {year}") && n.Contains(arch, StringComparison.OrdinalIgnoreCase));
                list.Add(new RuntimeCheck($"VC++ {year} 运行库（{arch}）", hit != null, hit ?? "未安装", $"Microsoft.VCRedist.{year}.{arch}", vcUrl, "较老的游戏可能需要"));
            }

        var sys32 = ProcessRunner.System32;
        var wow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64");
        bool Has(string dir, string f) => File.Exists(Path.Combine(dir, f));
        var dx64 = Has(sys32, "d3dx9_43.dll") && Has(sys32, "xinput1_3.dll");
        var dx32 = !Directory.Exists(wow) || Has(wow, "d3dx9_43.dll") && Has(wow, "xinput1_3.dll");
        list.Add(new RuntimeCheck("DirectX 9.0c 组件（d3dx9 / xinput1_3 等）", dx64 && dx32,
            dx64 && dx32 ? "已安装" : "缺少 d3dx9_43.dll / xinput1_3.dll 等文件", "Microsoft.DirectX", "https://www.microsoft.com/download/details.aspx?id=35",
            "Windows 自带 DirectX 12，但很多老游戏还需要这些 DirectX 9 附加组件"));

        var rel = RegistryHelper.GetDword(@"HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release");
        var fx = rel switch { >= 533320 => "4.8.1", >= 528040 => "4.8", >= 461808 => "4.7.2", >= 394802 => "4.6.2", > 0 => "4.x（较旧）", _ => null };
        list.Add(new RuntimeCheck(".NET Framework 4.8", rel >= 528040, fx != null ? "已安装 " + fx : "未安装", null, "https://dotnet.microsoft.com/download/dotnet-framework/net48"));
        var fx35 = RegistryHelper.GetDword(@"HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5", "Install") == 1;
        list.Add(new RuntimeCheck(".NET Framework 3.5（含 2.0）", fx35, fx35 ? "已启用" : "未启用", null, null, "可点「启用」通过 Windows 功能安装（需要联网）"));

        var desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
        foreach (var major in new[] { "6", "8", "9" })
        {
            var vers = Directory.Exists(desk) ? Directory.GetDirectories(desk, major + ".*").Select(Path.GetFileName).OrderByDescending(x => x).ToList() : new List<string?>();
            list.Add(new RuntimeCheck($".NET {major} 桌面运行时", vers.Count > 0, vers.Count > 0 ? "已安装 " + vers[0] : "未安装",
                $"Microsoft.DotNet.DesktopRuntime.{major}", $"https://dotnet.microsoft.com/download/dotnet/{major}.0"));
        }

        var wv = RegistryHelper.GetString(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv")
                 ?? RegistryHelper.GetString(@"HKCU\Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv");
        var wvOk = !string.IsNullOrEmpty(wv) && wv != "0.0.0.0";
        list.Add(new RuntimeCheck("WebView2 运行时", wvOk, wvOk ? "已安装 " + wv : "未安装", "Microsoft.EdgeWebView2Runtime", "https://developer.microsoft.com/microsoft-edge/webview2/"));
        return list;
    });

    private static List<string> ReadUninstallNames()
    {
        var names = new List<string>();
        foreach (var root in new[] { @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            foreach (var sub in RegistryHelper.SubKeyNames(root))
            {
                var n = RegistryHelper.GetString(root + "\\" + sub, "DisplayName");
                if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
            }
        return names;
    }

    public static async Task<string> EnableNetFx3Async(Action<string>? log)
    {
        var r = await ProcessRunner.RunAsync(Sys("dism.exe"), "/Online /Enable-Feature /FeatureName:NetFx3 /All /NoRestart", 1_800_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
        if (r.ExitCode is not (0 or 3010)) throw new FriendlyException($"启用失败（退出码 {r.ExitCode}）。需要联网并能访问 Windows 更新；如果公司电脑使用了 WSUS，可能需要管理员处理。");
        OneWay("启用 .NET Framework 3.5", "已启用");
        return r.ExitCode == 3010 ? "已启用 .NET Framework 3.5，重启电脑后完成。" : "已启用 .NET Framework 3.5。";
    }

    // ───────────────────────── 主机信息 / TPM / BitLocker ─────────────────────────

    public static Task<List<(string Key, string Value)>> ReadMachineInfoAsync() => Task.Run(() =>
    {
        static string S(object? o) => o switch { null => "", string s => s.Trim(), _ => o.ToString()?.Trim() ?? "" };
        static string Or(string s) => string.IsNullOrWhiteSpace(s) || s is "To be filled by O.E.M." or "Default string" or "System Serial Number" or "None" ? "无法读取" : s;
        var cs = Wmi.Query(@"root\cimv2", "SELECT Manufacturer, Model, SystemFamily, SystemSKUNumber FROM Win32_ComputerSystem").FirstOrDefault() ?? new();
        var prod = Wmi.Query(@"root\cimv2", "SELECT Name, Vendor, Version, IdentifyingNumber, UUID FROM Win32_ComputerSystemProduct").FirstOrDefault() ?? new();
        var bios = Wmi.Query(@"root\cimv2", "SELECT SerialNumber, SMBIOSBIOSVersion, Manufacturer, ReleaseDate FROM Win32_BIOS").FirstOrDefault() ?? new();
        var board = Wmi.Query(@"root\cimv2", "SELECT Manufacturer, Product, SerialNumber FROM Win32_BaseBoard").FirstOrDefault() ?? new();
        var encl = Wmi.Query(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure").FirstOrDefault() ?? new();
        string Get(Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) ? S(v) : "";
        var rel = Get(bios, "ReleaseDate");
        if (rel.Length >= 8) rel = $"{rel[..4]}-{rel[4..6]}-{rel[6..8]}";
        var chassis = encl.TryGetValue("ChassisTypes", out var ct) && ct is ushort[] arr && arr.Length > 0 ? ChassisText(arr[0]) : "无法读取";
        return new List<(string, string)>
        {
            ("品牌（制造商）", Or(Get(cs, "Manufacturer"))),
            ("型号", Or(Get(cs, "Model"))),
            ("产品系列", Or(Get(cs, "SystemFamily"))),
            ("产品型号 / SKU", Or(Get(cs, "SystemSKUNumber"))),
            ("主机序列号（SN）", Or(Get(bios, "SerialNumber"))),
            ("机型版本", Or(Get(prod, "Version"))),
            ("设备 UUID", Or(Get(prod, "UUID"))),
            ("机箱类型", chassis),
            ("主板", Or($"{Get(board, "Manufacturer")} {Get(board, "Product")}".Trim())),
            ("主板序列号", Or(Get(board, "SerialNumber"))),
            ("BIOS 版本", Or($"{Get(bios, "Manufacturer")} {Get(bios, "SMBIOSBIOSVersion")}".Trim())),
            ("BIOS 日期", Or(rel)),
        };
    });

    private static string ChassisText(ushort t) => t switch
    {
        3 or 4 or 5 or 6 or 7 or 15 or 16 => "台式机",
        8 or 9 or 10 or 14 => "笔记本",
        30 or 31 or 32 => "平板 / 二合一",
        13 => "一体机",
        35 or 36 => "迷你主机",
        17 or 23 or 28 => "服务器",
        _ => $"其他（类型 {t}）",
    };

    public static Task<List<(string Key, string Value, bool? Ok)>> ReadSecurityChipAsync() => Task.Run(() =>
    {
        var list = new List<(string, string, bool?)>();
        var tpm = Wmi.Query(@"root\cimv2\security\microsofttpm", "SELECT * FROM Win32_Tpm").FirstOrDefault();
        if (tpm == null) list.Add(("TPM 安全芯片", "未检测到（可能未在 BIOS 中开启，或需要管理员权限）", false));
        else
        {
            var spec = tpm.TryGetValue("SpecVersion", out var sv) ? sv?.ToString() ?? "" : "";
            var ver = spec.Split(',').FirstOrDefault()?.Trim() ?? "";
            var enabled = tpm.TryGetValue("IsEnabled_InitialValue", out var en) && en is true;
            var activated = tpm.TryGetValue("IsActivated_InitialValue", out var ac) && ac is true;
            var maker = tpm.TryGetValue("ManufacturerIdTxt", out var mt) ? mt?.ToString()?.Trim() ?? "" : "";
            list.Add(("TPM 版本", ver.Length > 0 ? ver : "无法读取", ver.StartsWith("2")));
            list.Add(("TPM 状态", $"{(enabled ? "已启用" : "未启用")} · {(activated ? "已激活" : "未激活")}", enabled && activated));
            if (maker.Length > 0) list.Add(("TPM 厂商", maker, null));
        }
        var sb = RegistryHelper.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
        list.Add(("安全启动（Secure Boot）", sb switch { 1 => "已开启", 0 => "未开启", _ => "不支持或无法读取（可能是传统 BIOS 启动）" }, sb == 1));
        var fw = Environment.GetEnvironmentVariable("firmware_type");
        var pe = RegistryHelper.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control", "PEFirmwareType");
        list.Add(("启动方式", pe switch { 2 => "UEFI", 1 => "传统 BIOS（Legacy）", _ => fw ?? "无法读取" }, pe == 2));
        return list;
    });

    public static Task<List<(string Drive, string Status, bool? On)>> ReadBitLockerAsync() => Task.Run(() =>
    {
        var vols = Wmi.Query(@"root\cimv2\security\microsoftvolumeencryption", "SELECT DriveLetter, ProtectionStatus, ConversionStatus, EncryptionMethod FROM Win32_EncryptableVolume");
        var list = new List<(string, string, bool?)>();
        foreach (var v in vols)
        {
            var letter = v.TryGetValue("DriveLetter", out var dl) ? dl?.ToString() ?? "" : "";
            if (letter.Length == 0) continue;
            var prot = v.TryGetValue("ProtectionStatus", out var p) && p != null ? Convert.ToInt32(p) : -1;
            var conv = v.TryGetValue("ConversionStatus", out var c) && c != null ? Convert.ToInt32(c) : -1;
            var convText = conv switch { 0 => "未加密", 1 => "已完全加密", 2 => "正在加密", 3 => "正在解密", 4 => "加密已暂停", 5 => "解密已暂停", _ => "未知" };
            var protText = prot switch { 1 => "保护已开启", 0 => "保护已关闭", _ => "保护状态未知" };
            list.Add((letter, $"{convText} · {protText}", prot == 1));
        }
        return list;
    });

    // ───────────────────────── 蓝屏转储分析 ─────────────────────────

    public sealed record DumpInfo(string File, DateTime Time, uint Code, ulong[] Params, string Name, string Meaning, string? Error);

    /// <summary>读取 C:\Windows\Minidump 里每个 .dmp 文件头中的停止代码和 4 个参数（只读文件头，不需要调试符号）。</summary>
    public static Task<List<DumpInfo>> AnalyzeDumpsAsync() => Task.Run(() =>
    {
        var list = new List<DumpInfo>();
        foreach (var d in CrashLogService.ReadDumps().Take(30))
        {
            try
            {
                var buf = new byte[0x60];
                using (var fs = new System.IO.FileStream(d.Path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                    if (fs.Read(buf, 0, buf.Length) < buf.Length) throw new InvalidDataException("文件太小");
                var sig = System.Text.Encoding.ASCII.GetString(buf, 0, 8);
                uint code;
                ulong[] ps;
                if (sig == "PAGEDU64")
                {
                    code = BitConverter.ToUInt32(buf, 0x38);
                    ps = new[] { BitConverter.ToUInt64(buf, 0x40), BitConverter.ToUInt64(buf, 0x48), BitConverter.ToUInt64(buf, 0x50), BitConverter.ToUInt64(buf, 0x58) };
                }
                else if (sig == "PAGEDUMP")
                {
                    code = BitConverter.ToUInt32(buf, 0x28);
                    ps = new ulong[] { BitConverter.ToUInt32(buf, 0x2C), BitConverter.ToUInt32(buf, 0x30), BitConverter.ToUInt32(buf, 0x34), BitConverter.ToUInt32(buf, 0x38) };
                }
                else throw new InvalidDataException("不是可识别的内核转储文件");
                var (name, meaning) = BugCheckText(code);
                list.Add(new DumpInfo(d.Path, d.Time, code, ps, name, meaning, null));
            }
            catch (UnauthorizedAccessException)
            {
                list.Add(new DumpInfo(d.Path, d.Time, 0, Array.Empty<ulong>(), "", "", "没有权限读取（请以管理员身份运行）"));
            }
            catch (Exception e)
            {
                list.Add(new DumpInfo(d.Path, d.Time, 0, Array.Empty<ulong>(), "", "", e.Message));
            }
        }
        return list;
    });

    public static (string Name, string Meaning) BugCheckText(uint code)
    {
        var c = (code & 0x10000000) != 0 && code < 0x20000000 ? code & ~0x10000000u : code;
        return c switch
        {
            0x0A => ("IRQL_NOT_LESS_OR_EQUAL", "驱动程序在过高的中断级别访问了无效内存。多为驱动问题，其次是内存条。"),
            0x19 => ("BAD_POOL_HEADER", "内核内存池损坏，多为驱动程序问题。"),
            0x1A => ("MEMORY_MANAGEMENT", "内存管理出错。常见于内存条故障、超频或驱动问题，可用 Windows 内存诊断检查。"),
            0x1E => ("KMODE_EXCEPTION_NOT_HANDLED", "内核程序出现未处理的异常，常见于驱动或硬件故障。"),
            0x24 => ("NTFS_FILE_SYSTEM", "NTFS 文件系统出错，建议检查硬盘健康并运行磁盘检查。"),
            0x3B => ("SYSTEM_SERVICE_EXCEPTION", "系统服务执行时出错，常见于显卡驱动、安全软件或虚拟化软件。"),
            0x50 => ("PAGE_FAULT_IN_NONPAGED_AREA", "访问了无效的内存地址。可能是内存条、驱动或安全软件引起。"),
            0x77 => ("KERNEL_STACK_INPAGE_ERROR", "无法从硬盘读取内核数据，检查硬盘、数据线和虚拟内存。"),
            0x7A => ("KERNEL_DATA_INPAGE_ERROR", "无法从硬盘读取内核数据，检查硬盘健康、数据线和虚拟内存。"),
            0x7B => ("INACCESSIBLE_BOOT_DEVICE", "无法访问启动盘：可能改过 BIOS 硬盘模式（AHCI / RAID）或存储驱动异常。"),
            0x7E => ("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "系统线程发生未处理的异常，多为驱动问题（参数 2 是出错地址）。"),
            0x7F => ("UNEXPECTED_KERNEL_MODE_TRAP", "处理器捕获到无法处理的异常，常见于超频、过热或硬件故障。"),
            0x8E => ("KERNEL_MODE_EXCEPTION_NOT_HANDLED", "内核模式异常未处理，常见于驱动或内存问题。"),
            0x9C => ("MACHINE_CHECK_EXCEPTION", "处理器报告了硬件错误，检查 CPU、内存、散热和电源。"),
            0x9F => ("DRIVER_POWER_STATE_FAILURE", "某个驱动在睡眠 / 唤醒 / 关机时没有正确处理电源状态，更新或回退相关驱动。"),
            0xA0 => ("INTERNAL_POWER_ERROR", "电源管理出错，常见于休眠文件或电源驱动问题。"),
            0xBE => ("ATTEMPTED_WRITE_TO_READONLY_MEMORY", "驱动试图写入只读内存，多为驱动问题。"),
            0xC2 => ("BAD_POOL_CALLER", "驱动以错误方式申请或释放内存，多为驱动问题。"),
            0xC4 => ("DRIVER_VERIFIER_DETECTED_VIOLATION", "「驱动程序验证程序」发现了违规的驱动。若不是有意开启，可运行 verifier /reset 关闭。"),
            0xC5 => ("DRIVER_CORRUPTED_EXPOOL", "驱动破坏了系统内存池，多为驱动问题。"),
            0xD1 => ("DRIVER_IRQL_NOT_LESS_OR_EQUAL", "驱动访问了无效的内存地址，常见于网卡、声卡、显卡或安全软件驱动。"),
            0xE2 => ("MANUALLY_INITIATED_CRASH", "手动触发的蓝屏（如按键组合或调试工具），不是故障。"),
            0xEF => ("CRITICAL_PROCESS_DIED", "关键系统进程意外结束，可能是系统文件损坏，可在「系统维护」中运行 SFC / DISM。"),
            0xF4 => ("CRITICAL_OBJECT_TERMINATION", "关键进程或线程意外退出，常见于硬盘故障或系统文件损坏。"),
            0xF7 => ("DRIVER_OVERRAN_STACK_BUFFER", "驱动发生栈缓冲区溢出，多为驱动问题。"),
            0xFC => ("ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", "试图执行不可执行的内存，多为驱动问题。"),
            0x101 => ("CLOCK_WATCHDOG_TIMEOUT", "某个处理器核心长时间无响应，常见于超频、电压不稳或 BIOS 需要更新。"),
            0x109 => ("CRITICAL_STRUCTURE_CORRUPTION", "内核关键数据被修改，可能是驱动、内存故障或第三方安全 / 破解软件。"),
            0x116 => ("VIDEO_TDR_FAILURE", "显卡驱动无响应且无法恢复。更新或回退显卡驱动，检查显卡温度和超频。"),
            0x117 => ("VIDEO_TDR_TIMEOUT_DETECTED", "显卡驱动响应超时，处理方法同上。"),
            0x119 => ("VIDEO_SCHEDULER_INTERNAL_ERROR", "显卡调度出错，多为显卡驱动问题。"),
            0x124 => ("WHEA_UNCORRECTABLE_ERROR", "硬件报告了无法纠正的错误：检查 CPU / 内存超频、散热、电源和 BIOS。"),
            0x133 => ("DPC_WATCHDOG_VIOLATION", "驱动执行时间过长，常见于固态硬盘固件 / 存储驱动或外设驱动。"),
            0x139 => ("KERNEL_SECURITY_CHECK_FAILURE", "内核数据结构损坏，常见于驱动不兼容或内存问题。"),
            0x13A => ("KERNEL_MODE_HEAP_CORRUPTION", "内核堆内存损坏，多为驱动问题。"),
            0x154 => ("UNEXPECTED_STORE_EXCEPTION", "内存压缩 / 存储出现异常，检查硬盘健康和内存。"),
            0x1E0 => ("ILLEGAL_ATS_INITIALIZATION", "设备地址转换初始化异常，多为驱动或硬件问题。"),
            0xC000021A => ("STATUS_SYSTEM_PROCESS_TERMINATED", "关键用户模式进程（如 winlogon / csrss）异常结束，可能是系统文件损坏或不兼容的软件。"),
            _ => ("", "这个停止代码不在常见列表中。可以用停止代码搜索微软官方文档「Bug Check Code Reference」。"),
        };
    }
}
