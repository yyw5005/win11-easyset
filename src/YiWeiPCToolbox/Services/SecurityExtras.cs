using System.Text.Json;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public sealed record AvProduct(string Name, bool RealtimeOn, bool IsDefender);

public sealed record DefenderState(bool Available, string Mode, bool? Realtime, string SignatureVersion, DateTime? SignatureUpdated,
    DateTime? QuickScanEnd, DateTime? FullScanEnd, string? Error);

public sealed record ThreatRecord(DateTime? Time, string Name, string Resources, string Action, bool? Success);

public sealed record HijackFinding(string Category, string Title, string Detail, string Severity, Func<Task<string>>? Fix, string? FixLabel);

public sealed record CapabilityUse(string Capability, string App, DateTime? LastStart, DateTime? LastStop, bool InUse);

/// <summary>
/// v1.5 安全防护新增功能的实现：杀毒软件状态、Microsoft Defender 病毒查杀（调用 Windows 自带的 MpCmdRun / Defender PowerShell 命令）、
/// 系统劫持检测（只读扫描，确认后才修复，修复前备份、可在「操作历史」撤销）、摄像头 / 麦克风 / 位置使用记录（只读）。
/// 不带任何病毒库或规则库，不关闭、不绕过任何系统保护。
/// </summary>
public static class SecurityExtras
{
    // ───────────────────────── 杀毒软件 ─────────────────────────

