using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public enum StartupKind { Run, RunOnce, Folder, Task, Service }

public sealed partial class StartupItem : ObservableObject
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required StartupKind Kind { get; init; }
    /// <summary>注册表键 / 文件夹路径 / 计划任务完整路径。</summary>
    public required string Location { get; init; }
    public string SourceText { get; init; } = "";
    public string Publisher { get; init; } = "";
    /// <summary>StartupApproved 所在的键（Run 与 Folder 类型）。</summary>
    public string? ApprovedKey { get; init; }
    public bool IsMachine { get; init; }

    /// <summary>计划任务的触发方式：logon / boot（v1.7.0）。</summary>
    public string Trigger { get; init; } = "logon";
    /// <summary>服务的注册表名（Kind = Service）。</summary>
    public string ServiceName { get; init; } = "";
    /// <summary>服务原本是「自动（延迟启动）」。</summary>
    public bool ServiceDelayed { get; init; }
    /// <summary>本程序「延迟启动」功能创建的计划任务。</summary>
    public bool IsOurDelayTask => Kind == StartupKind.Task && Location.StartsWith(StartupService.DelayTaskFolder, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _isBusy;
    /// <summary>v1.7.0：数字签名检查结果（空 = 还没查完）。</summary>
    [ObservableProperty] private string _signText = "";
    [ObservableProperty] private YiWeiPCToolbox.Controls.PillTone _signTone = YiWeiPCToolbox.Controls.PillTone.Neutral;

    public string KindText => Kind switch
    {
        StartupKind.Run => "注册表 Run",
        StartupKind.RunOnce => "注册表 RunOnce",
        StartupKind.Folder => "启动文件夹",
        StartupKind.Service => ServiceDelayed ? "第三方服务（延迟自动）" : "第三方服务（自动）",
        _ when IsOurDelayTask => "延迟启动（本程序创建）",
        _ => Trigger == "boot" ? "计划任务（开机时）" : "计划任务（登录时）",
    };

    /// <summary>可以改成「开机后延迟 N 秒再启动」：注册表 Run、启动文件夹、第三方自动服务。</summary>
    public bool CanDelay => Kind is StartupKind.Run or StartupKind.Folder || (Kind == StartupKind.Service && !ServiceDelayed);

    public string Glyph => Kind switch
    {
        StartupKind.Folder => YiWeiPCToolbox.Glyphs.Folder,
        StartupKind.Task => YiWeiPCToolbox.Glyphs.Clock,
        StartupKind.Service => YiWeiPCToolbox.Glyphs.Settings,
        _ => YiWeiPCToolbox.Glyphs.Settings,
    };

    public string Scope => IsMachine ? "所有用户" : "当前用户";

    /// <summary>v1.11.0「系统已锁定」记录用的键（同一启动项每次读取都相同）。</summary>
    public string LockKey => "startup:" + Kind + ":" + Location + ":" + Name;
    /// <summary>v1.11.0：系统拒绝修改时显示「系统已锁定」（空 = 没有被锁定）。</summary>
    [ObservableProperty] private string _lockText = "";

    private IconSource? _iconSrc;
    /// <summary>真实图标：启动命令里的程序（启动文件夹里的快捷方式由系统解析图标）。</summary>
    public IconSource IconSrc => _iconSrc ??= new IconSource(ExeHint: Kind == StartupKind.Folder ? null : Command, DisplayIcon: Kind == StartupKind.Folder ? "\"" + Command + "\"" : null, Name: Name);
}

/// <summary>
/// 启动项管理。禁用方式与任务管理器一致：Run / 启动文件夹使用 StartupApproved 标记（不删除原始项，随时可恢复）；
/// RunOnce 移动到本程序的暂存键；计划任务使用 schtasks /Change /DISABLE。
/// </summary>
public static class StartupService
{
    private const string ApprovedCU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private const string ApprovedLM = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private const string ParkKey = @"HKCU\Software\YiWeiPCToolbox\DisabledRunOnce";

