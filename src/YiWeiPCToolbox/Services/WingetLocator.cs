using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public enum WingetState { Unknown, Ready, NotRegistered, Broken, NotInstalled, Unsupported }

/// <summary>一次 winget 检测的结果。</summary>
public sealed record WingetStatus(WingetState State, string? Path, string? Version, string Detail)
{
    public bool Ready => State == WingetState.Ready;
    public string Title => State switch
    {
        WingetState.Ready => $"winget 可用（{Version}）",
        WingetState.NotRegistered => "应用安装程序已安装，但没有为当前用户注册",
        WingetState.Broken => "找到了 winget，但运行失败",
        WingetState.NotInstalled => "未安装 winget",
        WingetState.Unsupported => "系统版本不支持 winget",
        _ => "正在检测 winget…",
    };
}

/// <summary>
/// v1.11.0 winget 检测（所有页面共用同一个结果，安装 / 修复后立即刷新）。
/// v1.10 之前只判断「%LocalAppData%\Microsoft\WindowsApps\winget.exe 或 PATH 里有没有这个文件」，有两类误判：
///  ① 以管理员运行时（尤其是用另一个管理员账户提权），%LocalAppData% 指向那个账户，里面没有别名 → 一直提示未检测到；
///     应用安装程序只为部分用户注册、或只做了预配（provision）没有注册时也一样；
///  ② 别名文件存在但已失效（包被移除、依赖缺失）时被当成「可用」，后面每个操作都失败。
/// 现在按顺序：PATH → 当前用户 WindowsApps 别名 → 交互登录用户的 WindowsApps 别名 → Get-AppxPackage（含 -AllUsers）
/// 找到的 InstallLocation\winget.exe，每个候选都用「winget --version」实测，能跑通才算可用；
/// 找到包但跑不起来 → 「已安装但未注册」，可一键「修复注册」（Add-AppxPackage -RegisterByFamilyName）。
/// </summary>
public static class WingetLocator
{
    public const string FamilyName = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    private static WingetStatus _status = new(WingetState.Unknown, null, null, "");
    private static Task<WingetStatus>? _running;
    private static readonly object Gate = new();

    public static WingetStatus Current => _status;
    public static event Action? Changed;

    /// <summary>需要结果时调用：有结果直接返回，否则检测一次（同一时间只跑一个检测）。</summary>
    public static Task<WingetStatus> EnsureAsync() => _status.State == WingetState.Unknown ? DetectAsync() : Task.FromResult(_status);

    public static Task<WingetStatus> DetectAsync()
    {
        lock (Gate)
        {
            if (_running is { IsCompleted: false }) return _running;
            _running = Task.Run(DetectCoreAsync);
            return _running;
        }
    }

    /// <summary>把检测到的路径与状态写回，通知所有页面（在界面线程）。</summary>
    private static WingetStatus Publish(WingetStatus s)
    {
        _status = s;
        Logger.Info($"winget 检测：{s.Title} {s.Path} {s.Detail}");
        Shell.RunOnUi(() => Changed?.Invoke());
        WingetService.RaiseAvailabilityChanged();
        return s;
    }

