using System.Diagnostics;
using System.Security.Principal;

namespace YiWeiPCToolbox.Core;

/// <summary>常用系统动作：重启资源管理器、广播设置变更、创建还原点、刷新图标缓存等。</summary>
public static class SystemActions
{
    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static int OsBuild
    {
        get
        {
            var s = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
            return int.TryParse(s, out var b) ? b : Environment.OSVersion.Version.Build;
        }
    }

    /// <summary>v1.7.0：是否为 LTSC / LTSB 版（含 IoT 企业版 LTSC），这类系统没有 Microsoft Store。</summary>
    public static bool IsLtsc
    {
        get
        {
            var e = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") ?? "";
            // EnterpriseS / EnterpriseSN / IoTEnterpriseS / IoTEnterpriseSK
            return System.Text.RegularExpressions.Regex.IsMatch(e, "EnterpriseS[NK]?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
    }

    public static string DisplayVersion =>
        RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion") ?? "";

    /// <summary>通知系统设置已变更（任务栏、资源管理器会刷新部分设置）。</summary>
    public static void BroadcastSettingChange()
    {
        foreach (var area in new[] { "ImmersiveColorSet", "Policy", "Environment", "TraySettings", null })
        {
            Native.SendMessageTimeout(Native.HWND_BROADCAST, Native.WM_SETTINGCHANGE, UIntPtr.Zero, area,
                Native.SMTO_ABORTIFHUNG, 200, out _);
        }
        Native.SHChangeNotify(Native.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static async Task RestartExplorerAsync()
    {
        Logger.Info("正在重启资源管理器…");
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); } catch { }
            p.Dispose();
        }
        await EnsureExplorerRunningAsync();
        Logger.Success("资源管理器已重启");
    }

    /// <summary>
    /// 等待 Windows 自动拉起资源管理器（AutoRestartShell）。只有超时才由本程序启动，
    /// 以尽量避免资源管理器以管理员身份运行。
    /// </summary>
    public static async Task EnsureExplorerRunningAsync(int waitMs = 5000)
    {
        var waited = 0;
        while (waited < waitMs)
        {
            await Task.Delay(250);
            waited += 250;
            if (Process.GetProcessesByName("explorer").Length > 0) return;
        }
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        try
        {
            // runas /trustlevel 以「基本用户」令牌启动，避免外壳被提升
            Process.Start(new ProcessStartInfo("runas.exe", $"/trustlevel:0x20000 \"{explorer}\"")
            { CreateNoWindow = true, UseShellExecute = false });
            await Task.Delay(1500);
        }
        catch { }
        if (Process.GetProcessesByName("explorer").Length == 0)
            Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = true });
    }

    public static void SignOut() => Process.Start(new ProcessStartInfo("shutdown.exe", "/l") { CreateNoWindow = true, UseShellExecute = false });

    public static void Reboot() => Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5 /c \"一维PC工具箱：应用设置后重启\"")
    { CreateNoWindow = true, UseShellExecute = false });

    /// <summary>创建系统还原点（需要已开启系统保护；Windows 默认 24 小时内只允许创建一次）。</summary>
    public static async Task<string> CreateRestorePointAsync(string description = "一维PC工具箱 修改前")
    {
        Logger.Info("正在创建系统还原点…");
        var script = $$"""
            try {
              Enable-ComputerRestore -Drive "$env:SystemDrive\" -ErrorAction SilentlyContinue
              Checkpoint-Computer -Description '{{description.Replace("'", "''")}}' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningVariable w 3>$null
              if ($w) { Write-Output ("WARN:" + ($w -join ' ')) } else { Write-Output 'OK' }
            } catch { Write-Output ("ERR:" + $_.Exception.Message) }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 300_000);
        var o = r.StdOut.Trim();
        if (o.Contains("ERR:")) throw new FriendlyException("创建还原点失败：" + o[(o.IndexOf("ERR:") + 4)..].Trim() +
                                                           "\n请确认已在「系统属性 > 系统保护」中为系统盘启用保护。");
        if (o.Contains("WARN:"))
        {
            Logger.Warn("还原点：" + o);
            return "系统提示：24 小时内已创建过还原点，本次未新建（这是 Windows 的默认频率限制）。";
        }
        Logger.Success("系统还原点创建成功");
        return "系统还原点创建成功。";
    }

    /// <summary>重建图标缓存：结束资源管理器、删除图标与缩略图缓存、清理托盘图标记忆，然后重启资源管理器。</summary>
    public static async Task RebuildIconCacheAsync()
    {
        Logger.Info("开始重建图标缓存…");
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); } catch { }
        }
        await Task.Delay(300);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var count = 0;
        void Del(string f)
        {
            try
            {
                File.SetAttributes(f, FileAttributes.Normal);
                File.Delete(f);
                count++;
            }
            catch { /* 被占用的文件跳过 */ }
        }
        var legacy = Path.Combine(local, "IconCache.db");
        if (File.Exists(legacy)) Del(legacy);
        var explorerDir = Path.Combine(local, "Microsoft", "Windows", "Explorer");
        if (Directory.Exists(explorerDir))
        {
            foreach (var f in Directory.EnumerateFiles(explorerDir, "iconcache_*.db")) Del(f);
            foreach (var f in Directory.EnumerateFiles(explorerDir, "thumbcache_*.db")) Del(f);
        }
        const string tray = @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\TrayNotify";
        try
        {
            RegistryHelper.DeleteValue(tray, "IconStreams");
            RegistryHelper.DeleteValue(tray, "PastIconsStream");
        }
        catch { }
        await EnsureExplorerRunningAsync();
        try { Process.Start(new ProcessStartInfo("ie4uinit.exe", "-show") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
        Logger.Success($"图标缓存已重建（删除 {count} 个缓存文件）");
    }

    public static void OpenSettings(string uri) => ProcessRunner.ShellOpen(uri);
}
