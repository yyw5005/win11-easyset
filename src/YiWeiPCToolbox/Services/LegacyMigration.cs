using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Views;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// 从旧名称「Win11EasySet」（v1.0.0 ~ v1.2.0）迁移到「YiWeiPCToolbox」（v1.3.0 起）：
/// 1) 注册表：HKCU\Software\Win11EasySet（暂存的已禁用 RunOnce 启动项）→ HKCU\Software\YiWeiPCToolbox；
/// 2) 开机托盘计划任务：\Win11EasySet\后台托盘启动 → \YiWeiPCToolbox\后台托盘启动（只有原来开着才重建）；
/// 3) 程序文件名：通过自动更新升级上来的程序仍叫 Win11EasySet.exe 或 YiWeiPCToolbox.exe，询问一次是否改名为「一维PC工具箱.exe」并修正快捷方式。
/// 任何一步失败都只写日志，不影响程序继续使用。
/// </summary>
public static class LegacyMigration
{
    private const string LegacyRegKey = @"Software\" + AppInfo.LegacyName;
    private const string NewRegKey = @"Software\" + AppInfo.AssetPrefix;

    /// <summary>启动时同步执行（很快）：复制旧注册表键后删除旧键。</summary>
    public static void MigrateRegistry()
    {
        try
        {
            using var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using (var old = hkcu.OpenSubKey(LegacyRegKey))
            {
                if (old == null) return;
                using var dst = hkcu.CreateSubKey(NewRegKey, true);
                CopyKey(old, dst);
            }
            hkcu.DeleteSubKeyTree(LegacyRegKey, false);
            Logger.Info($@"已把注册表 HKCU\{LegacyRegKey} 迁移到 HKCU\{NewRegKey}");
        }
        catch (Exception e)
        {
            Logger.Warn("迁移旧注册表键失败（不影响使用）：" + e.Message);
        }
    }

    private static void CopyKey(RegistryKey src, RegistryKey dst)
    {
        foreach (var name in src.GetValueNames())
        {
            // 新位置已有同名值时保留新值
            if (dst.GetValue(name) != null) continue;
            var v = src.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (v != null) dst.SetValue(name, v, src.GetValueKind(name));
        }
        foreach (var sub in src.GetSubKeyNames())
        {
            using var s = src.OpenSubKey(sub);
            using var d = dst.CreateSubKey(sub, true);
            if (s != null) CopyKey(s, d);
        }
    }