    private static readonly (string Path, bool Machine, string ApprovedKey, string Label)[] RunKeys =
    {
        (@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", false, ApprovedCU + @"\Run", "HKCU\\Run"),
        (@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true, ApprovedLM + @"\Run", "HKLM\\Run"),
        (@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", true, ApprovedLM + @"\Run32", "HKLM\\Run (32 位)"),
    };

    private static readonly (string Path, bool Machine)[] RunOnceKeys =
    {
        (@"HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce", false),
        (@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", true),
    };

    static StartupService()
    {
        HistoryService.RegisterUndo("task", async e =>
        {
            var path = e.Data["path"];
            var wasEnabled = e.Data["prevEnabled"] == "1";
            await SetTaskEnabledAsync(path, wasEnabled);
        });
        RegisterDelayUndo();
    }

    public static void EnsureRegistered() { /* 触发静态构造，注册撤销处理器 */ }

    private static void RegisterDelayUndo()
    {
        HistoryService.RegisterUndo("delaystart", async e =>
        {
            var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "schtasks.exe"), $"/Delete /TN {ProcessRunner.QuoteArg(e.Data["task"])} /F", 30_000);
            if (!r.Ok && !ProcessRunner.Shorten(r.Combined).Contains("0x80070002")) Logger.Warn("删除延迟启动任务：" + ProcessRunner.Shorten(r.Combined));
            await Task.Run(() =>
            {
                var key = e.Data["approved"];
                var name = e.Data["value"];
                var prev = e.Data.GetValueOrDefault("prev", "");
                if (prev.Length == 0) RegistryHelper.DeleteValue(key, name);
                else RegistryHelper.SetValue(key, name, Convert.FromBase64String(prev), RegKind.Binary);
            });
        });
    }

    /// <summary>
    /// v1.7.0 延迟启动：把开机自启的程序改成「登录后等 N 秒再启动」，让开机时先把桌面让出来。
    /// 做法（与常见启动管理工具相同思路，自行实现）：在任务计划程序 \YiWeiPCToolbox\DelayedStart\ 下建一个
    /// 「登录时 + 延迟」的任务运行同一条命令，再用 StartupApproved 把原启动项标记为禁用（原项不删除）。
    /// 一条操作历史，撤销 = 删除任务并恢复原启动项。第三方服务则直接改为「自动（延迟启动）」。
    /// </summary>
    public static async Task DelayAsync(StartupItem item, int seconds)
    {
        if (item.Kind == StartupKind.Service)
        {
            var prev = ServiceOptimizer.ReadMode(item.ServiceName);
            await ServiceOptimizer.SetModeRawAsync(item.ServiceName, StartMode.DelayedAuto);
            HistoryService.Add(new HistoryEntry
            {
                Kind = "service", Title = $"服务「{item.Name}」（启动项）", FromLabel = ServiceOptimizer.ModeText(prev), ToLabel = ServiceOptimizer.ModeText(StartMode.DelayedAuto),
                Data = { ["name"] = item.ServiceName, ["prev"] = prev.ToString() },
            });
            return;
        }
        if (item.Kind is not (StartupKind.Run or StartupKind.Folder) || item.ApprovedKey == null)
            throw new FriendlyException("这类启动项不支持延迟启动。");
        seconds = Math.Clamp(seconds, 5, 900);

        string exe = "", args = "", lnk = "";
        if (item.Kind == StartupKind.Folder) lnk = item.Command.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? item.Command : "";
        if (lnk.Length == 0)
        {
            (exe, args) = SplitCommand(item.Kind == StartupKind.Folder ? "\"" + item.Command + "\"" : item.Command);
            if (exe.Length == 0 || !File.Exists(exe)) throw new FriendlyException("找不到该启动项的程序文件，无法改为延迟启动。");
        }
        var safe = string.Concat(item.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '\\' or '/' ? '_' : c)).Trim();
        if (safe.Length == 0) safe = "item";
        var taskPath = DelayTaskFolder + safe;

        var cfg = Path.Combine(Path.GetTempPath(), $"yiwei-delay-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(cfg, JsonSerializer.Serialize(new
        {
            Lnk = lnk, Exe = exe, Args = args, Dir = exe.Length > 0 ? Path.GetDirectoryName(exe) ?? "" : "",
            Name = safe, Delay = seconds, Machine = item.IsMachine,
            Desc = $"一维PC工具箱「延迟启动」：开机登录 {seconds} 秒后启动「{item.Name}」。可在一维PC工具箱的操作历史里撤销。",
        }), new System.Text.UTF8Encoding(false));
        try
        {
            var script = $$"""
                $c = Get-Content -LiteralPath '{{cfg.Replace("'", "''")}}' -Raw -Encoding UTF8 | ConvertFrom-Json
                $exe = $c.Exe; $arg = $c.Args; $dir = $c.Dir
                if ($c.Lnk) { $l = (New-Object -ComObject WScript.Shell).CreateShortcut($c.Lnk); $exe = $l.TargetPath; $arg = $l.Arguments; $dir = $l.WorkingDirectory }
                if (-not $exe) { throw 'NOEXE' }
                $aa = @{ Execute = $exe }; if ($arg) { $aa.Argument = $arg }; if ($dir) { $aa.WorkingDirectory = $dir }
                $a = New-ScheduledTaskAction @aa
                if ($c.Machine) { $t = New-ScheduledTaskTrigger -AtLogOn; $p = New-ScheduledTaskPrincipal -GroupId 'S-1-5-32-545' -RunLevel Limited }
                else { $u = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name; $t = New-ScheduledTaskTrigger -AtLogOn -User $u; $p = New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Limited }
                $t.Delay = 'PT' + $c.Delay + 'S'
                $s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
                Register-ScheduledTask -TaskPath '{{DelayTaskFolder}}' -TaskName $c.Name -Action $a -Trigger $t -Principal $p -Settings $s -Description $c.Desc -Force -ErrorAction Stop | Out-Null
                'OK'
                """;
            var r = await ProcessRunner.PowerShellAsync(script, 60_000);
            if (!r.StdOut.Contains("OK"))
                throw new FriendlyException(r.Combined.Contains("NOEXE") ? "无法解析快捷方式指向的程序。" : "创建延迟启动任务失败：" + ProcessRunner.Shorten(r.Combined));
        }
        finally
        {
            try { File.Delete(cfg); } catch { }
        }