    /// <summary>安全中心（SecurityCenter2）登记的杀毒软件及实时防护状态。读不到返回空列表。</summary>
    public static List<AvProduct> ReadAntivirus()
    {
        try
        {
            return Wmi.Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct").Select(p =>
            {
                var name = Convert.ToString(p.GetValueOrDefault("displayName")) ?? "未知";
                var state = Convert.ToUInt32(p.GetValueOrDefault("productState") ?? 0u);
                // productState 第 2 个字节高 4 位为 1 表示实时防护开启（安全中心公开的状态位约定）
                var on = ((state >> 8) & 0xF0) == 0x10;
                return new AvProduct(name, on, name.Contains("Defender", StringComparison.OrdinalIgnoreCase));
            }).ToList();
        }
        catch { return new(); }
    }

    private static string MpCmdRun
    {
        get
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var p = Path.Combine(pf, "Windows Defender", "MpCmdRun.exe");
            return File.Exists(p) ? p : "";
        }
    }

    private static DateTime? Dt(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString() ?? "";
        // PowerShell 5 的 ConvertTo-Json 把日期写成 \/Date(毫秒)\/
        var m = System.Text.RegularExpressions.Regex.Match(s, @"Date\((-?\d+)");
        if (m.Success && long.TryParse(m.Groups[1].Value, out var ms) && ms > 0) return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
        return DateTime.TryParse(s, out var d) ? d : null;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Null => "", _ => v.ToString() } : "";

    public static async Task<DefenderState> ReadDefenderAsync()
    {
        var r = await ProcessRunner.PowerShellAsync(
            "try { Get-MpComputerStatus -ErrorAction Stop | Select-Object AMRunningMode,RealTimeProtectionEnabled,AntivirusSignatureVersion,AntivirusSignatureLastUpdated,QuickScanEndTime,FullScanEndTime | ConvertTo-Json -Compress } catch { 'ERR:' + $_.Exception.Message }", 30_000);
        var t = r.StdOut.Trim();
        if (t.Length == 0 || t.StartsWith("ERR:"))
            return new DefenderState(false, "", null, "", null, null, null, t.Length > 4 ? t[4..] : "无法读取 Microsoft Defender 状态");
        try
        {
            using var doc = JsonDocument.Parse(t);
            var e = doc.RootElement;
            bool? rt = e.TryGetProperty("RealTimeProtectionEnabled", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False ? b.GetBoolean() : null;
            var mode = Str(e, "AMRunningMode");
            return new DefenderState(true, mode, rt, Str(e, "AntivirusSignatureVersion"), Dt(e, "AntivirusSignatureLastUpdated"),
                Dt(e, "QuickScanEndTime"), Dt(e, "FullScanEndTime"), null);
        }
        catch (Exception ex) { return new DefenderState(false, "", null, "", null, null, null, "解析 Defender 状态失败：" + ex.Message); }
    }

    public static string ModeText(string mode) => mode switch
    {
        "Normal" => "正常（主动防护）",
        "Passive Mode" => "被动模式（已有其他杀毒软件负责实时防护）",
        "EDR Block Mode" => "EDR 阻止模式",
        "SxS Passive Mode" => "并行被动模式",
        "" => "未知",
        _ => mode,
    };

    /// <summary>
    /// 调用 Windows 自带的 MpCmdRun 扫描。scanType：1 = 快速，2 = 全盘，3 = 指定位置。返回扫描期间新发现的威胁。
    /// 扫描由 Defender 服务执行，取消时调用 MpCmdRun -Cancel。
    /// </summary>
    public static async Task<List<ThreatRecord>> ScanAsync(int scanType, string? path, Action<string>? log, CancellationToken ct)
    {
        var exe = MpCmdRun;
        if (exe.Length == 0) throw new FriendlyException("没有找到 Microsoft Defender 命令行工具（MpCmdRun.exe），可能已被第三方杀毒软件替代或系统组件缺失。");
        var start = DateTime.Now.AddSeconds(-5);
        var args = scanType == 3 ? $"-Scan -ScanType 3 -File {ProcessRunner.QuoteArg(path ?? "")}" : $"-Scan -ScanType {scanType}";
        log?.Invoke($"> MpCmdRun.exe {args}");
        using var reg = ct.Register(() => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-Scan -Cancel") { CreateNoWindow = true, UseShellExecute = false }); } catch { } });
        var r = await ProcessRunner.RunAsync(exe, args, scanType == 2 ? 6 * 3600_000 : 3600_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); }, ct);
        // 退出码 2 表示发现威胁；0 表示未发现；其他为出错
        if (r.ExitCode is not (0 or 2)) log?.Invoke($"（退出码 0x{r.ExitCode:X}）{ProcessRunner.Shorten(r.Combined, 200)}");
        var all = await ReadThreatsAsync();
        return all.Where(t => t.Time == null || t.Time >= start).ToList();
    }

    public static async Task<string> UpdateSignaturesAsync(Action<string>? log)
    {
        var exe = MpCmdRun;
        if (exe.Length == 0) throw new FriendlyException("没有找到 Microsoft Defender 命令行工具（MpCmdRun.exe）。");
        log?.Invoke("> MpCmdRun.exe -SignatureUpdate");
        var r = await ProcessRunner.RunAsync(exe, "-SignatureUpdate", 900_000, null, l => { if (l.Trim().Length > 0) log?.Invoke(l.Trim()); });
        if (!r.Ok) throw new FriendlyException($"更新病毒库失败（退出码 0x{r.ExitCode:X}）。请检查网络，或在 Windows 安全中心里手动检查更新。");
        return "病毒库已更新到最新。";
    }

    /// <summary>Defender 记录的威胁（保护历史）。</summary>
    public static async Task<List<ThreatRecord>> ReadThreatsAsync()
    {
        const string ps = """
            try {
              $names = @{}; Get-MpThreat -ErrorAction SilentlyContinue | ForEach-Object { $names[[string]$_.ThreatID] = $_.ThreatName }
              $list = @(Get-MpThreatDetection -ErrorAction Stop | ForEach-Object {
                [pscustomobject]@{ Time = $_.InitialDetectionTime; Name = $names[[string]$_.ThreatID]; Id = [string]$_.ThreatID;
                  Resources = (@($_.Resources) -join '; '); Action = [string]$_.CleaningActionID; Success = $_.ActionSuccess } })
              ConvertTo-Json -InputObject $list -Compress -Depth 3
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(ps, 60_000);
        var t = r.StdOut.Trim();
        if (t.Length == 0 || t.StartsWith("ERR:")) return new();
        try
        {
            using var doc = JsonDocument.Parse(t);
            var list = new List<ThreatRecord>();
            foreach (var e in doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray() : new[] { doc.RootElement }.AsEnumerable())
            {
                var name = Str(e, "Name");
                if (name.Length == 0) name = "威胁编号 " + Str(e, "Id");
                bool? ok = e.TryGetProperty("Success", out var s) && s.ValueKind is JsonValueKind.True or JsonValueKind.False ? s.GetBoolean() : null;
                var action = Str(e, "Action") switch { "1" => "已清除", "2" => "已隔离", "3" => "已删除", "6" => "已允许", "8" => "用户定义", "9" => "无操作", "10" => "已阻止", var x => x.Length == 0 ? "未知" : "处理方式 " + x };
                list.Add(new ThreatRecord(Dt(e, "Time"), name, Str(e, "Resources"), action, ok));
            }
            return list.OrderByDescending(x => x.Time).ToList();
        }
        catch { return new(); }
    }

    // ───────────────────────── 系统劫持检测 ─────────────────────────

    private static readonly string[] Browsers =
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "iexplore.exe", "opera.exe", "brave.exe", "360se.exe", "360chrome.exe", "qqbrowser.exe",
        "sogouexplorer.exe", "2345explorer.exe", "liebao.exe", "maxthon.exe", "vivaldi.exe", "chromium.exe", "theworld.exe",
    };

    private const string IfeoKey = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string WinlogonKey = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string WindowsKey = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows";
    private const string InetKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    /// <summary>只读扫描常见劫持点。每条结果带「修复」动作（如适用），修复前备份并写入操作历史。</summary>
    public static async Task<List<HijackFinding>> ScanHijackAsync(Action<string>? progress)
    {
        var list = new List<HijackFinding>();

        progress?.Invoke("检查浏览器快捷方式…");
        list.AddRange(await ScanShortcutsAsync());

        progress?.Invoke("检查映像劫持（IFEO）…");
        foreach (var sub in RegistryHelper.SubKeyNames(IfeoKey))
        {
            var key = IfeoKey + "\\" + sub;
            var dbg = RegistryHelper.GetString(key, "Debugger");
            if (string.IsNullOrWhiteSpace(dbg)) continue;
            var k = key;
            list.Add(new HijackFinding("映像劫持", $"{sub} 被指定了调试器", $"运行 {sub} 时会改为运行：{dbg}。部分正版工具（如任务管理器替代品）也会这样设置，不认识的请修复。",
                "warn", async () =>
                {
                    await TweakEngine.RecordRegistryChangeAsync($"删除映像劫持：{sub}", dbg, "已删除", new[] { RegTarget.Values(k, "Debugger") },
                        () => { RegistryHelper.DeleteValue(k, "Debugger"); return Task.CompletedTask; });
                    return $"已删除 {sub} 的调试器设置（可在操作历史撤销）。";
                }, "删除该设置"));
        }

        progress?.Invoke("检查登录启动项（Winlogon）…");
        var shell = RegistryHelper.GetString(WinlogonKey, "Shell") ?? "";
        if (shell.Length > 0 && !shell.Trim().Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            list.Add(new HijackFinding("登录启动", "桌面外壳（Shell）不是 explorer.exe", $"当前值：{shell}。登录时会启动这里的程序作为桌面。", "bad",
                async () =>
                {
                    await TweakEngine.RecordRegistryChangeAsync("恢复桌面外壳为 explorer.exe", shell, "explorer.exe", new[] { RegTarget.Values(WinlogonKey, "Shell") },
                        () => { RegistryHelper.SetRaw(WinlogonKey, "Shell", "explorer.exe", RegistryValueKind.String); return Task.CompletedTask; });
                    return "已恢复为 explorer.exe（可在操作历史撤销），重新登录后生效。";
                }, "恢复默认"));
        var userinit = RegistryHelper.GetString(WinlogonKey, "Userinit") ?? "";
        var defUserinit = Path.Combine(ProcessRunner.System32, "userinit.exe") + ",";
        if (userinit.Length > 0 && !userinit.Trim().TrimEnd(',').Equals(defUserinit.TrimEnd(','), StringComparison.OrdinalIgnoreCase))
            list.Add(new HijackFinding("登录启动", "用户初始化程序（Userinit）被追加了其他程序", $"当前值：{userinit}；默认值：{defUserinit}", "bad",
                async () =>
                {
                    await TweakEngine.RecordRegistryChangeAsync("恢复 Userinit 默认值", userinit, defUserinit, new[] { RegTarget.Values(WinlogonKey, "Userinit") },
                        () => { RegistryHelper.SetRaw(WinlogonKey, "Userinit", defUserinit, RegistryValueKind.String); return Task.CompletedTask; });
                    return "已恢复默认值（可在操作历史撤销），重新登录后生效。";
                }, "恢复默认"));

        progress?.Invoke("检查全局注入 DLL（AppInit_DLLs）…");
        var appinit = RegistryHelper.GetString(WindowsKey, "AppInit_DLLs") ?? "";
        if (appinit.Trim().Length > 0 && RegistryHelper.GetDword(WindowsKey, "LoadAppInit_DLLs") == 1)
            list.Add(new HijackFinding("注入", "已启用 AppInit_DLLs 全局注入", $"每个图形程序启动时都会加载：{appinit}", "warn",
                async () =>
                {
                    await TweakEngine.RecordRegistryChangeAsync("停用 AppInit_DLLs", "启用", "停用", new[] { RegTarget.Values(WindowsKey, "LoadAppInit_DLLs") },
                        () => { RegistryHelper.SetRaw(WindowsKey, "LoadAppInit_DLLs", 0, RegistryValueKind.DWord); return Task.CompletedTask; });
                    return "已停用全局注入（可在操作历史撤销），重启后生效。";
                }, "停用"));

        progress?.Invoke("检查代理设置…");
        var proxyOn = RegistryHelper.GetDword(InetKey, "ProxyEnable") == 1;
        var proxy = RegistryHelper.GetString(InetKey, "ProxyServer") ?? "";
        var pac = RegistryHelper.GetString(InetKey, "AutoConfigURL") ?? "";
        if (proxyOn || pac.Length > 0)
            list.Add(new HijackFinding("网络", "系统代理已开启", (proxyOn ? $"代理服务器：{proxy}。" : "") + (pac.Length > 0 ? $"自动配置脚本：{pac}。" : "") +
                                                          "如果是你自己用的加速器 / 公司网络设置，请忽略；不认识的可以关闭。", "info",
                async () =>
                {
                    await TweakEngine.RecordRegistryChangeAsync("关闭系统代理", "开启", "关闭", new[] { RegTarget.Values(InetKey, "ProxyEnable", "AutoConfigURL") },
                        () =>
                        {
                            RegistryHelper.SetRaw(InetKey, "ProxyEnable", 0, RegistryValueKind.DWord);
                            try { RegistryHelper.DeleteValue(InetKey, "AutoConfigURL"); } catch { }
                            return Task.CompletedTask;
                        });
                    SystemActions.BroadcastSettingChange();
                    return "已关闭系统代理（可在操作历史撤销）。";
                }, "关闭代理"));

        progress?.Invoke("检查 hosts 文件…");
        try
        {
            var hosts = Path.Combine(ProcessRunner.System32, "drivers", "etc", "hosts");
            var lines = File.ReadAllLines(hosts).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
            var odd = lines.Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l, @"^(127\.0\.0\.1|::1)\s+localhost\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            if (odd.Count > 0)
                list.Add(new HijackFinding("网络", $"hosts 文件里有 {odd.Count} 条自定义解析", string.Join("；", odd.Take(5)) + (odd.Count > 5 ? " …" : "") +
                                                                                  "。屏蔽广告或开发调试时也会这样写，请到「网络修复与设置」里查看。", "info", null, null));
        }
        catch (Exception e) { list.Add(new HijackFinding("网络", "hosts 文件无法读取", e.Message, "info", null, null)); }
        return list;
    }

    private static async Task<List<HijackFinding>> ScanShortcutsAsync()
    {
        var browsers = string.Join(",", Browsers.Select(b => "'" + b + "'"));
        var ps = $$"""
            $b = @({{browsers}})
            $dirs = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'),
                      [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('CommonPrograms'),
                      (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'))
            $sh = New-Object -ComObject WScript.Shell
            $out = @()
            foreach ($d in $dirs) {
              if (-not $d -or -not (Test-Path -LiteralPath $d)) { continue }
              Get-ChildItem -LiteralPath $d -Filter *.lnk -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
                try {
                  $l = $sh.CreateShortcut($_.FullName)
                  $exe = [IO.Path]::GetFileName([string]$l.TargetPath).ToLower()
                  if ($b -contains $exe -and $l.Arguments -match '(https?://|www\.|\.com|\.cn|\.net)') {
                    $out += [pscustomobject]@{ Path = $_.FullName; Target = [string]$l.TargetPath; Args = [string]$l.Arguments }
                  }
                } catch {}
              }
            }
            ConvertTo-Json -InputObject @($out) -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(ps, 90_000);
        var list = new List<HijackFinding>();
        try
        {
            using var doc = JsonDocument.Parse(r.StdOut.Trim().Length == 0 ? "[]" : r.StdOut.Trim());
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var path = Str(e, "Path");
                var args = Str(e, "Args");
                list.Add(new HijackFinding("快捷方式", $"浏览器快捷方式被追加了网址：{Path.GetFileNameWithoutExtension(path)}",
                    $"{path}\n附加参数：{args}", "bad", () => FixShortcutAsync(path, args), "去掉网址"));
            }
        }
        catch { }
        return list;
    }

    /// <summary>去掉快捷方式里的网址参数：先把原快捷方式复制到备份目录，可在操作历史撤销（复制回去）。</summary>
    private static async Task<string> FixShortcutAsync(string path, string args)
    {
        var backup = Path.Combine(AppInfo.BackupDir, "shortcuts", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(path, backup, true);
        var clean = System.Text.RegularExpressions.Regex.Replace(args, @"\S*(https?://|www\.)\S*|\S+\.(com|cn|net)(/\S*)?", "").Trim();
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var r = await ProcessRunner.PowerShellAsync($"try {{ $sh = New-Object -ComObject WScript.Shell; $l = $sh.CreateShortcut({Q(path)}); $l.Arguments = {Q(clean)}; $l.Save(); 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", 30_000);
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("修改快捷方式失败：" + r.StdOut.Trim());
        HistoryService.Add(new HistoryEntry
        {
            Kind = "filerestore", Title = "去掉快捷方式里的网址：" + Path.GetFileName(path), FromLabel = args, ToLabel = clean.Length == 0 ? "（无参数）" : clean,
            Data = new() { ["src"] = backup, ["dst"] = path },
        });
        return "已去掉网址（原快捷方式已备份，可在操作历史撤销）。";
    }

    static SecurityExtras()
    {
        // 通用「文件还原」撤销：把备份文件复制回原位置
        HistoryService.RegisterUndo("filerestore", e =>
        {
            if (!e.Data.TryGetValue("src", out var src) || !e.Data.TryGetValue("dst", out var dst) || !File.Exists(src))
                throw new FriendlyException("备份文件不存在，无法撤销。");
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst, true);
            return Task.CompletedTask;
        });
    }

    public static void EnsureRegistered() { }

    // ───────────────────────── 摄像头 / 麦克风 / 位置使用记录 ─────────────────────────

    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    public static readonly (string Key, string Name, string Settings)[] Capabilities =
    {
        ("webcam", "摄像头", "ms-settings:privacy-webcam"),
        ("microphone", "麦克风", "ms-settings:privacy-microphone"),
        ("location", "位置", "ms-settings:privacy-location"),
    };

    /// <summary>读取系统记录的每个应用最近一次使用摄像头 / 麦克风 / 位置的时间（只读）。</summary>
    public static List<CapabilityUse> ReadCapabilityUse()
    {
        var list = new List<CapabilityUse>();
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            foreach (var (cap, name, _) in Capabilities)
            {
                using var k = root.OpenSubKey(ConsentStore + "\\" + cap);
                if (k == null) continue;
                foreach (var sub in k.GetSubKeyNames())
                {
                    using var sk = k.OpenSubKey(sub);
                    if (sk == null) continue;
                    if (sub.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var np in sk.GetSubKeyNames())
                        {
                            using var nk = sk.OpenSubKey(np);
                            if (nk != null) Add(list, name, np.Replace('#', '\\'), nk);
                        }
                    }
                    else Add(list, name, FriendlyPackage(sub), sk);
                }
            }
        }
        return list.GroupBy(x => (x.Capability, x.App)).Select(g => g.OrderByDescending(x => x.LastStart).First())
                   .OrderByDescending(x => x.InUse).ThenByDescending(x => x.LastStart).ToList();
    }

    private static void Add(List<CapabilityUse> list, string cap, string app, RegistryKey k)
    {
        static DateTime? Ft(object? o) => o is long l && l > 0 ? DateTime.FromFileTime(l) : null;
        var start = Ft(k.GetValue("LastUsedTimeStart"));
        var stop = Ft(k.GetValue("LastUsedTimeStop"));
        if (start == null) return;
        list.Add(new CapabilityUse(cap, app, start, stop, stop == null || stop < start));
    }

    private static string FriendlyPackage(string family)
    {
        var name = family.Split('_')[0];
        return name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ? name[10..] + "（微软应用）" : name;
    }
}
