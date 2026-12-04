using System.Text.Json;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>扫描到的快捷方式问题。</summary>
public sealed class ShortcutIssue
{
    public string Path { get; init; } = "";
    public string Target { get; init; } = "";
    public string IconLocation { get; init; } = "";
    /// <summary>broken-target：目标程序不存在（只能删除）；broken-icon：图标文件不存在（可修正为目标程序自身的图标）。</summary>
    public string Kind { get; init; } = "";
    public string Where { get; init; } = "";
    public bool IsSelected { get; set; } = true;
    public string KindText => Kind == "broken-target" ? "目标不存在" : "图标路径失效";
}

/// <summary>
/// 图标修复：重建图标缓存、失效快捷方式（白图标）、快捷方式小箭头、桌面常用图标、图标间距。
/// 注册表修改走「快照 + 备份 + 操作历史」，快捷方式删除进回收站，修改图标会记录原值可撤销。
/// </summary>
public static class IconRepairService
{
    static IconRepairService()
    {
        HistoryService.RegisterUndo("lnkicon", async e =>
        {
            if (!e.Data.TryGetValue("path", out var path) || !File.Exists(path)) throw new FriendlyException("快捷方式已不存在。");
            await SetShortcutIconAsync(path, e.Data.GetValueOrDefault("old") ?? "");
        });
    }

    public static void EnsureRegistered() { }

    // ───────────── 图标缓存 ─────────────

