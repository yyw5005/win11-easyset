using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public enum StartupKind { Run, RunOnce, Folder, Task }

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

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _isBusy;

    public string KindText => Kind switch
    {
        StartupKind.Run => "注册表 Run",
        StartupKind.RunOnce => "注册表 RunOnce",
        StartupKind.Folder => "启动文件夹",
        _ => "计划任务（登录时）",
    };

    public string Glyph => Kind switch
    {
        StartupKind.Folder => YiWeiPCToolbox.Glyphs.Folder,
        StartupKind.Task => YiWeiPCToolbox.Glyphs.Clock,
        _ => YiWeiPCToolbox.Glyphs.Settings,
    };

    public string Scope => IsMachine ? "所有用户" : "当前用户";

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
    }

    public static void EnsureRegistered() { /* 触发静态构造，注册撤销处理器 */ }

    public static async Task<List<StartupItem>> LoadAsync(bool includeMicrosoftTasks)
    {
        var list = await Task.Run(LoadRegistryAndFolders);
        list.AddRange(await LoadTasksAsync(includeMicrosoftTasks));
        return list;
    }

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
    }

    private static async Task<List<StartupItem>> LoadTasksAsync(bool includeMicrosoft)
    {
        const string script = """
            $t = Get-ScheduledTask | Where-Object { $_.Triggers | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' } } |
              ForEach-Object { [pscustomobject]@{ TaskName=$_.TaskName; TaskPath=$_.TaskPath; State=[int]$_.State; Author=$_.Author;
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
                    IsMachine = true,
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
