using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>一个正在运行的进程（v1.7.0 系统管理器）。</summary>
public sealed record ProcRow(int Pid, string Name, string Path, long WorkingSet, double Cpu, string Desc, int Session)
{
    public string MemText => SystemInfoService.FormatBytes(WorkingSet);
    public string CpuText => Cpu < 0 ? "—" : $"{Cpu:0.0}%";
}

/// <summary>一个 Windows 服务。</summary>
public sealed record SvcRow(string Name, string Display, string Status, StartMode Mode, string ImagePath, string Desc, bool ThirdParty, bool CanStop);

/// <summary>一个计划任务。</summary>
public sealed record TaskRow(string Path, string Name, string Folder, int State, string Author, string Exec, string Desc)
{
    public bool Enabled => State != 1;
    public string StateText => State switch { 1 => "已禁用", 2 => "排队中", 3 => "就绪", 4 => "正在运行", _ => "未知" };
    public bool IsMicrosoft => Folder.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);
}

/// <summary>一个环境变量。</summary>
public sealed record EnvRow(string Name, string Value, bool Machine, bool Expand);

/// <summary>
/// v1.7.0 系统管理器：进程、服务、计划任务、环境变量（参考常见「超级管理器」类工具的功能清单，自行实现）。
/// 所有改动系统配置的操作都写进操作历史：服务启动类型 / 计划任务启用状态 / 环境变量可撤销；
/// 服务启动停止可反向撤销；结束进程无法撤销，只记录。读不到的数据显示「无法读取」。
/// </summary>
public static class SystemManagerService
{
    private const string UserEnv = @"HKCU\Environment";
    private const string MachineEnv = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <summary>结束后会蓝屏、注销或系统失去响应的进程，一律不允许结束。</summary>
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "lsaiso", "dwm", "fontdrvhost", "svchost", "MsMpEng", "NisSrv", "SecurityHealthService", "sihost", "LsaIso",
    };

    /// <summary>
    /// 安全防护与系统核心服务：不提供停止、禁用、改为手动（只允许改回自动）。本程序不绕过系统保护。
    /// </summary>
    private static readonly HashSet<string> GuardedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "WdNisDrv", "WdFilter", "Sense", "MDCoreSvc", "SecurityHealthService", "wscsvc", "mpssvc", "BFE",
        "EventLog", "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "Winmgmt", "SamSs", "CryptSvc", "Schedule", "ProfSvc", "Power",
        "PlugPlay", "BrokerInfrastructure", "CoreMessagingRegistrar", "SystemEventsBroker", "gpsvc", "Dhcp", "Dnscache", "nsi", "AudioEndpointBuilder",
    };

    public static bool IsGuarded(string serviceName) => GuardedServices.Contains(serviceName);

    /// <summary>Microsoft Defender 等系统安全组件的程序不在 Windows 目录里，但不是第三方。</summary>
    public static bool IsMicrosoftSecurityPath(string exe) =>
        exe.Contains(@"\Windows Defender", StringComparison.OrdinalIgnoreCase)
        || exe.Contains(@"\Microsoft\Windows Defender", StringComparison.OrdinalIgnoreCase)
        || exe.Contains(@"\Windows Defender Advanced Threat Protection", StringComparison.OrdinalIgnoreCase);

    static SystemManagerService()
    {
        HistoryService.RegisterUndo("svcstate", async e =>
        {
            var name = e.Data["name"];
            var wasRunning = e.Data["prevRunning"] == "1";
            await SetServiceRunningCoreAsync(name, wasRunning);
        });
    }

    public static void EnsureRegistered() { }

    // ───────────────────────────── 进程 ─────────────────────────────

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>不需要打开模块列表就能读到完整路径（受保护进程也行），读不到返回空。</summary>
    public static string ImagePath(int pid)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : "";
        }
        finally { CloseHandle(h); }
    }

    private static readonly Dictionary<string, string> DescCache = new(StringComparer.OrdinalIgnoreCase);

    private static string DescOf(string path)
    {
        if (path.Length == 0) return "";
        lock (DescCache)
            if (DescCache.TryGetValue(path, out var d)) return d;
        string desc;
        try { desc = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? ""; }
        catch { desc = ""; }
        lock (DescCache) DescCache[path] = desc;
        return desc;
    }

    /// <summary>读取进程列表；CPU 占用为 1 秒内的真实采样（与任务管理器同口径：占全部逻辑处理器的百分比）。</summary>
    public static Task<List<ProcRow>> LoadProcessesAsync(CancellationToken ct = default) => Task.Run(async () =>
    {
        static Dictionary<int, TimeSpan> Snap()
        {
            var d = new Dictionary<int, TimeSpan>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try { d[p.Id] = p.TotalProcessorTime; } catch { /* 受保护进程读不到 */ }
                }
            }
            return d;
        }
        var t0 = Stopwatch.StartNew();
        var a = Snap();
        await Task.Delay(1000, ct);
        var b = Snap();
        var sec = t0.Elapsed.TotalSeconds;
        var list = new List<ProcRow>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    double cpu = -1;
                    if (a.TryGetValue(p.Id, out var x) && b.TryGetValue(p.Id, out var y) && sec > 0)
                        cpu = Math.Clamp((y - x).TotalSeconds / sec / Environment.ProcessorCount * 100, 0, 100);
                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { }
                    var path = p.Id is 0 or 4 ? "" : ImagePath(p.Id);
                    int session = -1;
                    try { session = p.SessionId; } catch { }
                    list.Add(new ProcRow(p.Id, p.ProcessName, path, ws, cpu, DescOf(path), session));
                }
                catch { /* 进程已退出 */ }
            }
        }
        return list;
    }, ct);

    public static bool IsCritical(ProcRow p) => p.Pid is 0 or 4 || p.Pid == Environment.ProcessId || Critical.Contains(p.Name);

    public static async Task KillAsync(ProcRow p, bool tree)
    {
        if (IsCritical(p)) throw new FriendlyException($"「{p.Name}」是系统关键进程（或本程序），结束它会导致蓝屏、注销或系统无响应，已阻止。");
        await Task.Run(() =>
        {
            try
            {
                using var proc = Process.GetProcessById(p.Pid);
                if (!proc.ProcessName.Equals(p.Name, StringComparison.OrdinalIgnoreCase))
                    throw new FriendlyException("该进程已退出，PID 已被别的程序使用，请刷新后再试。");
                proc.Kill(tree);
                proc.WaitForExit(5000);
            }
            catch (ArgumentException) { throw new FriendlyException("该进程已经退出。"); }
            catch (System.ComponentModel.Win32Exception e) { throw new FriendlyException("结束失败：" + e.Message + "（可能是受保护的进程）"); }
        });
        HistoryService.Add(new HistoryEntry
        {
            Kind = "oneway", Title = $"结束进程「{p.Name}」（PID {p.Pid}{(tree ? "，含子进程" : "")}）", FromLabel = "运行中", ToLabel = "已结束",
        });
        Logger.Info($"已结束进程 {p.Name}（PID {p.Pid}）");
    }

    public static void OpenFolder(string path)
    {
        if (path.Length == 0 || !File.Exists(path)) throw new FriendlyException("无法读取该进程的程序位置（权限不足或文件已不存在）。");
        Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    // ───────────────────────────── 服务 ─────────────────────────────

    public static Task<List<SvcRow>> LoadServicesAsync() => Task.Run(() =>
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var list = new List<SvcRow>();
        foreach (var sc in ServiceController.GetServices())
        {
            using (sc)
            {
                try
                {
                    var key = $@"HKLM\SYSTEM\CurrentControlSet\Services\{sc.ServiceName}";
                    var image = RegistryHelper.GetString(key, "ImagePath") ?? "";
                    var exe = StartupService.ExtractExe(image) ?? "";
                    var third = exe.Length > 0 && !exe.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)
                                && !exe.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)
                                && !exe.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase)
                                && !IsMicrosoftSecurityPath(exe) && !IsGuarded(sc.ServiceName);
                    // v1.8.0：系统服务的描述多数是「@xxx.dll,-123」，解析成当前语言的文字；解析不了才留空
                    var desc = IndirectString.Resolve(RegistryHelper.GetString(key, "Description"));
                    string status;
                    bool canStop;
                    try
                    {
                        status = sc.Status switch
                        {
                            ServiceControllerStatus.Running => "正在运行",
                            ServiceControllerStatus.Stopped => "已停止",
                            ServiceControllerStatus.StartPending => "正在启动",
                            ServiceControllerStatus.StopPending => "正在停止",
                            ServiceControllerStatus.Paused => "已暂停",
                            _ => "未知",
                        };
                        canStop = sc.CanStop;
                    }
                    catch { status = "无法读取"; canStop = false; }
                    string display;
                    try { display = IndirectString.Resolve(sc.DisplayName, sc.ServiceName); } catch { display = sc.ServiceName; }
                    list.Add(new SvcRow(sc.ServiceName, display, status, ServiceOptimizer.ReadMode(sc.ServiceName), image, desc, third, canStop));
                }
                catch { /* 单个服务读不到就跳过 */ }
            }
        }
        return list.OrderBy(s => s.Display, StringComparer.CurrentCulture).ToList();
    });

    /// <summary>启动或停止服务，记入操作历史（撤销 = 反向操作）。</summary>
    public static async Task SetServiceRunningAsync(SvcRow s, bool run)
    {
        bool wasRunning;
        using (var sc = new ServiceController(s.Name))
        {
            try { wasRunning = sc.Status == ServiceControllerStatus.Running; }
            catch (Exception e) { throw new FriendlyException("无法读取服务状态：" + e.Message); }
        }
        if (wasRunning == run) return;
        if (!run && IsGuarded(s.Name)) throw new FriendlyException($"「{s.Display}」是安全防护或系统核心服务，本程序不提供停止。");
        await SetServiceRunningCoreAsync(s.Name, run);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "svcstate", Title = $"服务「{s.Display}」", FromLabel = wasRunning ? "正在运行" : "已停止", ToLabel = run ? "正在运行" : "已停止",
            Data = { ["name"] = s.Name, ["prevRunning"] = wasRunning ? "1" : "0" },
        });
        Logger.Success($"服务 {s.Name}：{(run ? "已启动" : "已停止")}");
    }

    private static async Task SetServiceRunningCoreAsync(string name, bool run)
    {
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "sc.exe"), $"{(run ? "start" : "stop")} {ProcessRunner.QuoteArg(name)}", 30_000);
        // 1056 = 已在运行，1062 = 未启动
        if (!r.Ok && r.ExitCode is not (1056 or 1062))
        {
            var msg = r.ExitCode switch
            {
                5 => "拒绝访问：该服务受系统保护。",
                1058 => "服务已被禁用，请先把启动类型改为手动或自动。",
                1051 => "还有其它正在运行的服务依赖它，不能停止。",
                _ => ProcessRunner.Shorten(r.Combined),
            };
            throw new FriendlyException($"{(run ? "启动" : "停止")}服务 {name} 失败：{msg}");
        }
        await Task.Run(() =>
        {
            try
            {
                using var sc = new ServiceController(name);
                sc.WaitForStatus(run ? ServiceControllerStatus.Running : ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            }
            catch { /* 超时也不算失败，刷新后看真实状态 */ }
        });
    }

    /// <summary>修改启动类型，记入操作历史（撤销恢复原类型）。</summary>
    public static async Task SetStartModeAsync(SvcRow s, StartMode mode)
    {
        var prev = ServiceOptimizer.ReadMode(s.Name);
        if (prev == mode) return;
        if (IsGuarded(s.Name) && mode is StartMode.Manual or StartMode.Disabled)
            throw new FriendlyException($"「{s.Display}」是安全防护或系统核心服务，本程序不提供改为手动或禁用。");
        await ServiceOptimizer.SetModeRawAsync(s.Name, mode);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "service", Title = $"服务「{s.Display}」", FromLabel = ServiceOptimizer.ModeText(prev), ToLabel = ServiceOptimizer.ModeText(mode),
            Data = { ["name"] = s.Name, ["prev"] = prev.ToString() },
        });
        Logger.Success($"服务 {s.Name}：{ServiceOptimizer.ModeText(prev)} → {ServiceOptimizer.ModeText(mode)}");
    }

    // ───────────────────────────── 计划任务 ─────────────────────────────

    private sealed class TaskDto
    {
        public string? N { get; set; }
        public string? P { get; set; }
        public int S { get; set; }
        public string? A { get; set; }
        public string? E { get; set; }
        public string? D { get; set; }
    }

    public static async Task<List<TaskRow>> LoadTasksAsync()
    {
        const string script = """
            $t = Get-ScheduledTask | ForEach-Object { [pscustomobject]@{ N=$_.TaskName; P=$_.TaskPath; S=[int]$_.State; A=[string]$_.Author; D=[string]$_.Description;
                E=(($_.Actions | ForEach-Object { if ($_.Execute) { ($_.Execute + ' ' + $_.Arguments).Trim() } elseif ($_.ClassId) { 'COM ' + $_.ClassId } }) -join '; ') } }
            if ($t) { @($t) | ConvertTo-Json -Compress } else { '[]' }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 90_000);
        var json = r.StdOut.Trim();
        if (json.StartsWith("{")) json = "[" + json + "]";
        if (!json.StartsWith("[")) throw new FriendlyException("读取计划任务失败：" + ProcessRunner.Shorten(r.Combined));
        var rows = JsonSerializer.Deserialize<List<TaskDto>>(json) ?? new();
        // 描述 / 作者里的间接字符串要从系统 DLL 读取，放到后台线程，避免界面卡顿
        return await Task.Run(() => rows.Select(t => new TaskRow((t.P ?? "\\") + t.N, t.N ?? "", t.P ?? "\\", t.S, IndirectString.Resolve(t.A), (t.E ?? "").Trim(), IndirectString.Resolve(t.D)))
            .OrderBy(t => t.IsMicrosoft).ThenBy(t => t.Path, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    /// <summary>启用 / 禁用计划任务（与启动项共用「task」撤销记录）。</summary>
    public static async Task SetTaskEnabledAsync(TaskRow t, bool enable)
    {
        if (t.Enabled == enable) return;
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "schtasks.exe"), $"/Change /TN {ProcessRunner.QuoteArg(t.Path)} {(enable ? "/ENABLE" : "/DISABLE")}");
        if (!r.Ok) throw new FriendlyException($"修改计划任务失败：{ProcessRunner.Shorten(r.Combined)}");
        HistoryService.Add(new HistoryEntry
        {
            Kind = "task", Title = $"计划任务「{t.Name}」", FromLabel = t.Enabled ? "启用" : "禁用", ToLabel = enable ? "启用" : "禁用",
            Data = { ["path"] = t.Path, ["prevEnabled"] = t.Enabled ? "1" : "0" },
        });
        Logger.Success($"计划任务 {t.Path}：{(enable ? "启用" : "禁用")}");
    }

    public static async Task RunTaskAsync(TaskRow t)
    {
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "schtasks.exe"), $"/Run /TN {ProcessRunner.QuoteArg(t.Path)}", 30_000);
        if (!r.Ok) throw new FriendlyException($"运行计划任务失败：{ProcessRunner.Shorten(r.Combined)}");
        Logger.Info($"已手动运行计划任务 {t.Path}");
    }

    // ───────────────────────────── 环境变量 ─────────────────────────────

    public static List<EnvRow> LoadEnv()
    {
        var list = new List<EnvRow>();
        foreach (var (key, machine) in new[] { (UserEnv, false), (MachineEnv, true) })
        {
            foreach (var n in RegistryHelper.ValueNames(key).Where(n => n.Length > 0))
            {
                var (exists, kind, data) = RegistryHelper.GetValueEx(key, n);
                if (!exists) continue;
                list.Add(new EnvRow(n, Convert.ToString(data) ?? "", machine, kind == Microsoft.Win32.RegistryValueKind.ExpandString));
            }
        }
        return list.OrderBy(e => e.Machine).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string KeyOf(bool machine) => machine ? MachineEnv : UserEnv;

    private static readonly HashSet<string> ProtectedVars = new(StringComparer.OrdinalIgnoreCase)
    {
        "ComSpec", "OS", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS", "windir", "DriverData", "PSModulePath", "PATHEXT",
    };

    /// <summary>新建或修改环境变量；先快照 + 导出 .reg，记入操作历史可撤销；改完通知其它程序。</summary>
    public static async Task SetEnvAsync(string name, string value, bool machine)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Contains('=')) throw new FriendlyException("变量名不能为空，也不能包含「=」。");
        if (value.Length > 32767) throw new FriendlyException("变量值太长（超过 32767 个字符）。");
        var key = KeyOf(machine);
        var (exists, kind, data) = RegistryHelper.GetValueEx(key, name);
        var expand = value.Contains('%') || kind == Microsoft.Win32.RegistryValueKind.ExpandString;
        var scope = machine ? "系统" : "用户";
        await TweakEngine.RecordRegistryChangeAsync($"{scope}环境变量「{name}」", exists ? Shorten(Convert.ToString(data) ?? "") : "（不存在）", Shorten(value),
            new[] { RegTarget.Values(key, name) },
            () => Task.Run(() => RegistryHelper.SetValue(key, name, value, expand ? RegKind.ExpandString : RegKind.String)));
        Broadcast();
    }

    public static async Task DeleteEnvAsync(EnvRow e)
    {
        if (e.Machine && ProtectedVars.Contains(e.Name)) throw new FriendlyException($"「{e.Name}」是系统必需的变量，删除后很多程序会出错，已阻止。");
        if (e.Name.Equals("Path", StringComparison.OrdinalIgnoreCase)) throw new FriendlyException("不能整个删除 Path，请用「编辑」删掉其中不需要的目录。");
        var key = KeyOf(e.Machine);
        await TweakEngine.RecordRegistryChangeAsync($"{(e.Machine ? "系统" : "用户")}环境变量「{e.Name}」", Shorten(e.Value), "（已删除）",
            new[] { RegTarget.Values(key, e.Name) },
            () => Task.Run(() => RegistryHelper.DeleteValue(key, e.Name)));
        Broadcast();
    }

    /// <summary>Path 里每一项：是否存在、是否重复（展开环境变量后比较）。</summary>
    public static List<(string Entry, bool Exists, bool Duplicate)> InspectPath(string value)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, bool, bool)>();
        foreach (var raw in value.Split(';'))
        {
            var entry = raw.Trim();
            if (entry.Length == 0) continue;
            var expanded = Environment.ExpandEnvironmentVariables(entry).TrimEnd('\\');
            bool exists;
            try { exists = Directory.Exists(expanded); } catch { exists = false; }
            list.Add((entry, exists, !seen.Add(expanded)));
        }
        return list;
    }

    private static string Shorten(string s) => s.Length > 80 ? s[..80] + "…" : s;

    private static void Broadcast()
    {
        try { SystemActions.BroadcastSettingChange(); } catch { }
    }
}
