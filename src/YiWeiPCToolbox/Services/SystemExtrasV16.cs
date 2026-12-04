using System.Text.RegularExpressions;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>v1.6.0 工具中心新增功能的实现（全部用 Windows 自带命令与接口；改系统的操作都进操作历史）。</summary>
public static partial class SystemExtras
{
    public static void EnsureRegisteredV16()
    {
        // 网络类型（公用 / 专用）
        HistoryService.RegisterUndo("netprofile", async e =>
        {
            var r = await ProcessRunner.PowerShellAsync($"Set-NetConnectionProfile -InterfaceIndex {int.Parse(e.Data["if"])} -NetworkCategory {e.Data["cat"]} -ErrorAction Stop", 60_000);
            if (r.ExitCode != 0) throw new FriendlyException("恢复网络类型失败：" + r.Combined.Trim());
        });
        // 授时服务器
        HistoryService.RegisterUndo("ntp", async e =>
        {
            await ProcessRunner.RunAsync(Sys("w32tm.exe"), $"/config /manualpeerlist:\"{e.Data["peers"]}\" /syncfromflags:{e.Data["flags"]} /update", 60_000);
            await ProcessRunner.RunAsync(Sys("w32tm.exe"), "/resync /force", 60_000);
        });
    }

    // ───────────────────────── 托盘图标全部显示 ─────────────────────────

    private const string NotifyIcons = @"HKCU\Control Panel\NotifyIconSettings";

    public static async Task<string> ShowAllTrayIconsAsync()
    {
        var keys = RegistryHelper.SubKeyNames(NotifyIcons).Select(k => NotifyIcons + "\\" + k).ToList();
        if (keys.Count == 0) return "没有读到托盘图标设置（HKCU\\Control Panel\\NotifyIconSettings 为空）。这个功能只适用于 Windows 11。";
        var hidden = keys.Where(k => RegistryHelper.GetValue(k, "IsPromoted") is not int v || v != 1).ToList();
        if (hidden.Count == 0) return $"全部 {keys.Count} 个托盘图标都已经显示在任务栏上了。";
        await TweakEngine.RecordRegistryChangeAsync($"托盘图标全部显示（{hidden.Count} 个）", "部分隐藏", "全部显示",
            hidden.Select(k => RegTarget.Values(k, "IsPromoted")),
            () => { foreach (var k in hidden) RegistryHelper.SetRaw(k, "IsPromoted", 1, RegistryValueKind.DWord); return Task.CompletedTask; });
        return $"已把 {hidden.Count} 个隐藏的托盘图标设为直接显示（共 {keys.Count} 个），即时生效，可在操作历史撤销。之后新装的软件图标仍按系统默认隐藏，需要时再点一次。";
    }

    // ───────────────────────── 合盖 / 电源键动作 ─────────────────────────

    private const string SubButtons = "4f971e89-eebd-4455-a8de-9e59040e7347";
    public const string LidAction = "5ca83367-6e45-459f-a27b-476b1d01c936";
    public const string PowerButtonAction = "7648efa3-dd9c-4e3e-b566-50f929386280";
    private static readonly string[] ActionNames = { "不执行任何操作", "睡眠", "休眠", "关机", "关闭显示器" };

    private static string ActName(int v) => v >= 0 && v < ActionNames.Length ? ActionNames[v] : $"未知（{v}）";

    public static async Task<string> ButtonActionsStatusAsync()
    {
        var lid = await ReadPowerIndexAsync(SubButtons, LidAction);
        var pb = await ReadPowerIndexAsync(SubButtons, PowerButtonAction);
        return $"合盖：{(lid is { } l ? $"插电「{ActName(l.Ac)}」· 电池「{ActName(l.Dc)}」" : "无法读取（台式机没有此项）")}\n" +
               $"电源键：{(pb is { } p ? $"插电「{ActName(p.Ac)}」· 电池「{ActName(p.Dc)}」" : "无法读取")}";
    }

