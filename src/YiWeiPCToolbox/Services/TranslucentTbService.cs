using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.11.0：Windows 11 22H2 起（XAML 任务栏）用开源工具 TranslucentTB 实现任务栏透明。
/// • 来源：只用官方 GitHub 仓库 TranslucentTB/TranslucentTB 的最新正式版（releases/latest）；许可 GPL-3.0；本程序不内置它的任何文件、不改它的代码，
///   只负责下载、校验（GitHub API 的 sha256 摘要）、解压到 %LocalAppData%\YiWeiPCToolbox\tools\TranslucentTB\ 并启动；效果由 TranslucentTB 在资源管理器内实现。
/// • 用便携版 TranslucentTB-portable-{x64|arm64}.zip（官方说明：便携版只支持 Windows 11），不需要应用商店，适合 LTSC。
/// • 便携版依赖：Microsoft.VCLibs.140.00 与 Microsoft.UI.Xaml.2.8 框架包（从同一版本官方 TranslucentTB.appinstaller 里声明的地址下载，
///   这些地址也在 TranslucentTB 官方 GitHub 发布里，同样按摘要校验），以及 Visual C++ 2015-2022 运行库（微软官网，校验微软数字签名）。
/// • 开机自启：便携版没有系统启动任务，用当前用户 Run 键（可撤销）。
/// • 卸载 / 停用：操作历史里撤销「安装 TranslucentTB」= 结束进程、删除自启项、删除解压目录（依赖框架包可能被其他应用使用，不删）。
/// </summary>
public static class TranslucentTbService
{
    public const string Owner = "TranslucentTB";
    public const string Repo = "TranslucentTB";
    public const string HistoryKind = "ttb_install";
    public const string RepoUrl = "https://github.com/TranslucentTB/TranslucentTB";
    public const string SiteUrl = "https://translucenttb.github.io/";
    private const string RunKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "TranslucentTB（一维PC工具箱安装）";
    private const string VcRedistUrl = "https://aka.ms/vs/17/release/vc_redist.{0}.exe";