        // 原启动项标记为禁用（与任务管理器相同的方式，不删除）
        var valueName = item.Kind == StartupKind.Folder ? Path.GetFileName(item.Command) : item.Name;
        var old = RegistryHelper.GetValue(item.ApprovedKey, valueName) as byte[];
        var data = new byte[12];
        data[0] = 3;
        BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
        RegistryHelper.SetValue(item.ApprovedKey, valueName, data, RegKind.Binary);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "delaystart", Title = $"启动项「{item.Name}」", FromLabel = "开机立即启动", ToLabel = $"登录后延迟 {seconds} 秒启动",
            Data = { ["task"] = taskPath, ["approved"] = item.ApprovedKey, ["value"] = valueName, ["prev"] = old is { Length: > 0 } ? Convert.ToBase64String(old) : "" },
        });
        Logger.Success($"启动项「{item.Name}」改为登录后延迟 {seconds} 秒启动（任务 {taskPath}）");
        item.Enabled = false;
    }

    /// <summary>取消本程序创建的延迟启动：优先按操作历史撤销（同时恢复原启动项）。</summary>
    public static async Task<bool> CancelDelayAsync(StartupItem item)
    {
        var entry = HistoryService.Entries.FirstOrDefault(e => e.Kind == "delaystart" && !e.Undone && e.Data.GetValueOrDefault("task") is { } t && t.Equals(item.Location, StringComparison.OrdinalIgnoreCase));
        if (entry != null) { await HistoryService.UndoAsync(entry); return true; }
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "schtasks.exe"), $"/Delete /TN {ProcessRunner.QuoteArg(item.Location)} /F", 30_000);
        if (!r.Ok) throw new FriendlyException("删除延迟启动任务失败：" + ProcessRunner.Shorten(r.Combined));
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"删除延迟启动任务「{item.Name}」", FromLabel = "存在", ToLabel = "已删除" });
        return false;
    }

    /// <summary>把命令行拆成「程序 + 参数」。</summary>
    public static (string Exe, string Args) SplitCommand(string command)
    {
        var c = Environment.ExpandEnvironmentVariables((command ?? "").Trim());
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? (c[1..end], c[(end + 1)..].Trim()) : (c.Trim('"'), "");
        }
        var idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) return (c[..(idx + 4)], c[(idx + 4)..].Trim());
        var sp = c.IndexOf(' ');
        return sp > 0 ? (c[..sp], c[(sp + 1)..].Trim()) : (c, "");
    }

    /// <summary>v1.7.0「延迟启动」创建的计划任务都放在这个文件夹里。</summary>
    public const string DelayTaskFolder = @"\YiWeiPCToolbox\DelayedStart\";

    public static async Task<List<StartupItem>> LoadAsync(bool includeMicrosoftTasks, bool includeServices = true)
    {
        var list = await Task.Run(LoadRegistryAndFolders);
        list.AddRange(await LoadTasksAsync(includeMicrosoftTasks));
        if (includeServices) list.AddRange(await Task.Run(LoadServices));
        return list;
    }

    /// <summary>
    /// v1.7.0：第三方的自动启动服务（开机就运行的非 Windows 自带服务）。只列出程序文件不在 Windows 目录里的
    /// Win32 服务；驱动、svchost 承载的系统服务不列。
    /// </summary>
    private static List<StartupItem> LoadServices()
    {
        var list = new List<StartupItem>();
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        const string root = @"HKLM\SYSTEM\CurrentControlSet\Services";
        foreach (var name in RegistryHelper.SubKeyNames(root))
        {
            try
            {
                var key = root + "\\" + name;
                var type = RegistryHelper.GetDword(key, "Type") ?? 0;
                if ((type & 0x30) == 0) continue; // 只要 Win32 服务（0x10 独立进程 / 0x20 共享进程）
                var start = RegistryHelper.GetDword(key, "Start");
                if (start is not (2 or 3 or 4)) continue;
                var image = RegistryHelper.GetString(key, "ImagePath") ?? "";
                if (image.Length == 0) continue;
                var exe = ExtractExe(image) ?? "";
                if (exe.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) || exe.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase)) continue;
                if (exe.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (SystemManagerService.IsMicrosoftSecurityPath(exe) || SystemManagerService.IsGuarded(name)) continue; // Defender 等安全组件不列
                // 只列「自动」的，以及被本程序改成手动的（有记录才能看见并恢复）
                var parked = RegistryHelper.GetString(ParkServiceKey, name);
                if (start != 2 && parked == null) continue;
                var display = IndirectString.Resolve(RegistryHelper.GetString(key, "DisplayName"), name);
                list.Add(new StartupItem
                {
                    Name = display, Command = image, Kind = StartupKind.Service, Location = key,
                    SourceText = "服务 " + name, ServiceName = name, IsMachine = true,
                    ServiceDelayed = start == 2 && RegistryHelper.GetDword(key, "DelayedAutostart") == 1,
                    Publisher = PublisherOf(image), Enabled = start == 2,
                });
            }
            catch { /* 单个服务读不到就跳过 */ }
        }
        return list;
    }

    /// <summary>被本程序从「自动」改成「手动」的第三方服务，记下原来的启动类型，方便在启动项页面里看到并恢复。</summary>
    private const string ParkServiceKey = @"HKCU\Software\YiWeiPCToolbox\DisabledStartupServices";

    private static List<StartupItem> LoadRegistryAndFolders()
    {
        var list = new List<StartupItem>();
        foreach (var (path, machine, approved, label) in RunKeys)
        {
            foreach (var name in RegistryHelper.ValueNames(path))
            {
                if (string.IsNullOrEmpty(name)) continue;
                var cmd = RegistryHelper.GetString(path, name) ?? "";
                list.Add(new StartupItem
                {
                    Name = name, Command = cmd, Kind = StartupKind.Run, Location = path, SourceText = label,
                    ApprovedKey = approved, IsMachine = machine, Publisher = PublisherOf(cmd),
                    Enabled = IsApproved(approved, name),
                });
            }
        }

        foreach (var (path, machine) in RunOnceKeys)
        {
            foreach (var name in RegistryHelper.ValueNames(path).Where(n => n.Length > 0))
            {
                var cmd = RegistryHelper.GetString(path, name) ?? "";
                list.Add(new StartupItem
                {
                    Name = name, Command = cmd, Kind = StartupKind.RunOnce, Location = path,
                    SourceText = machine ? "HKLM\\RunOnce" : "HKCU\\RunOnce", IsMachine = machine,
                    Publisher = PublisherOf(cmd), Enabled = true,
                });
            }
            var park = ParkKey + (machine ? @"\HKLM" : @"\HKCU");
            foreach (var name in RegistryHelper.ValueNames(park).Where(n => n.Length > 0))
            {
                var cmd = RegistryHelper.GetString(park, name) ?? "";
                list.Add(new StartupItem
                {
                    Name = name, Command = cmd, Kind = StartupKind.RunOnce, Location = path,
                    SourceText = machine ? "HKLM\\RunOnce" : "HKCU\\RunOnce", IsMachine = machine,
                    Publisher = PublisherOf(cmd), Enabled = false,
                });
            }
        }

        foreach (var (folder, machine) in new[]
                 {
                     (Environment.GetFolderPath(Environment.SpecialFolder.Startup), false),
                     (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true),
                 })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
            var approved = (machine ? ApprovedLM : ApprovedCU) + @"\StartupFolder";
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fn = Path.GetFileName(file);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new StartupItem
                {
                    Name = Path.GetFileNameWithoutExtension(file), Command = file, Kind = StartupKind.Folder,
                    Location = folder, SourceText = machine ? "所有用户启动文件夹" : "启动文件夹",
                    ApprovedKey = approved, IsMachine = machine, Enabled = IsApproved(approved, fn),
                    Publisher = PublisherOf(file),
                });
            }
        }
        return list;
    }

    private sealed class TaskDto
    {
        public string? TaskName { get; set; }
        public string? TaskPath { get; set; }
        public int State { get; set; }
        public string? Exec { get; set; }
        public string? Author { get; set; }
        public string? Trig { get; set; }
    }

    private static async Task<List<StartupItem>> LoadTasksAsync(bool includeMicrosoft)
    {
        const string script = """
            $t = Get-ScheduledTask | Where-Object { $_.Triggers | Where-Object { $_.CimClass.CimClassName -in 'MSFT_TaskLogonTrigger','MSFT_TaskBootTrigger' } } |
              ForEach-Object { $bt = @($_.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskBootTrigger' }).Count
                [pscustomobject]@{ TaskName=$_.TaskName; TaskPath=$_.TaskPath; State=[int]$_.State; Author=$_.Author; Trig=$(if ($bt -gt 0) { 'boot' } else { 'logon' });
                Exec=(($_.Actions | ForEach-Object { ($_.Execute + ' ' + $_.Arguments).Trim() }) -join '; ') } }
            if ($t) { @($t) | ConvertTo-Json -Compress } else { '[]' }
            """;
        try
        {
            var r = await ProcessRunner.PowerShellAsync(script, 60_000);
            var json = r.StdOut.Trim();
            if (json.Length == 0) return new();
            if (json.StartsWith("{")) json = "[" + json + "]";
            var tasks = JsonSerializer.Deserialize<List<TaskDto>>(json) ?? new();
            return tasks
                .Where(t => includeMicrosoft || !(t.TaskPath ?? "").StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
                .Select(t => new StartupItem
                {
                    Name = t.TaskName ?? "", Command = t.Exec ?? "", Kind = StartupKind.Task,
                    Location = (t.TaskPath ?? "\\") + t.TaskName, SourceText = "计划任务 " + (t.TaskPath ?? "\\"),
                    Publisher = string.IsNullOrWhiteSpace(t.Author) ? PublisherOf(t.Exec ?? "") : t.Author!,
                    IsMachine = true, Trigger = t.Trig ?? "logon",
                    Enabled = t.State != 1, // 1 = Disabled
                })
                .ToList();
        }
        catch (Exception e)
        {
            Logger.Warn("读取计划任务失败：" + e.Message);
            return new();
        }
    }

    private static bool IsApproved(string approvedKey, string name)
    {
        var v = RegistryHelper.GetValue(approvedKey, name) as byte[];
        return v == null || v.Length == 0 || (v[0] & 1) == 0;
    }

    public static async Task SetEnabledAsync(StartupItem item, bool enable)
    {
        var title = $"启动项「{item.Name}」";
        var (from, to) = (item.Enabled ? "启用" : "禁用", enable ? "启用" : "禁用");
        switch (item.Kind)
        {
            case StartupKind.Run:
            case StartupKind.Folder:
            {
                var valueName = item.Kind == StartupKind.Folder ? Path.GetFileName(item.Command) : item.Name;
                await TweakEngine.RecordRegistryChangeAsync(title, from, to,
                    new[] { RegTarget.Values(item.ApprovedKey!, valueName) },
                    () => Task.Run(() =>
                    {
                        var data = new byte[12];
                        data[0] = enable ? (byte)2 : (byte)3;
                        if (!enable) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
                        RegistryHelper.SetValue(item.ApprovedKey!, valueName, data, RegKind.Binary);
                    }));
                break;
            }
            case StartupKind.RunOnce:
            {
                var park = ParkKey + (item.IsMachine ? @"\HKLM" : @"\HKCU");
                await TweakEngine.RecordRegistryChangeAsync(title, from, to,
                    new[] { RegTarget.Values(item.Location, item.Name), RegTarget.Values(park, item.Name) },
                    () => Task.Run(() =>
                    {
                        var (src, dst) = enable ? (park, item.Location) : (item.Location, park);
                        var v = RegistryHelper.GetString(src, item.Name) ?? item.Command;
                        RegistryHelper.SetValue(dst, item.Name, v, RegKind.String);
                        RegistryHelper.DeleteValue(src, item.Name);
                    }));
                break;
            }
            case StartupKind.Service:
            {
                // 「禁用」= 改为手动启动（需要时仍可被程序拉起，比直接禁用安全）；「启用」= 恢复原来的自动 / 延迟自动
                var parked = RegistryHelper.GetString(ParkServiceKey, item.ServiceName);
                var target = enable
                    ? (parked == nameof(StartMode.DelayedAuto) ? StartMode.DelayedAuto : StartMode.Auto)
                    : StartMode.Manual;
                var prev = ServiceOptimizer.ReadMode(item.ServiceName);
                await ServiceOptimizer.SetModeRawAsync(item.ServiceName, target);
                if (enable) RegistryHelper.DeleteValue(ParkServiceKey, item.ServiceName);
                else RegistryHelper.SetValue(ParkServiceKey, item.ServiceName, prev.ToString(), RegKind.String);
                HistoryService.Add(new HistoryEntry
                {
                    Kind = "service", Title = $"服务「{item.Name}」（启动项）", FromLabel = ServiceOptimizer.ModeText(prev), ToLabel = ServiceOptimizer.ModeText(target),
                    Data = { ["name"] = item.ServiceName, ["prev"] = prev.ToString() },
                });
                Logger.Success($"服务 {item.ServiceName}：{ServiceOptimizer.ModeText(prev)} → {ServiceOptimizer.ModeText(target)}");
                break;
            }
            case StartupKind.Task:
            {
                await SetTaskEnabledAsync(item.Location, enable);
                HistoryService.Add(new HistoryEntry
                {
                    Kind = "task", Title = $"计划任务「{item.Name}」", FromLabel = from, ToLabel = to,
                    Data = { ["path"] = item.Location, ["prevEnabled"] = item.Enabled ? "1" : "0" },
                });
                Logger.Success($"{title}：{from} → {to}");
                break;
            }
        }
        item.Enabled = enable;
    }

    private static async Task SetTaskEnabledAsync(string path, bool enable)
    {
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "schtasks.exe"),
            $"/Change /TN {ProcessRunner.QuoteArg(path)} {(enable ? "/ENABLE" : "/DISABLE")}");
        if (!r.Ok) throw new FriendlyException($"修改计划任务失败：{ProcessRunner.Shorten(r.Combined)}");
    }

    public static void OpenLocation(StartupItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case StartupKind.Folder:
                    Process.Start("explorer.exe", $"/select,\"{item.Command}\"");
                    break;
                case StartupKind.Task:
                    ProcessRunner.ShellOpen("taskschd.msc");
                    break;
                case StartupKind.Service:
                {
                    var svcExe = ExtractExe(item.Command);
                    if (svcExe != null && File.Exists(svcExe)) Process.Start("explorer.exe", $"/select,\"{svcExe}\"");
                    else ProcessRunner.ShellOpen("services.msc");
                    break;
                }
                default:
                    var exe = ExtractExe(item.Command);
                    if (exe != null && File.Exists(exe)) Process.Start("explorer.exe", $"/select,\"{exe}\"");
                    else throw new FriendlyException("找不到该启动项对应的程序文件。");
                    break;
            }
        }
        catch (FriendlyException) { throw; }
        catch (Exception e) { throw new FriendlyException("打开位置失败：" + e.Message); }
    }

    public static string? ExtractExe(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        var idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) return c[..(idx + 4)];
        return c.Split(' ')[0];
    }

    private static string PublisherOf(string command)
    {
        try
        {
            var exe = ExtractExe(command);
            if (exe == null || !File.Exists(exe)) return "";
            return FileVersionInfo.GetVersionInfo(exe).CompanyName?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }
}