    /// <summary>value：0 不操作 / 1 睡眠 / 2 休眠 / 3 关机 / 4 关闭显示器（仅电源键）。插电与电池同时设置。</summary>
    public static async Task<string> SetButtonActionAsync(string setting, int value)
    {
        var what = setting == LidAction ? "合盖" : "按电源键";
        var cur = await ReadPowerIndexAsync(SubButtons, setting) ?? throw new FriendlyException($"本机电源方案里没有「{what}」选项（台式机通常没有合盖设置）。");
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setacvalueindex SCHEME_CURRENT {SubButtons} {setting} {value}", "设置" + what);
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setdcvalueindex SCHEME_CURRENT {SubButtons} {setting} {value}", "设置" + what);
        await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/setactive SCHEME_CURRENT");
        HistoryService.Add(new HistoryEntry
        {
            Kind = "powercfg_idx", Title = $"{what}时：{ActName(value)}", FromLabel = $"插电 {ActName(cur.Ac)} / 电池 {ActName(cur.Dc)}", ToLabel = ActName(value),
            Data = new() { ["sub"] = SubButtons, ["set"] = setting, ["ac"] = cur.Ac.ToString(), ["dc"] = cur.Dc.ToString() },
        });
        var warn = value == 0 && setting == LidAction ? "\n注意：合盖后电脑继续运行，放进包里前请先睡眠或关机，避免发热耗电。" : "";
        return $"已设置：{what}时「{ActName(value)}」（插电和电池都生效），可在操作历史撤销。{warn}";
    }

    // ───────────────────────── USB 选择性暂停 ─────────────────────────

    private const string SubUsb = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string UsbSelectiveSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    public static async Task<string> UsbSuspendStatusAsync()
    {
        var v = await ReadPowerIndexAsync(SubUsb, UsbSelectiveSuspend);
        return v is { } x ? $"USB 选择性暂停：插电{(x.Ac == 1 ? "开启" : "关闭")} · 电池{(x.Dc == 1 ? "开启" : "关闭")}" : "USB 选择性暂停：无法读取（本机电源方案没有此项）";
    }

    public static async Task<string> SetUsbSuspendAsync(bool on)
    {
        var cur = await ReadPowerIndexAsync(SubUsb, UsbSelectiveSuspend) ?? throw new FriendlyException("本机电源方案没有「USB 选择性暂停」选项。");
        var v = on ? 1 : 0;
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setacvalueindex SCHEME_CURRENT {SubUsb} {UsbSelectiveSuspend} {v}", "设置 USB 选择性暂停");
        await ProcessRunner.RunCheckedAsync(Sys("powercfg.exe"), $"/setdcvalueindex SCHEME_CURRENT {SubUsb} {UsbSelectiveSuspend} {v}", "设置 USB 选择性暂停");
        await ProcessRunner.RunAsync(Sys("powercfg.exe"), "/setactive SCHEME_CURRENT");
        HistoryService.Add(new HistoryEntry
        {
            Kind = "powercfg_idx", Title = on ? "开启 USB 选择性暂停" : "关闭 USB 选择性暂停", FromLabel = $"插电 {cur.Ac} / 电池 {cur.Dc}", ToLabel = $"插电 {v} / 电池 {v}",
            Data = new() { ["sub"] = SubUsb, ["set"] = UsbSelectiveSuspend, ["ac"] = cur.Ac.ToString(), ["dc"] = cur.Dc.ToString() },
        });
        return on ? "已恢复 USB 选择性暂停（系统默认）。" : "已关闭 USB 选择性暂停：USB 鼠标、键盘、蓝牙适配器不会因省电被断开（笔记本续航略降）。可在操作历史撤销。";
    }

    // ───────────────────────── 中文乱码（代码页 / UTF-8 Beta） ─────────────────────────

    private const string CodePageKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Nls\CodePage";

    public static string CodePageStatus()
    {
        var acp = RegistryHelper.GetString(CodePageKey, "ACP");
        var oem = RegistryHelper.GetString(CodePageKey, "OEMCP");
        if (acp == null || oem == null) return "无法读取系统代码页。";
        var verdict = acp == "65001"
            ? "判断：已开启「Beta 版：使用 Unicode UTF-8 提供全球语言支持」。同花顺、海康、部分老游戏和行业软件可能出现乱码，可点「恢复中文代码页」。"
            : acp == "936"
                ? "判断：非 Unicode 程序的语言是简体中文（936），正常。软件仍乱码多半是软件自身编码问题。"
                : $"判断：非 Unicode 程序的语言不是简体中文（代码页 {acp}），中文老软件会乱码，可点「恢复中文代码页」。";
        return $"ANSI 代码页 ACP = {acp}，OEM 代码页 OEMCP = {oem}\n{verdict}";
    }