    public static string Dir => Path.Combine(AppInfo.DataDir, "tools", "TranslucentTB");
    public static string ExePath => Path.Combine(Dir, "TranslucentTB.exe");
    public static bool IsInstalled => File.Exists(ExePath);
    public static bool IsRunning
    {
        get
        {
            // v1.11.0 检查：GetProcessesByName 返回的 Process 持有句柄，页面每秒查询时要释放
            var ps = Process.GetProcessesByName("TranslucentTB");
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
    }
    public static bool AutoStart => RegistryHelper.GetValue(RunKey, RunName) is string;
    /// <summary>便携版只支持 Windows 11（官方说明）；本程序只在 22H2+（XAML 任务栏，自带引擎不可用）时提供。</summary>
    public static bool Applicable => TaskbarCompat.IsXamlTaskbar;

    public static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static string? InstalledVersion
    {
        get
        {
            try { return IsInstalled ? FileVersionInfo.GetVersionInfo(ExePath).FileVersion : null; } catch { return null; }
        }
    }

    static TranslucentTbService()
    {
        HistoryService.RegisterUndo(HistoryKind, async _ =>
        {
            await StopAsync();
            try { RegistryHelper.DeleteValue(RunKey, RunName); } catch { }
            await Task.Delay(500);
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
            catch (Exception e) { throw new FriendlyException("删除 TranslucentTB 文件夹失败（可能还在运行）：" + e.Message); }
            Shell.RunOnUi(() => Changed?.Invoke());
        });
        HistoryService.RegisterUndoWarning(HistoryKind, _ =>
            "撤销会结束 TranslucentTB、删除它的开机自启项和 " + Dir + " 文件夹（含它的 settings.json），任务栏恢复系统外观。\n\n依赖的框架包（VCLibs、UI.Xaml）和 VC++ 运行库可能被其他程序使用，不会移除。");
    }

    public static void EnsureRegistered() { }

    public static event Action? Changed;

    /// <summary>依赖检查：返回缺少的项（空 = 齐全）。</summary>
    public static async Task<List<string>> MissingDependenciesAsync()
    {
        var missing = new List<string>();
        var r = await ProcessRunner.PowerShellAsync(
            "$a = Get-AppxPackage -Name Microsoft.VCLibs.140.00 | ? { $_.Architecture -eq '" + Arch + "' -or $_.Architecture -eq 'X64' }; " +
            "$b = Get-AppxPackage -Name Microsoft.UI.Xaml.2.8 | ? { $_.Architecture -eq '" + Arch + "' -or $_.Architecture -eq 'X64' }; " +
            "'VCLIBS=' + (@($a | % { $_.Version.ToString() }) -join ','); 'XAML=' + (@($b | % { $_.Version.ToString() }) -join ',')", 60_000);
        if (!Regex.IsMatch(r.StdOut, @"VCLIBS=\d")) missing.Add("Microsoft.VCLibs.140.00");
        if (!Regex.IsMatch(r.StdOut, @"XAML=\d")) missing.Add("Microsoft.UI.Xaml.2.8");
        if (!VcRuntimeOk()) missing.Add("Visual C++ 2015-2022 运行库（14.40 或更新）");
        return missing;
    }

    /// <summary>TranslucentTB 需要较新的 VC++ 运行库（官方 issue #1148：旧版缺少 std::mutex 的改动会启动无响应）。</summary>
    public static bool VcRuntimeOk()
    {
        try
        {
            var f = Path.Combine(Environment.SystemDirectory, "msvcp140.dll");
            if (!File.Exists(f)) return false;
            var v = FileVersionInfo.GetVersionInfo(f);
            return v.FileMajorPart > 14 || (v.FileMajorPart == 14 && v.FileMinorPart >= 40);
        }
        catch { return false; }
    }

    /// <summary>从官方 appinstaller 里取出本机架构的依赖包地址（只接受 TranslucentTB 官方仓库的发布地址）。</summary>
    public static List<(string Name, string Url)> ParseAppInstallerDependencies(string xml, string arch)
    {
        var list = new List<(string, string)>();
        foreach (Match m in Regex.Matches(xml, "<Package\\s+([^>]*?)/>", RegexOptions.Singleline))
        {
            var attrs = m.Groups[1].Value;
            string A(string n) => Regex.Match(attrs, n + "=\"([^\"]*)\"").Groups[1].Value;
            if (!A("ProcessorArchitecture").Equals(arch, StringComparison.OrdinalIgnoreCase)) continue;
            var url = A("Uri");
            if (!GithubReleases.IsOfficialAssetUrl(url, Owner, Repo)) continue;
            list.Add((A("Name"), url));
        }
        return list;
    }

    /// <summary>下载、校验、解压并启动。返回结果说明。</summary>
    public static async Task<string> InstallAsync(Action<string> log, CancellationToken ct)
    {
        if (!Applicable) throw new FriendlyException("TranslucentTB 便携版只用于 Windows 11 22H2 及以后；本机可以直接使用本页的效果。");
        log("第 1/5 步：查询 TranslucentTB 官方 GitHub 最新正式版…");
        var rel = await GithubReleases.GetAsync(Owner, Repo, null, ct);
        if (rel.Prerelease) throw new FriendlyException("最新版本被标记为预发布，已停止（只安装正式版）。");
        log($"    {rel.Tag}：{rel.HtmlUrl}");
        var zipName = $"TranslucentTB-portable-{Arch}.zip";
        var zip = rel.Assets.FirstOrDefault(a => a.Name.Equals(zipName, StringComparison.OrdinalIgnoreCase))
                  ?? throw new FriendlyException($"{rel.Tag} 里没有便携版 {zipName}。官方目前可能只提供需要应用安装程序的版本，请打开官网查看。");
        if (zip.Sha256.Length != 64) throw new FriendlyException("GitHub 没有提供便携版的 SHA-256 摘要，无法校验，已停止。");
        if (!GithubReleases.IsOfficialAssetUrl(zip.Url, Owner, Repo)) throw new FriendlyException("下载地址不在官方仓库，已停止。");

        var cache = Path.Combine(AppInfo.CacheDir, "translucenttb", rel.Tag);
        log("第 2/5 步：检查并安装依赖…");
        var missing = await MissingDependenciesAsync();
        if (missing.Count == 0) log("    依赖齐全。");
        if (missing.Any(m => m.StartsWith("Microsoft.")))
        {
            var ai = rel.Assets.FirstOrDefault(a => a.Name.Equals("TranslucentTB.appinstaller", StringComparison.OrdinalIgnoreCase))
                     ?? throw new FriendlyException("官方发布里没有 TranslucentTB.appinstaller，无法确定依赖包地址。");
            var aiPath = await GithubReleases.DownloadAsync(ai, cache, log, ct);
            var deps = ParseAppInstallerDependencies(await File.ReadAllTextAsync(aiPath, ct), Arch);
            foreach (var need in missing.Where(m => m.StartsWith("Microsoft.")))
            {
                var dep = deps.FirstOrDefault(d => d.Name.Equals(need, StringComparison.OrdinalIgnoreCase));
                if (dep.Url == null) throw new FriendlyException($"官方 appinstaller 里没有 {need}（{Arch}）的下载地址。");
                // 地址形如 …/releases/download/{tag}/{file}：到那个版本的发布信息里取摘要
                var parts = dep.Url.Split('/');
                var tag = Uri.UnescapeDataString(parts[^2]);
                var file = Uri.UnescapeDataString(parts[^1]);
                var depRel = await GithubReleases.GetAsync(Owner, Repo, tag, ct);
                var asset = depRel.Assets.FirstOrDefault(a => a.Name.Equals(file, StringComparison.OrdinalIgnoreCase))
                            ?? throw new FriendlyException($"在官方 {tag} 发布里找不到 {file}。");
                if (asset.Sha256.Length != 64) throw new FriendlyException($"{file} 没有官方摘要，无法校验，已停止。");
                var p = await GithubReleases.DownloadAsync(asset, cache, log, ct);
                log($"> Add-AppxPackage {file}");
                var r = await ProcessRunner.PowerShellAsync($"try {{ Add-AppxPackage -Path '{p.Replace("'", "''")}' -ErrorAction Stop; 'OK' }} catch {{ if ($_.Exception.Message -match '0x80073D06') {{ 'OK（已有同版本或更高版本）' }} else {{ 'ERR:' + $_.Exception.Message }} }}", 300_000, null, ct);
                log("    " + r.StdOut.Trim());
                if (!r.StdOut.Contains("OK")) throw new FriendlyException($"安装依赖 {need} 失败：" + r.StdOut.Trim());
            }
        }
        if (missing.Any(m => m.StartsWith("Visual C++")))
        {
            var url = string.Format(VcRedistUrl, Arch);
            var file = Path.Combine(cache, $"vc_redist.{Arch}.exe");
            log($"下载 Visual C++ 运行库（微软官网 {url}）…");
            Directory.CreateDirectory(cache);
            await GithubReleases.FetchAsync(url, file, null, log, ct);
            var (ok, text) = await Authenticode.VerifyPublisherAsync(file, new[] { "Microsoft Corporation" }, ct);
            log("    " + text);
            if (!ok) { try { File.Delete(file); } catch { } throw new FriendlyException("VC++ 运行库安装包" + text); }
            log("> vc_redist /install /quiet /norestart");
            var vr = await ProcessRunner.RunAsync(file, "/install /quiet /norestart", 600_000);
            if (vr.ExitCode is not (0 or 1638 or 3010)) throw new FriendlyException($"安装 VC++ 运行库失败（退出码 {vr.ExitCode}）。");
        }

        log("第 3/5 步：下载并校验便携版…");
        var zipPath = await GithubReleases.DownloadAsync(zip, cache, log, ct);

        log($"第 4/5 步：解压到 {Dir}…");
        var existed = IsInstalled;
        await StopAsync();
        var settings = Path.Combine(Dir, "settings.json");
        var keep = File.Exists(settings) ? await File.ReadAllTextAsync(settings, ct) : null;
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        Directory.CreateDirectory(Dir);
        using (var z = ZipFile.OpenRead(zipPath))
        {
            var root = Path.GetFullPath(Dir) + Path.DirectorySeparatorChar;
            foreach (var e in z.Entries)
            {
                var rel2 = e.FullName.Replace('\\', '/');
                if (rel2.EndsWith('/')) continue;
                var target = Path.GetFullPath(Path.Combine(Dir, rel2));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new FriendlyException("压缩包里有异常路径，已停止。");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
            }
        }
        if (keep != null) await File.WriteAllTextAsync(settings, keep, ct);
        if (!IsInstalled) throw new FriendlyException("解压后没有找到 TranslucentTB.exe。");

        if (!existed)
            HistoryService.Add(new HistoryEntry
            {
                Kind = HistoryKind, Title = $"安装 TranslucentTB {rel.Tag}（便携版）", FromLabel = "未安装", ToLabel = "已安装到 " + Dir,
                Data = new() { ["tag"] = rel.Tag, ["source"] = rel.HtmlUrl },
            });

        log("第 5/5 步：启动 TranslucentTB…");
        await StartAsync();
        await Task.Delay(2500, ct);
        Shell.RunOnUi(() => Changed?.Invoke());
        if (!IsRunning)
            return $"已安装 TranslucentTB {rel.Tag}，但它没有保持运行。可能缺少依赖或被安全软件拦截；请点「启动」再试，或打开它的设置文件夹查看日志。";
        return $"TranslucentTB {rel.Tag} 已安装并运行（任务栏右下角有它的托盘图标，可在那里调整效果）。";
    }