    /// <summary>候选路径（不含需要 PowerShell 查询的包路径），按优先级。</summary>
    public static IEnumerable<string> QuickCandidates(string? pathEnv, string localAppData, string? interactiveLocalAppData)
    {
        foreach (var dir in (pathEnv ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string p;
            try { p = System.IO.Path.Combine(dir.Trim().Trim('"'), "winget.exe"); } catch { continue; }
            yield return p;
        }
        yield return System.IO.Path.Combine(localAppData, @"Microsoft\WindowsApps\winget.exe");
        if (!string.IsNullOrEmpty(interactiveLocalAppData) && !interactiveLocalAppData.Equals(localAppData, StringComparison.OrdinalIgnoreCase))
            yield return System.IO.Path.Combine(interactiveLocalAppData, @"Microsoft\WindowsApps\winget.exe");
    }

    private static async Task<WingetStatus> DetectCoreAsync()
    {
        if (SystemActions.OsBuild < WingetInstaller.MinBuild)
            return Publish(new(WingetState.Unsupported, null, null, WingetInstaller.UnsupportedText));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var tried = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 包管理器里找：当前用户、所有用户、预配；顺便取当前登录桌面用户的 SID
        var r = await ProcessRunner.PowerShellAsync("""
            try { $o = Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction Stop | Select-Object -First 1 | Invoke-CimMethod -MethodName GetOwnerSid; 'SID=' + $o.Sid } catch { }
            $me = @(Get-AppxPackage -Name Microsoft.DesktopAppInstaller -ErrorAction SilentlyContinue)
            $all = @(); try { $all = @(Get-AppxPackage -AllUsers -Name Microsoft.DesktopAppInstaller -ErrorAction Stop) } catch { }
            $prov = @(); try { $prov = @(Get-AppxProvisionedPackage -Online -ErrorAction Stop | ? { $_.DisplayName -eq 'Microsoft.DesktopAppInstaller' }) } catch { }
            foreach ($p in $me) { 'ME=' + $p.Version + '|' + $p.InstallLocation }
            foreach ($p in $all) { 'ALL=' + $p.Version + '|' + $p.InstallLocation }
            foreach ($p in $prov) { 'PROV=' + $p.Version }
            """, 90_000);
        var lines = r.StdOut.Split('\n').Select(l => l.Trim()).ToList();
        var sid = lines.FirstOrDefault(l => l.StartsWith("SID="))?[4..];
        foreach (var c in QuickCandidates(Environment.GetEnvironmentVariable("PATH"), local, InteractiveUserLocalAppData(sid)))
        {
            if (!seen.Add(c)) continue;
            if (!File.Exists(c)) continue;
            var v = await TryVersionAsync(c);
            if (v != null) return Publish(new(WingetState.Ready, c, v, ""));
            tried.Add(c);
        }
        var me = lines.Where(l => l.StartsWith("ME=")).Select(l => l[3..]).ToList();
        var all = lines.Where(l => l.StartsWith("ALL=")).Select(l => l[4..]).ToList();
        var prov = lines.Where(l => l.StartsWith("PROV=")).Select(l => l[5..]).ToList();
        foreach (var loc in me.Concat(all).Select(x => x.Split('|').ElementAtOrDefault(1) ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var exe = System.IO.Path.Combine(loc, "winget.exe");
            if (!seen.Add(exe) || !File.Exists(exe)) continue;
            var v = await TryVersionAsync(exe);
            if (v != null) return Publish(new(WingetState.Ready, exe, v, "通过应用安装程序的安装目录直接调用"));
            tried.Add(exe);
        }
        var verOf = (string s) => s.Split('|')[0];
        if (me.Count > 0)
            return Publish(new(WingetState.Broken, tried.FirstOrDefault(), null,
                $"当前用户已注册应用安装程序 {verOf(me[0])}，但 winget 运行失败（常见原因：依赖框架包 VCLibs / UI.Xaml / Windows 应用运行时缺失或版本过旧）。可以点「修复注册」，仍不行就重新「安装官方 winget」。"));
        if (all.Count > 0 || prov.Count > 0)
            return Publish(new(WingetState.NotRegistered, null, null,
                $"系统里有应用安装程序 {(all.Count > 0 ? verOf(all[0]) : prov[0])}（{(all.Count > 0 ? "为其他用户安装" : "只做了预配")}），但没有为当前用户注册，所以找不到 winget 命令。点「修复注册」即可。"));
        return Publish(new(WingetState.NotInstalled, null, null, tried.Count > 0 ? "找到的 winget 别名无法运行：" + string.Join("；", tried) : ""));
    }

    /// <summary>运行「winget --version」，输出形如 v1.29.380 才算可用。</summary>
    private static async Task<string?> TryVersionAsync(string exe)
    {
        try
        {
            var r = await ProcessRunner.RunAsync(exe, "--version", 30_000);
            var v = r.StdOut.Trim();
            return r.Ok && IsVersionText(v) ? v : null;
        }
        catch { return null; }
    }

    public static bool IsVersionText(string s) => Regex.IsMatch(s ?? "", @"^v?\d+\.\d+(\.\d+)*(-[\w.]+)?$");

    /// <summary>以管理员（可能是另一个账户）运行时，当前登录桌面的用户（资源管理器进程的所有者）的 LocalAppData。</summary>
    private static string? InteractiveUserLocalAppData(string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return null;
        try { return RegistryHelper.GetString($@"HKU\{sid}\Volatile Environment", "LOCALAPPDATA"); }
        catch { return null; }
    }

    /// <summary>修复注册（winget 修复文档的方法），然后重新检测。</summary>
    public static async Task<WingetStatus> RepairRegistrationAsync(Action<string>? log)
    {
        log?.Invoke("> Add-AppxPackage -RegisterByFamilyName -MainPackage " + FamilyName);
        var r = await ProcessRunner.PowerShellAsync($"try {{ Add-AppxPackage -RegisterByFamilyName -MainPackage {FamilyName} -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", 300_000);
        log?.Invoke("    " + r.StdOut.Trim());
        WingetService.ResetCache();
        await WingetInstaller.AddWindowsAppsToPathAsync();
        var s = await DetectAsync();
        log?.Invoke(s.Ready ? $"    已可用：{s.Path}（{s.Version}）" : "    仍不可用：" + s.Detail);
        return s;
    }
}