    public static async Task<string> RestoreChineseCodePageAsync()
    {
        var acp = RegistryHelper.GetString(CodePageKey, "ACP");
        if (acp == "936" && RegistryHelper.GetString(CodePageKey, "OEMCP") == "936") return "已经是简体中文代码页（936），不需要修改。";
        await TweakEngine.RecordRegistryChangeAsync("恢复简体中文代码页（关闭 UTF-8 Beta）", $"ACP {acp}", "ACP 936",
            new[] { RegTarget.Values(CodePageKey, "ACP", "OEMCP", "MACCP") },
            () =>
            {
                RegistryHelper.SetRaw(CodePageKey, "ACP", "936", RegistryValueKind.String);
                RegistryHelper.SetRaw(CodePageKey, "OEMCP", "936", RegistryValueKind.String);
                RegistryHelper.SetRaw(CodePageKey, "MACCP", "10008", RegistryValueKind.String);
                return Task.CompletedTask;
            });
        await ProcessRunner.PowerShellAsync("try { Set-WinSystemLocale -SystemLocale zh-CN -ErrorAction Stop } catch {}", 60_000);
        return "已恢复简体中文代码页（ACP/OEMCP 936），并把「非 Unicode 程序的语言」设为中文（简体，中国）。**必须重启电脑才生效。**可在操作历史撤销。";
    }

    // ───────────────────────── 共享 / NAS 访问 ─────────────────────────