    public static Task StartAsync()
    {
        if (!IsInstalled) throw new FriendlyException("还没有安装 TranslucentTB。");
        if (IsRunning) return Task.CompletedTask;
        // 本程序以管理员运行；TranslucentTB 用普通权限运行即可，通过资源管理器启动让它以当前用户的普通权限运行
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + ExePath + "\"") { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true, WorkingDirectory = Dir }); }
        return Task.CompletedTask;
    }

    public static async Task StopAsync()
    {
        foreach (var p in Process.GetProcessesByName("TranslucentTB"))
        {
            try
            {
                // 先让它正常退出（它退出时会把任务栏交回系统），不行再结束
                p.CloseMainWindow();
                if (!p.WaitForExit(1500)) { p.Kill(); p.WaitForExit(2000); }
            }
            catch { }
            finally { p.Dispose(); }
        }
        await Task.Delay(200);
        Shell.RunOnUi(() => Changed?.Invoke());
    }

    /// <summary>开机自启（当前用户 Run 键，记入操作历史可撤销）。</summary>
    public static Task SetAutoStartAsync(bool on) =>
        TweakEngine.RecordRegistryChangeAsync("TranslucentTB 开机自启", on ? "关闭" : "开启", on ? "开启" : "关闭",
            new[] { RegTarget.Values(RunKey, RunName) }, () => Task.Run(() =>
            {
                if (on) RegistryHelper.SetValue(RunKey, RunName, "\"" + ExePath + "\"", RegKind.String);
                else RegistryHelper.DeleteValue(RunKey, RunName);
            }));
}