    public static async Task<string> RebuildCacheAsync()
    {
        await SystemActions.RebuildIconCacheAsync();
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "重建图标缓存", FromLabel = "—", ToLabel = "已删除缓存并重启资源管理器" });
        return "图标缓存已重建。如果个别图标仍不正常，注销或重启电脑后会完全刷新。";
    }

    // ───────────── 失效快捷方式 ─────────────

    private sealed class LnkDto
    {
        public string? P { get; set; }
        public string? T { get; set; }
        public string? I { get; set; }
    }

    public static IEnumerable<(string Dir, string Where)> ShortcutFolders()
    {
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "桌面");
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "公共桌面");
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "开始菜单");
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "开始菜单（所有用户）");
        yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"), "任务栏固定");
    }

    /// <summary>扫描桌面、开始菜单、任务栏固定项里的 .lnk：目标不存在、或图标文件不存在。不解析（Resolve）快捷方式，不会触发系统的自动搜索。</summary>
    public static async Task<List<ShortcutIssue>> ScanShortcutsAsync()
    {
        var folders = ShortcutFolders().Where(f => !string.IsNullOrEmpty(f.Dir) && Directory.Exists(f.Dir)).ToList();
        if (folders.Count == 0) return new();
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = "$sh = New-Object -ComObject WScript.Shell; $out = @(); foreach ($d in @(" + string.Join(",", folders.Select(f => Q(f.Dir))) + ")) { " +
                     "Get-ChildItem -LiteralPath $d -Filter *.lnk -Recurse -ErrorAction SilentlyContinue | ForEach-Object { " +
                     "try { $l = $sh.CreateShortcut($_.FullName); $out += [pscustomobject]@{ P = $_.FullName; T = [string]$l.TargetPath; I = [string]$l.IconLocation } } catch {} } }; " +
                     "if ($out.Count -gt 0) { @($out) | ConvertTo-Json -Compress } else { '[]' }";
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        var json = r.StdOut.Trim();
        if (json.Length == 0) throw new FriendlyException("扫描快捷方式失败：" + ProcessRunner.Shorten(r.StdErr));
        if (json.StartsWith("{")) json = "[" + json + "]";
        var items = JsonSerializer.Deserialize<List<LnkDto>>(json) ?? new();
        var list = new List<ShortcutIssue>();
        foreach (var it in items)
        {
            var p = it.P ?? "";
            var target = Environment.ExpandEnvironmentVariables(it.T ?? "");
            var where = folders.FirstOrDefault(f => p.StartsWith(f.Dir, StringComparison.OrdinalIgnoreCase)).Where ?? "";
            // 目标为空：应用商店应用、MSI「通告」快捷方式等，属于正常情况，跳过
            if (target.Length > 0 && Path.IsPathRooted(target) && !target.StartsWith(@"\\") && !File.Exists(target) && !Directory.Exists(target))
            {
                list.Add(new ShortcutIssue { Path = p, Target = target, IconLocation = it.I ?? "", Kind = "broken-target", Where = where });
                continue;
            }
            var icon = it.I ?? "";
            var comma = icon.LastIndexOf(',');
            var iconFile = Environment.ExpandEnvironmentVariables((comma > 0 ? icon[..comma] : icon).Trim().Trim('"'));
            if (iconFile.Length > 0 && Path.IsPathRooted(iconFile) && !iconFile.StartsWith(@"\\") && !File.Exists(iconFile) && target.Length > 0 && File.Exists(target))
                list.Add(new ShortcutIssue { Path = p, Target = target, IconLocation = icon, Kind = "broken-icon", Where = where });
        }
        return list;
    }

    private static async Task SetShortcutIconAsync(string lnk, string iconLocation)
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var r = await ProcessRunner.PowerShellAsync($"$sh = New-Object -ComObject WScript.Shell; $l = $sh.CreateShortcut({Q(lnk)}); $l.IconLocation = {Q(iconLocation.Length > 0 ? iconLocation : ",0")}; $l.Save(); 'OK'", 30_000);
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("修改快捷方式失败：" + ProcessRunner.Shorten(r.StdErr));
    }

    /// <summary>修正：图标失效的改用目标程序自身的图标；目标不存在的移入回收站。</summary>
    public static async Task<string> FixShortcutsAsync(IEnumerable<ShortcutIssue> issues)
    {
        var fixedIcons = 0;
        var errors = new List<string>();
        var toDelete = new List<ShortcutIssue>();
        foreach (var i in issues)
        {
            if (i.Kind == "broken-target") { toDelete.Add(i); continue; }
            try
            {
                await SetShortcutIconAsync(i.Path, i.Target + ",0");
                HistoryService.Add(new HistoryEntry
                {
                    Kind = "lnkicon", Title = "修正快捷方式图标：" + Path.GetFileNameWithoutExtension(i.Path), FromLabel = "图标失效", ToLabel = "使用程序自身图标",
                    Data = { ["path"] = i.Path, ["old"] = i.IconLocation },
                });
                fixedIcons++;
            }
            catch (Exception e) { errors.Add($"{Path.GetFileName(i.Path)}：{e.Message}"); }
        }
        var deleted = 0;
        if (toDelete.Count > 0)
        {
            deleted = NativeEx.MoveToRecycleBin(toDelete.Select(d => d.Path));
            HistoryService.Add(new HistoryEntry
            {
                Kind = "oneway", Title = $"删除 {deleted} 个失效快捷方式", FromLabel = "目标程序已不存在", ToLabel = "已移入回收站（可在回收站还原）",
            });
        }
        SystemActions.BroadcastSettingChange();
        var msg = $"已修正 {fixedIcons} 个图标，{deleted} 个失效快捷方式已移入回收站。";
        if (errors.Count > 0) msg += $"\n{errors.Count} 个失败：{string.Join("；", errors.Take(3))}";
        return msg;
    }

    // ───────────── 快捷方式小箭头 ─────────────

    private const string ShellIcons = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    private const string LnkFile = @"HKLM\SOFTWARE\Classes\lnkfile";

    /// <summary>当前状态：默认 / 已去除 / 异常（指向的图标文件不存在）。</summary>
    public static string ArrowStatus()
    {
        var v = RegistryHelper.GetString(ShellIcons, "29");
        var isShortcut = RegistryHelper.GetValueEx(LnkFile, "IsShortcut").Exists;
        if (!isShortcut) return "异常：系统的 IsShortcut 标记丢失（会导致小箭头消失、无法固定到任务栏）";
        if (string.IsNullOrEmpty(v)) return "默认（显示小箭头）";
        var file = Environment.ExpandEnvironmentVariables(v.Split(',')[0].Trim().Trim('"'));
        if (!File.Exists(file)) return "异常：小箭头指向的图标文件不存在（会显示成白块 / 黑块）";
        return "已去除小箭头";
    }

    private static string BlankIconPath => Path.Combine(AppInfo.DataDir, "blank.ico");

    /// <summary>生成一个 32×32 全透明的图标文件（本机生成，不内置文件）。</summary>
    private static void EnsureBlankIcon()
    {
        if (File.Exists(BlankIconPath)) return;
        const int size = 32;
        var xor = size * size * 4;
        var and = size * size / 8;
        var bmpHeader = 40;
        var imageSize = bmpHeader + xor + and;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((short)0); w.Write((short)1); w.Write((short)1);                // ICONDIR
        w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
        w.Write((short)1); w.Write((short)32); w.Write(imageSize); w.Write(22);   // ICONDIRENTRY
        w.Write(bmpHeader); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(xor + and); w.Write(0); w.Write(0); w.Write(0); w.Write(0); // BITMAPINFOHEADER
        w.Write(new byte[xor]);                                                  // 全透明像素
        var mask = new byte[and];
        Array.Fill(mask, (byte)0xFF);
        w.Write(mask);
        File.WriteAllBytes(BlankIconPath, ms.ToArray());
    }

    public static async Task<string> RemoveArrowAsync()
    {
        EnsureBlankIcon();
        await TweakEngine.RecordRegistryChangeAsync("去除快捷方式小箭头", "默认", "已去除", new[] { RegTarget.Values(ShellIcons, "29") },
            () => { RegistryHelper.SetValue(ShellIcons, "29", BlankIconPath + ",0", RegKind.String); return Task.CompletedTask; });
        await SystemActions.RebuildIconCacheAsync();
        return "已去除快捷方式小箭头（图标文件在本程序数据目录中，请不要删除）。可在这里一键还原。";
    }

    public static async Task<string> RestoreArrowAsync()
    {
        await TweakEngine.RecordRegistryChangeAsync("还原快捷方式小箭头", "已修改 / 异常", "系统默认",
            new[] { RegTarget.Values(ShellIcons, "29"), RegTarget.Values(LnkFile, "IsShortcut") },
            () =>
            {
                try { RegistryHelper.DeleteValue(ShellIcons, "29"); } catch { }
                if (!RegistryHelper.GetValueEx(LnkFile, "IsShortcut").Exists) RegistryHelper.SetValue(LnkFile, "IsShortcut", "", RegKind.String);
                return Task.CompletedTask;
            });
        await SystemActions.RebuildIconCacheAsync();
        return "已还原为系统默认的快捷方式小箭头，并修复了 IsShortcut 标记。";
    }

    // ───────────── 桌面常用图标 ─────────────

    private const string HideDesktopIcons = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    public static readonly (string Clsid, string Name)[] DesktopIcons =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "此电脑"),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "回收站"),
        ("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "用户的文件"),
        ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "网络"),
        ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "控制面板"),
    };

    /// <summary>是否显示：值为 0 显示、1 隐藏；没有值时「回收站」默认显示，其余默认隐藏。</summary>
    public static bool IsDesktopIconShown(string clsid)
    {
        var v = RegistryHelper.GetDword(HideDesktopIcons, clsid);
        if (v == null) return clsid.StartsWith("{645FF040", StringComparison.OrdinalIgnoreCase);
        return v == 0;
    }

    public static async Task<string> SetDesktopIconsAsync(IReadOnlyDictionary<string, bool> show)
    {
        var changes = show.Where(kv => IsDesktopIconShown(kv.Key) != kv.Value).ToList();
        if (changes.Count == 0) return "没有需要修改的项目。";
        var names = string.Join("、", changes.Select(c => (c.Value ? "显示" : "隐藏") + DesktopIcons.First(d => d.Clsid == c.Key).Name));
        await TweakEngine.RecordRegistryChangeAsync("桌面图标：" + names, "原设置", "已修改",
            new[] { RegTarget.Values(HideDesktopIcons, changes.Select(c => c.Key).ToArray()) },
            () =>
            {
                foreach (var c in changes) RegistryHelper.SetValue(HideDesktopIcons, c.Key, c.Value ? 0 : 1, RegKind.DWord);
                return Task.CompletedTask;
            });
        SystemActions.BroadcastSettingChange();
        return "桌面图标已更新：" + names + "。如果没有立即变化，在桌面按 F5 刷新。";
    }

    // ───────────── 图标间距 ─────────────

    private const string WindowMetrics = @"HKCU\Control Panel\Desktop\WindowMetrics";

    public static string SpacingStatus()
    {
        var h = RegistryHelper.GetString(WindowMetrics, "IconSpacing");
        var v = RegistryHelper.GetString(WindowMetrics, "IconVerticalSpacing");
        if (h == null && v == null) return "无法读取";
        return h == "-1125" && v == "-1125" ? "默认" : $"已修改（水平 {h ?? "默认"}，垂直 {v ?? "默认"}）";
    }

    public static async Task<string> ResetSpacingAsync()
    {
        await TweakEngine.RecordRegistryChangeAsync("恢复桌面图标默认间距", "当前间距", "默认（-1125）",
            new[] { RegTarget.Values(WindowMetrics, "IconSpacing", "IconVerticalSpacing") },
            () =>
            {
                RegistryHelper.SetValue(WindowMetrics, "IconSpacing", "-1125", RegKind.String);
                RegistryHelper.SetValue(WindowMetrics, "IconVerticalSpacing", "-1125", RegKind.String);
                return Task.CompletedTask;
            });
        return "已恢复默认图标间距，注销并重新登录后生效。";
    }
}