    /// <summary>只读诊断：SMB 客户端签名与来宾策略、最近的来宾登录被拒事件、当前网络类型、已保存的共享凭据数量。不修改任何设置。</summary>
    public static async Task<string> DiagnoseSmbAsync()
    {
        const string script = """
            $o = [ordered]@{}
            try { $c = Get-SmbClientConfiguration -ErrorAction Stop; $o.Sign = [string]$c.RequireSecuritySignature; $o.Guest = [string]$c.EnableInsecureGuestLogons } catch { $o.Sign = '?'; $o.Guest = '?' }
            try { $o.Ev = @(Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-SMBClient/Security'; Id=31017; StartTime=(Get-Date).AddDays(-14)} -ErrorAction Stop).Count } catch { $o.Ev = 0 }
            try { $o.Net = (@(Get-NetConnectionProfile -ErrorAction Stop | ForEach-Object { $_.Name + '：' + $_.NetworkCategory }) -join '；') } catch { $o.Net = '?' }
            $o.Cred = @(cmdkey /list | Select-String 'Target:|目标:' | Where-Object { $_ -notmatch 'MicrosoftAccount|WindowsLive|git:|virtualapp|OneDrive|LegacyGeneric:target=Microsoft' }).Count
            $o.Use = @(net use | Select-String '\\\\').Count
            $o | ConvertTo-Json -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 60_000);
        var json = r.StdOut.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("{"));
        if (json == null) return "无法读取共享访问相关设置：" + r.Combined.Trim();
        using var d = System.Text.Json.JsonDocument.Parse(json);
        string S(string k) => d.RootElement.TryGetProperty(k, out var v) ? v.ToString() : "?";
        var lines = new List<string>
        {
            $"SMB 客户端要求签名：{(S("Sign") == "True" ? "是（Win11 24H2 起的默认值，部分老 NAS / 路由器共享会连不上）" : S("Sign") == "False" ? "否" : "无法读取")}",
            $"允许不安全的来宾登录：{(S("Guest") == "True" ? "是" : S("Guest") == "False" ? "否（系统默认，安全）" : "无法读取")}",
            $"最近 14 天「来宾访问被阻止」事件（31017）：{S("Ev")} 次",
            $"当前网络与类型：{S("Net")}",
            $"已保存的共享 / 远程凭据：{S("Cred")} 条；当前已连接的共享：{S("Use")} 个",
            "",
            "建议：",
        };
        if (S("Ev") != "0" && S("Ev") != "?")
            lines.Add("• 有「来宾访问被阻止」记录：说明共享设备只允许匿名（来宾）访问。请在 NAS / 路由器里建一个用户名和密码，然后用「用账号密码连接」。本程序不提供开启来宾登录或关闭 SMB 签名（会降低安全性）。");
        if (S("Net").Contains("Public")) lines.Add("• 有网络是「公用」类型：公用网络下看不到局域网共享，可点「改为专用网络」。");
        lines.Add("• 报错 1219（不允许多重连接）或换了密码连不上：点「清除共享凭据」后重新连接。");
        return string.Join("\n", lines);
    }

    /// <summary>用账号密码连接共享文件夹（net use，记住连接）。密码只传给系统命令，不保存在本程序里。</summary>
    public static async Task<string> ConnectShareAsync(string path, string user, string password)
    {
        path = path.Trim();
        if (!Regex.IsMatch(path, @"^\\\\[^\\/:*?""<>|]+\\[^""]+$")) throw new FriendlyException("共享路径格式应为 \\\\设备名或IP\\共享文件夹，例如 \\\\192.168.1.10\\share。");
        var r = await ProcessRunner.RunAsync(Sys("net.exe"), $"use \"{path}\" \"{password.Replace("\"", "")}\" /user:\"{user.Replace("\"", "")}\" /persistent:yes", 60_000);
        if (r.ExitCode != 0) throw new FriendlyException("连接失败：" + r.Combined.Trim());
        ProcessRunner.ShellOpen(path);
        return $"已连接 {path}，下次开机自动重连。";
    }

    public sealed record SavedCredential(string Target, string Display);

    public static async Task<List<SavedCredential>> ListShareCredentialsAsync()
    {
        var r = await ProcessRunner.RunAsync(Sys("cmdkey.exe"), "/list", 30_000);
        var list = new List<SavedCredential>();
        foreach (Match m in Regex.Matches(r.StdOut, @"(?:Target|目标):\s*(.+)$", RegexOptions.Multiline))
        {
            var t = m.Groups[1].Value.Trim();
            if (Regex.IsMatch(t, "MicrosoftAccount|WindowsLive|git:|virtualapp|OneDrive|MicrosoftOffice|SSO_POP|XblGrts", RegexOptions.IgnoreCase)) continue;
            var host = Regex.Match(t, @"target=(.+)$").Groups[1].Value;
            list.Add(new SavedCredential(t, host.Length > 0 ? host : t));
        }
        return list;
    }

    public static async Task<string> DeleteShareCredentialsAsync(IEnumerable<SavedCredential> creds, bool disconnectAll)
    {
        var n = 0;
        foreach (var c in creds)
        {
            var r = await ProcessRunner.RunAsync(Sys("cmdkey.exe"), $"/delete:\"{c.Target.Replace("\"", "")}\"", 30_000);
            if (r.ExitCode == 0) n++;
        }
        if (disconnectAll) await ProcessRunner.RunAsync(Sys("net.exe"), "use * /delete /y", 60_000);
        return $"已删除 {n} 条共享凭据{(disconnectAll ? "，并断开了所有已映射的共享" : "")}。重新访问共享时会要求输入用户名和密码（此操作不可撤销，凭据需要时重新输入即可）。";
    }

    public static async Task<string> SetNetworksPrivateAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -eq 'Public' } | ForEach-Object { '{0}|{1}' -f $_.InterfaceIndex, $_.Name }", 60_000);
        var items = r.StdOut.Split('\n').Select(l => l.Trim().Split('|', 2)).Where(p => p.Length == 2 && int.TryParse(p[0], out _)).ToList();
        if (items.Count == 0) return "当前没有「公用」类型的网络，不需要修改。";
        var done = new List<string>();
        foreach (var p in items)
        {
            var s = await ProcessRunner.PowerShellAsync($"Set-NetConnectionProfile -InterfaceIndex {p[0]} -NetworkCategory Private -ErrorAction Stop", 60_000);
            if (s.ExitCode != 0) continue;
            done.Add(p[1]);
            HistoryService.Add(new HistoryEntry { Kind = "netprofile", Title = $"网络「{p[1]}」改为专用", FromLabel = "公用", ToLabel = "专用", Data = new() { ["if"] = p[0], ["cat"] = "Public" } });
        }
        return done.Count == 0 ? "修改失败（可能被组策略锁定）。" : $"已把 {string.Join("、", done)} 改为专用网络（只建议在家庭 / 办公室的可信网络这样做），可在操作历史撤销。";
    }

    // ───────────────────────── 时间校准（国内授时服务器） ─────────────────────────

    public static async Task<string> SyncTimeChinaAsync()
    {
        var par = @"HKLM\SYSTEM\CurrentControlSet\Services\W32Time\Parameters";
        var oldPeers = RegistryHelper.GetString(par, "NtpServer") ?? "time.windows.com,0x9";
        var oldType = RegistryHelper.GetString(par, "Type") ?? "NTP";
        await ProcessRunner.RunAsync(Sys("sc.exe"), "config w32time start= auto", 30_000);
        await ProcessRunner.RunAsync(Sys("net.exe"), "start w32time", 30_000);
        const string peers = "ntp.aliyun.com,0x9 ntp.ntsc.ac.cn,0x9 cn.pool.ntp.org,0x9";
        await ProcessRunner.RunCheckedAsync(Sys("w32tm.exe"), $"/config /manualpeerlist:\"{peers}\" /syncfromflags:manual /update", "设置授时服务器", 60_000);
        var r = await ProcessRunner.RunAsync(Sys("w32tm.exe"), "/resync /force", 60_000);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "ntp", Title = "授时服务器改为国内（阿里云 / 国家授时中心）", FromLabel = oldPeers, ToLabel = peers,
            Data = new() { ["peers"] = oldPeers, ["flags"] = oldType.Equals("NT5DS", StringComparison.OrdinalIgnoreCase) ? "domhier" : "manual" },
        });
        return (r.ExitCode == 0 ? "已与国内授时服务器同步时间。" : "已改用国内授时服务器，但这次同步没有成功：" + r.Combined.Trim()) +
               $"\n现在：{DateTime.Now:yyyy-MM-dd HH:mm:ss}。可在操作历史改回原来的服务器。";
    }

    // ───────────────────────── 字体缓存重建 ─────────────────────────

    public static async Task<string> RebuildFontCacheAsync()
    {
        await ProcessRunner.RunAsync(Sys("net.exe"), "stop FontCache /y", 60_000);
        var n = 0;
        var dir = Path.Combine(Win, @"ServiceProfiles\LocalService\AppData\Local\FontCache");
        try { foreach (var f in Directory.EnumerateFiles(dir)) { try { File.Delete(f); n++; } catch { } } } catch { }
        try { var f = Path.Combine(Win, @"System32\FNTCACHE.DAT"); if (File.Exists(f)) { File.Delete(f); n++; } } catch { }
        await ProcessRunner.RunAsync(Sys("net.exe"), "start FontCache", 60_000);
        return $"已删除 {n} 个字体缓存文件并重启字体缓存服务。重启电脑后系统会重新生成缓存，新装字体不显示、字变方块的问题一般会消失。";
    }

    // ───────────────────────── 解除下载文件锁定 ─────────────────────────

    public static async Task<string> UnblockFolderAsync(string folder)
    {
        if (!Directory.Exists(folder)) throw new FriendlyException("文件夹不存在：" + folder);
        var script = $$"""
            $f = @(Get-ChildItem -LiteralPath '{{folder.Replace("'", "''")}}' -Recurse -File -ErrorAction SilentlyContinue | Where-Object { Get-Item -LiteralPath $_.FullName -Stream Zone.Identifier -ErrorAction SilentlyContinue })
            $f | Unblock-File -ErrorAction SilentlyContinue
            Write-Output ('N:' + $f.Count)
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 600_000);
        var m = Regex.Match(r.StdOut, @"N:(\d+)");
        return m.Success ? (m.Groups[1].Value == "0" ? "这个文件夹里没有被标记为「来自其他计算机」的文件。" : $"已解除 {m.Groups[1].Value} 个文件的「来自其他计算机」锁定（CHM 空白、宏被阻止等问题会消失）。只对你信任来源的文件这样做。") : "处理失败：" + r.Combined.Trim();
    }