    /// <summary>
    /// 后台执行：旧计划任务存在 → 删除旧任务和旧文件夹，按当前程序路径创建新任务；
    /// 新任务存在但指向的程序路径不是当前程序（例如刚改过文件名）→ 重新创建。
    /// </summary>
    public static async Task MigrateAutoStartAsync()
    {
        try
        {
            var schtasks = Path.Combine(ProcessRunner.System32, "schtasks.exe");
            var hadLegacy = await Task.Run(() => TaskbarService.TaskExists(TaskbarService.LegacyTaskName));
            if (hadLegacy)
            {
                await TaskbarService.SetAutoStartAsync(true);
                await ProcessRunner.RunAsync(schtasks, $"/Delete /TN \"{TaskbarService.LegacyTaskName}\" /F");
                await ProcessRunner.PowerShellAsync(
                    $"try {{ $s = New-Object -ComObject Schedule.Service; $s.Connect(); $s.GetFolder('\\').DeleteFolder('{AppInfo.LegacyName}', 0) }} catch {{}}", 30_000);
                Logger.Success($@"开机托盘任务已从 \{AppInfo.LegacyName}\ 迁移到 \{TaskbarService.TaskFolder}\");
                return;
            }

            if (!await Task.Run(TaskbarService.IsAutoStartEnabledSync)) return;
            var r = await ProcessRunner.PowerShellAsync(
                $"(Get-ScheduledTask -TaskPath '\\{TaskbarService.TaskFolder}\\' -TaskName '后台托盘启动' -ErrorAction SilentlyContinue).Actions | Select-Object -First 1 -ExpandProperty Execute", 30_000);
            var target = r.StdOut.Trim().Trim('"');
            var current = Environment.ProcessPath ?? "";
            if (target.Length > 0 && current.Length > 0 && !string.Equals(target, current, StringComparison.OrdinalIgnoreCase))
            {
                await TaskbarService.SetAutoStartAsync(true);
                Logger.Info("开机托盘任务的程序路径已更新为当前程序：" + current);
            }
        }
        catch (Exception e)
        {
            Logger.Warn("迁移开机启动任务失败（不影响使用）：" + e.Message);
        }
    }

    /// <summary>
    /// 程序仍以旧文件名（Win11EasySet.exe / YiWeiPCToolbox.exe）运行时，询问一次是否改名为「一维PC工具箱.exe」。
    /// 只在同目录下没有同名文件时才提供改名，避免覆盖用户的其他文件。
    /// </summary>
    public static async Task OfferExeRenameAsync()
    {
        try
        {
            if (!AppInfo.RunningAsLegacyExe || AppSettings.Current.ChineseRenameDismissed) return;
            var current = Environment.ProcessPath!;
            var dir = Path.GetDirectoryName(current)!;
            var target = Path.Combine(dir, AppInfo.ExeName);
            if (File.Exists(target))
            {
                Logger.Info($"同目录已存在 {AppInfo.ExeName}，不提供自动改名。");
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
            var ok = await Shell.Dialogs.ShowAsync("程序文件改名",
                $"程序已经改名为「一维PC工具箱」，但这个文件还叫 {Path.GetFileName(current)}。\n\n" +
                $"可以把它改名为「{AppInfo.ExeName}」，并自动修正桌面、开始菜单、任务栏里指向它的快捷方式（快捷方式也会改名为「{AppInfo.ShortcutName}」）。" +
                "改名时程序会关闭并自动重新打开，数据和设置不受影响。\n\n不改名也能正常使用和自动更新。",
                "改名并重新打开", "以后再说", "不再提醒");
            if (ok == Wpf.Ui.Controls.ContentDialogResult.Secondary)
            {
                AppSettings.Current.ChineseRenameDismissed = true;
                AppSettings.Current.Save();
                return;
            }
            if (ok != Wpf.Ui.Controls.ContentDialogResult.Primary) return;
            LaunchRenameScript(current, target);
        }
        catch (Exception e)
        {
            Logger.Warn("程序文件改名失败（不影响使用）：" + e.Message);
        }
    }

    private static void LaunchRenameScript(string oldPath, string newPath)
    {
        var log = Path.Combine(AppInfo.LogDir, "rename.log");
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $log = {{Q(log)}}
            function L($m) { Add-Content -Path $log -Value ("[" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + "] " + $m) -Encoding UTF8 }
            $old = {{Q(oldPath)}}; $new = {{Q(newPath)}}
            try { Wait-Process -Id {{Environment.ProcessId}} -Timeout 60 -ErrorAction SilentlyContinue } catch {}
            Start-Sleep -Milliseconds 600
            $ok = $false
            for ($i = 0; $i -lt 20 -and -not $ok; $i++) {
              try { Move-Item -LiteralPath $old -Destination $new -ErrorAction Stop; $ok = $true }
              catch { L ("改名失败，重试：" + $_.Exception.Message); Start-Sleep -Milliseconds 500 }
            }
            if (-not $ok) { L "改名失败，继续使用旧文件名"; Start-Process -FilePath $old; exit }
            L "已改名为 $new"
            # 修正快捷方式：只改目标正好是旧程序路径的 .lnk
            $dirs = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'),
                      [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('CommonPrograms'),
                      (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'),
                      (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\StartMenu'))
            $sh = New-Object -ComObject WScript.Shell
            foreach ($d in $dirs) {
              if (-not $d -or -not (Test-Path -LiteralPath $d)) { continue }
              Get-ChildItem -LiteralPath $d -Filter *.lnk -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
                try {
                  $lnk = $sh.CreateShortcut($_.FullName)
                  if ($lnk.TargetPath -and ([string]::Equals($lnk.TargetPath, $old, [StringComparison]::OrdinalIgnoreCase))) {
                    $lnk.TargetPath = $new
                    if ($lnk.WorkingDirectory -eq '') { $lnk.WorkingDirectory = Split-Path -Parent $new }
                    $lnk.IconLocation = "$new,0"
                    $lnk.Save()
                    L ("已修正快捷方式：" + $_.FullName)
                    # 快捷方式名称还是旧英文名的，改成中文名（同目录已有同名快捷方式时不改）
                    $base = [IO.Path]::GetFileNameWithoutExtension($_.Name)
                    if ($base -ieq 'YiWeiPCToolbox' -or $base -ieq 'Win11EasySet' -or $base -ieq 'Win11 EasySet') {
                      $dest = Join-Path $_.DirectoryName ({{Q(AppInfo.ShortcutName)}} + '.lnk')
                      if (-not (Test-Path -LiteralPath $dest)) { try { Rename-Item -LiteralPath $_.FullName -NewName ({{Q(AppInfo.ShortcutName)}} + '.lnk'); L ("快捷方式已改名：" + $dest) } catch {} }
                    }
                  }
                } catch { L ("修正快捷方式失败：" + $_.FullName + " " + $_.Exception.Message) }
              }
            }
            Start-Process -FilePath $new
            """;
        var file = Path.Combine(Path.GetTempPath(), $"{AppInfo.AssetPrefix}_rename_{Guid.NewGuid():N}.ps1");
        File.WriteAllText(file, script, new UTF8Encoding(true));
        var ps = Path.Combine(ProcessRunner.System32, "WindowsPowerShell", "v1.0", "powershell.exe");
        Process.Start(new ProcessStartInfo(ps, $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{file}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        Logger.Info("正在把程序文件改名为 " + AppInfo.ExeName);
        App.ExitApp();
    }
}