    // ───────────────────────── Microsoft Store 找回 ─────────────────────────

    public static async Task<string> RecoverStoreAsync(Action<string> log)
    {
        var edition = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") ?? "";
        if (edition.Contains("EnterpriseS", StringComparison.OrdinalIgnoreCase) || edition.Contains("IoTEnterpriseS", StringComparison.OrdinalIgnoreCase))
            return $"当前系统是 LTSC 版（{edition}），微软没有为 LTSC 提供应用商店，无法用官方方式找回。本程序不使用第三方商店安装包。";
        log("正在查找系统里的商店安装包…");
        var r = await ProcessRunner.PowerShellAsync("""
            $p = Get-AppxPackage -AllUsers Microsoft.WindowsStore -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($p) {
              try { Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $p.InstallLocation 'AppxManifest.xml') -ErrorAction Stop; Write-Output 'REG:OK' } catch { Write-Output ('REG:ERR ' + $_.Exception.Message) }
            } else { Write-Output 'NOPKG' }
            """, 300_000);
        var o = r.StdOut;
        if (o.Contains("REG:OK")) return "已重新注册微软应用商店（商店图标会重新出现在开始菜单）。";
        log(o.Contains("NOPKG") ? "系统里没有商店安装包，改用官方重装命令 wsreset -i（需要联网，在后台安装）…" : "重新注册失败：" + o.Trim() + "，改用官方重装命令 wsreset -i…");
        var w = await ProcessRunner.RunAsync(Sys("wsreset.exe"), "-i", 120_000);
        return w.ExitCode == 0
            ? "已运行官方命令 wsreset -i：微软会在后台下载并安装应用商店，通常几分钟后开始菜单里出现「Microsoft Store」（会在通知中心提示）。"
            : "官方重装命令执行失败（退出码 " + w.ExitCode + "）。较老的 Win10 不支持 wsreset -i，请先通过 Windows 更新把系统升级到最新。";
    }
}

public static partial class SystemExtras
{
    // ───────────────────────── 主板内置正版 OEM 密钥（OA3） ─────────────────────────

    public sealed record OemKeyInfo(string? Key, string Description, string EditionOfKey, string CurrentEdition, bool Matches);

    /// <summary>
    /// 读取主板固件（ACPI MSDM 表）里预装的正版 Windows 密钥：WMI SoftwareLicensingService.OA3xOriginalProductKey。
    /// 只有出厂预装 Windows 的品牌机 / 笔记本才有。界面只显示末 5 位。
    /// </summary>
    public static OemKeyInfo ReadOemKey()
    {
        var row = Wmi.Query(@"root\cimv2", "SELECT OA3xOriginalProductKey, OA3xOriginalProductKeyDescription FROM SoftwareLicensingService").FirstOrDefault();
        var key = row != null && row.TryGetValue("OA3xOriginalProductKey", out var k) ? (k?.ToString() ?? "").Trim() : "";
        var desc = row != null && row.TryGetValue("OA3xOriginalProductKeyDescription", out var d) ? (d?.ToString() ?? "").Trim() : "";
        var cur = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") ?? "";
        // 描述形如「[4.0] Core OEM:DM」「[4.0] Professional OEM:DM」
        var ed = Regex.Match(desc, @"\]\s*(\S+)").Groups[1].Value;
        var match = ed.Length > 0 && cur.Length > 0 && (ed.Equals(cur, StringComparison.OrdinalIgnoreCase)
            || (ed.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && cur.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && ed.Equals(cur, StringComparison.OrdinalIgnoreCase)));
        return new OemKeyInfo(IsValidKeyFormat(key) ? key : null, desc, ed, cur, match);
    }

    public static string EditionText(string e) => e switch
    {
        "Core" => "家庭版", "CoreSingleLanguage" => "家庭单语言版", "CoreCountrySpecific" => "家庭中文版",
        "Professional" => "专业版", "ProfessionalWorkstation" => "专业工作站版", "ProfessionalEducation" => "专业教育版",
        "Education" => "教育版", "Enterprise" => "企业版", "" => "未知",
        _ => e,
    };
}
