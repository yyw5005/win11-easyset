using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.7.1：给没有应用商店的系统（LTSC / IoT LTSC 等）安装微软官方 winget（应用安装程序）。
/// 步骤按微软文档「Using WinGet to Install Apps on Windows IoT Enterprise」
/// （learn.microsoft.com/windows/iot/iot-enterprise/deployment/install-winget-windows-iot，文档注明在 Win10 IoT Enterprise LTSC 2021 上测试）：
///   1) 先用 Add-AppxPackage 装依赖框架包；2) Add-AppxPackage 装 .msixbundle；3) Add-AppxProvisionedPackage -Online 配合 License1.xml 配置许可。
/// 之后按 winget 修复文档再执行一次 Add-AppxPackage -RegisterByFamilyName。
/// 文件只从 github.com/microsoft/winget-cli 的最新正式版（releases/latest，非预发布）下载，
/// 每个文件都用 GitHub 发布接口返回的 sha256 摘要校验，不一致立即删除并中止。本程序不内置任何安装包。
/// </summary>
public static class WingetInstaller
{
    public const int MinBuild = 17763; // Windows 10 1809
    public const string FamilyName = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    public const string HistoryKind = "winget_install";
    private const string Api = "https://api.github.com/repos/microsoft/winget-cli/releases/latest";

    public static bool IsSupported => SystemActions.OsBuild >= MinBuild;

    public static string UnsupportedText =>
        $"当前系统版本号 {SystemActions.OsBuild}，低于 Windows 10 1809（17763），微软官方 winget 不支持这个版本，无法安装。";

    public static string ArchName => RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        _ => "x64",
    };

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15), AutomaticDecompression = System.Net.DecompressionMethods.All })
        { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("YiWeiPCToolbox/" + AppInfo.VersionText.TrimStart('v'));
        return h;
    }

    // ───────────── 版本检测 ─────────────

    private static string? _cachedVersion;
    private static Task? _probe;

    /// <summary>最近一次读到的 winget 版本（未读到为 null）。</summary>
    public static string? CachedVersion => _cachedVersion;

    /// <summary>工具中心状态行用：后台读一次版本，读到后下次渲染显示。</summary>
    public static void EnsureVersionProbe()
    {
        if (_probe != null) return;
        _probe = Task.Run(async () => { try { await GetVersionAsync(); } catch { } });
    }

    /// <summary>运行 winget --version 读取真实版本号；找不到或运行失败返回 null。</summary>
    public static async Task<string?> GetVersionAsync()
    {
        // v1.11.0：统一用 WingetLocator 的实测结果
        var s = await WingetLocator.EnsureAsync();
        _cachedVersion = s.Ready ? s.Version : null;
        return _cachedVersion;
    }

    public static string StatusText()
    {
        var s = WingetLocator.Current;
        if (s.State == WingetState.Unknown) { EnsureVersionProbe(); return "正在检测 winget…"; }
        if (s.Ready) return $"本机已安装 winget，版本 {s.Version}";
        if (s.State is WingetState.NotRegistered or WingetState.Broken) return s.Title + "，可以「修复注册」";
        return IsSupported ? "本机未检测到 winget，可以安装" : $"系统版本号 {SystemActions.OsBuild} 低于 1809（17763），不支持";
    }

    /// <summary>把当前用户（以及登录桌面用户）的 WindowsApps 加入本进程 PATH，让刚注册的别名立即可用。</summary>
    public static Task AddWindowsAppsToPathAsync()
    {
        var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps");
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Split(';').Any(p => p.Trim().TrimEnd('\\').Equals(apps, StringComparison.OrdinalIgnoreCase)))
            Environment.SetEnvironmentVariable("PATH", path.TrimEnd(';') + ";" + apps);
        return Task.CompletedTask;
    }

    // ───────────── 发布信息 ─────────────

    public sealed record ReleaseAsset(string Name, long Size, string Sha256, string Url);
    public sealed record ReleaseInfo(string Tag, string HtmlUrl, ReleaseAsset Bundle, ReleaseAsset License, ReleaseAsset Dependencies)
    {
        public long TotalSize => Bundle.Size + License.Size + Dependencies.Size;
    }

    /// <summary>读取 microsoft/winget-cli 最新正式版的发布信息（releases/latest 只返回非预发布、非草稿的版本）。</summary>
    public static async Task<ReleaseInfo> GetLatestReleaseAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        string json;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Api);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req, cts.Token);
            json = await resp.Content.ReadAsStringAsync(cts.Token);
            if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
                throw new FriendlyException("GitHub 拒绝了查询（HTTP " + (int)resp.StatusCode + "，通常是同一网络在 1 小时内查询次数过多）。请过一段时间再试。");
            if (!resp.IsSuccessStatusCode)
                throw new FriendlyException($"查询 winget 最新版本失败：GitHub 返回 HTTP {(int)resp.StatusCode}。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FriendlyException("连接 GitHub（api.github.com）超时。当前网络可能无法访问 GitHub，请换个网络或稍后再试。");
        }
        catch (HttpRequestException e)
        {
            throw new FriendlyException("无法连接 GitHub（api.github.com）：" + e.Message + "。当前网络可能无法访问 GitHub，请换个网络或稍后再试。", e);
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
            throw new FriendlyException("GitHub 返回的最新版本被标记为预发布，已停止（只安装正式版）。");
        if (root.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True)
            throw new FriendlyException("GitHub 返回的是草稿版本，已停止。");
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var html = root.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? "" : "";
        var assets = new List<ReleaseAsset>();
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
            var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : "";
            assets.Add(new ReleaseAsset(name, a.GetProperty("size").GetInt64(), sha, a.GetProperty("browser_download_url").GetString() ?? ""));
        }
        ReleaseAsset Pick(Func<string, bool> match, string what)
        {
            var x = assets.FirstOrDefault(a => match(a.Name)) ?? throw new FriendlyException($"winget {tag} 的发布文件里找不到{what}，已停止。");
            if (x.Sha256.Length != 64) throw new FriendlyException($"GitHub 没有提供「{x.Name}」的 SHA-256 摘要，无法校验，已停止。");
            if (!x.Url.StartsWith("https://github.com/microsoft/winget-cli/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new FriendlyException($"「{x.Name}」的下载地址不在 microsoft/winget-cli 官方仓库，已停止。");
            return x;
        }
        var bundle = Pick(n => n.StartsWith("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase), "安装包（.msixbundle）");
        var lic = Pick(n => n.EndsWith("License1.xml", StringComparison.OrdinalIgnoreCase), "许可文件（License1.xml）");
        var deps = Pick(n => n.Equals("DesktopAppInstaller_Dependencies.zip", StringComparison.OrdinalIgnoreCase), "依赖包（DesktopAppInstaller_Dependencies.zip）");
        return new ReleaseInfo(tag, html, bundle, lic, deps);
    }

    // ───────────── 下载与校验 ─────────────

    private static async Task<string> DownloadVerifiedAsync(ReleaseAsset a, string dir, string step, Action<string> log, CancellationToken ct)
    {
        var path = Path.Combine(dir, a.Name);
        if (File.Exists(path) && new FileInfo(path).Length == a.Size && await Sha256Async(path, ct) == a.Sha256)
        {
            log($"{step} {a.Name} 已下载过，SHA-256 校验通过，跳过下载。");
            return path;
        }
        log($"{step} 正在下载 {a.Name}（{Fmt(a.Size)}）…");
        var tmp = path + ".part";
        try
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(TimeSpan.FromSeconds(30));
            using (var resp = await Http.GetAsync(a.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token))
            {
                if (!resp.IsSuccessStatusCode) throw new FriendlyException($"下载 {a.Name} 失败：GitHub 返回 HTTP {(int)resp.StatusCode}。");
                await using var src = await resp.Content.ReadAsStreamAsync(stall.Token);
                await using var fs = File.Create(tmp);
                var buf = new byte[1 << 16];
                long got = 0; var lastPct = -1;
                int n;
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(60)); // 60 秒没有收到数据视为超时
                    n = await src.ReadAsync(buf, stall.Token);
                    if (n <= 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    var pct = a.Size > 0 ? (int)(got * 100 / a.Size) : 0;
                    if (pct != lastPct) { lastPct = pct; log($"[{pct,3}%] 下载 {a.Name}  {Fmt(got)} / {Fmt(a.Size)}"); }
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryDelete(tmp);
            throw new FriendlyException($"下载 {a.Name} 超时（60 秒没有收到数据）。当前网络访问 GitHub 很慢或不通，请换个网络或稍后再试；已下载完成的文件会保留，下次不用重下。");
        }
        catch (HttpRequestException e)
        {
            TryDelete(tmp);
            throw new FriendlyException($"无法从 GitHub 下载 {a.Name}：{e.Message}。当前网络可能无法访问 github.com，请换个网络或稍后再试。", e);
        }
        catch { TryDelete(tmp); throw; }

        log($"{step} 正在校验 {a.Name} 的 SHA-256…");
        var actual = await Sha256Async(tmp, ct);
        log($"    官方：{a.Sha256}");
        log($"    实际：{actual}");
        if (actual != a.Sha256)
        {
            TryDelete(tmp);
            throw new FriendlyException($"{a.Name} 与 GitHub 官方 SHA-256 不一致，文件已删除，安装已中止。");
        }
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
        log($"{step} {a.Name} 校验通过。");
        return path;
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
    }

    // ───────────── 安装 ─────────────

    private static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>运行一段 PowerShell，脚本用 'OK' / 'SKIP:' / 'ERR:' 前缀报告结果；返回 (成功, 输出)。</summary>
    private static async Task<(bool Ok, string Text)> PsStepAsync(string script, Action<string> log, CancellationToken ct, int timeoutMs = 600_000)
    {
        var r = await ProcessRunner.PowerShellAsync(script, timeoutMs, null, ct);
        var text = r.Combined.Trim();
        foreach (var line in text.Split('\n')) if (line.Trim().Length > 0) log("    " + line.TrimEnd());
        var ok = text.Contains("OK", StringComparison.Ordinal) && !text.Contains("ERR:", StringComparison.Ordinal);
        return (ok, text);
    }

    private static string Errors(string text) =>
        string.Join("；", text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("ERR:")).Select(l => l[4..].Trim()).DefaultIfEmpty(ProcessRunner.Shorten(text)));

    private const string AddPkgFn = """
        function Add-Pkg($p) {
          try { Add-AppxPackage -Path $p -ErrorAction Stop; 'OK ' + [IO.Path]::GetFileName($p) }
          catch {
            $m = $_.Exception.Message
            if ($m -match '0x80073D06') { 'SKIP:已安装同版本或更高版本 ' + [IO.Path]::GetFileName($p) + '；OK' }
            else { 'ERR:' + [IO.Path]::GetFileName($p) + '：' + $m }
          }
        }
        """;

    /// <summary>
    /// 下载、校验并安装官方 winget。log 可在任意线程调用；以「[ nn%]」开头的行会驱动进度条。
    /// 返回装好后的 winget 版本说明。
    /// </summary>
    public static async Task<string> InstallAsync(Action<string> log, CancellationToken ct)
    {
        if (!IsSupported) throw new FriendlyException(UnsupportedText);

        log("第 1/6 步：查询微软官方 GitHub（github.com/microsoft/winget-cli）最新正式版…");
        var rel = await GetLatestReleaseAsync(ct);
        log($"    最新正式版 {rel.Tag}：{rel.HtmlUrl}");
        var arch = ArchName;
        log($"    本机架构：{arch}，系统版本号：{SystemActions.OsBuild}");

        var dir = Path.Combine(AppInfo.CacheDir, "winget", rel.Tag);
        Directory.CreateDirectory(dir);
        log($"第 2/6 步：下载并校验 3 个官方文件（共约 {Fmt(rel.TotalSize)}），保存在 {dir}");
        var lic = await DownloadVerifiedAsync(rel.License, dir, "  ·", log, ct);
        var depsZip = await DownloadVerifiedAsync(rel.Dependencies, dir, "  ·", log, ct);
        var bundle = await DownloadVerifiedAsync(rel.Bundle, dir, "  ·", log, ct);

        log($"第 3/6 步：从依赖包中取出 {arch} 架构的依赖…");
        var depDir = Path.Combine(dir, "deps-" + arch);
        if (Directory.Exists(depDir)) Directory.Delete(depDir, true);
        Directory.CreateDirectory(depDir);
        var deps = new List<string>();
        using (var z = ZipFile.OpenRead(depsZip))
        {
            foreach (var e in z.Entries)
            {
                var parts = e.FullName.Replace('\\', '/').Split('/');
                if (parts.Length != 2 || !parts[0].Equals(arch, StringComparison.OrdinalIgnoreCase)) continue;
                if (!(parts[1].EndsWith(".appx", StringComparison.OrdinalIgnoreCase) || parts[1].EndsWith(".msix", StringComparison.OrdinalIgnoreCase))) continue;
                var target = Path.Combine(depDir, Path.GetFileName(parts[1]));
                e.ExtractToFile(target, true);
                deps.Add(target);
                log("    " + Path.GetFileName(target));
            }
        }
        if (deps.Count == 0) throw new FriendlyException($"依赖包里没有 {arch} 架构的文件，无法安装。");
        // VCLibs 先装，其余随后（与文档「先 VCLibs，再 UI 框架」的顺序一致）
        deps = deps.OrderBy(p => Path.GetFileName(p).StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

        // 记录安装前状态，供撤销时说明
        var before = await ProcessRunner.PowerShellAsync(
            "$a=@(Get-AppxPackage -Name Microsoft.DesktopAppInstaller -ErrorAction SilentlyContinue | % { $_.Version.ToString() }) -join ',';" +
            "$p=@(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | ? { $_.DisplayName -eq 'Microsoft.DesktopAppInstaller' } | % { $_.Version }) -join ',';" +
            "'PKG=' + $a; 'PROV=' + $p", 120_000, null, ct);
        var prevPkg = System.Text.RegularExpressions.Regex.Match(before.StdOut, @"PKG=(.*)").Groups[1].Value.Trim();
        var prevProv = System.Text.RegularExpressions.Regex.Match(before.StdOut, @"PROV=(.*)").Groups[1].Value.Trim();
        if (prevPkg.Length > 0) log($"    安装前本机已有应用安装程序：{prevPkg}（winget 命令不可用）");

        log("第 4/6 步：安装依赖框架包（Add-AppxPackage）…");
        foreach (var d in deps)
        {
            log("> Add-AppxPackage -Path " + Path.GetFileName(d));
            var (ok, text) = await PsStepAsync(AddPkgFn + "\nAdd-Pkg " + Q(d), log, ct);
            if (!ok) throw new FriendlyException("安装依赖失败：" + Errors(text));
        }

        log("第 5/6 步：安装 winget（Add-AppxPackage）并配置许可（Add-AppxProvisionedPackage）…");
        log("> Add-AppxPackage -Path " + Path.GetFileName(bundle));
        var (bOk, bText) = await PsStepAsync(AddPkgFn + "\nAdd-Pkg " + Q(bundle), log, ct);
        if (!bOk) throw new FriendlyException("安装 winget 失败：" + Errors(bText));

        log($"> Add-AppxProvisionedPackage -Online -PackagePath {Path.GetFileName(bundle)} -LicensePath {Path.GetFileName(lic)}");
        var provScript = $"try {{ Add-AppxProvisionedPackage -Online -PackagePath {Q(bundle)} -LicensePath {Q(lic)} -ErrorAction Stop | Out-Null; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}";
        var (pOk, pText) = await PsStepAsync(provScript, log, ct);
        if (!pOk)
        {
            // 文档写法失败时，再带上依赖包路径试一次（Add-AppxProvisionedPackage 的官方参数）
            log("    按文档写法配置许可失败，带上依赖包路径（-DependencyPackagePath）再试一次…");
            var depList = string.Join(",", deps.Select(Q));
            var prov2 = $"try {{ Add-AppxProvisionedPackage -Online -PackagePath {Q(bundle)} -LicensePath {Q(lic)} -DependencyPackagePath @({depList}) -ErrorAction Stop | Out-Null; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}";
            var (p2Ok, p2Text) = await PsStepAsync(prov2, log, ct);
            if (!p2Ok) throw new FriendlyException("配置 winget 许可失败：" + Errors(pText) + "；重试：" + Errors(p2Text));
        }

        HistoryService.Add(new HistoryEntry
        {
            Kind = HistoryKind,
            Title = $"安装官方 winget（{rel.Tag}）",
            FromLabel = prevPkg.Length > 0 ? "已有应用安装程序 " + prevPkg + "（winget 不可用）" : "未安装",
            ToLabel = "已安装 winget " + rel.Tag,
            Data = new() { ["tag"] = rel.Tag, ["prevPkg"] = prevPkg, ["prevProv"] = prevProv, ["source"] = rel.HtmlUrl },
        });

        log("第 6/6 步：注册应用安装程序并重新检测 winget…");
        log("> Add-AppxPackage -RegisterByFamilyName -MainPackage " + FamilyName);
        var (rOk, rText) = await PsStepAsync($"try {{ Add-AppxPackage -RegisterByFamilyName -MainPackage {FamilyName} -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}", log, ct);
        if (!rOk) log("    注册步骤报错（安装已完成，继续检测）：" + Errors(rText));

        var version = await RedetectAsync(log, ct);
        if (version == null)
            throw new FriendlyException("安装命令都已执行完成，但还没有检测到 winget.exe（%LOCALAPPDATA%\\Microsoft\\WindowsApps\\winget.exe）。按微软文档的说法，可以先重新打开本程序，仍不行就重启电脑后再点「重新检测」。");
        Logger.Success($"已安装官方 winget {rel.Tag}，winget --version = {version}");
        return $"winget 安装完成，版本 {version}（来自微软官方 GitHub {rel.Tag}）。";
    }

    /// <summary>重新检测 winget：把 WindowsApps 加入本进程 PATH，等待应用执行别名出现（最多约 20 秒），每次都实测「winget --version」。</summary>
    public static async Task<string?> RedetectAsync(Action<string>? log, CancellationToken ct = default)
    {
        await AddWindowsAppsToPathAsync();
        WingetStatus st = WingetLocator.Current;
        for (var i = 0; i < 10; i++)
        {
            WingetService.ResetCache();
            st = await WingetLocator.DetectAsync();
            if (st.Ready) break;
            await Task.Delay(2000, ct);
        }
        // 只注册了预配包、当前用户没有注册：再按修复文档注册一次（v1.7.1 安装后仍提示「未检测到」的主要原因之一）
        if (!st.Ready && st.State is WingetState.NotRegistered or WingetState.Broken)
        {
            log?.Invoke("    检测到应用安装程序没有为当前用户注册，正在修复注册…");
            st = await WingetLocator.RepairRegistrationAsync(log);
        }
        _cachedVersion = st.Ready ? st.Version : null;
        log?.Invoke(st.Ready ? $"    已检测到 winget：{st.Path}，版本 {st.Version}（实际运行验证）" : "    暂未检测到可运行的 winget：" + st.Detail);
        return _cachedVersion;
    }

    // ───────────── 撤销 ─────────────

    static WingetInstaller()
    {
        HistoryService.RegisterUndo(HistoryKind, async e =>
        {
            const string script = """
                $pp = @(Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq 'Microsoft.DesktopAppInstaller' })
                foreach ($p in $pp) { try { Remove-AppxProvisionedPackage -Online -PackageName $p.PackageName -ErrorAction Stop | Out-Null; 'OK 已移除预配包 ' + $p.PackageName } catch { 'ERR:移除预配包失败：' + $_.Exception.Message } }
                $ap = @(Get-AppxPackage -Name Microsoft.DesktopAppInstaller)
                foreach ($a in $ap) { try { Remove-AppxPackage -Package $a.PackageFullName -ErrorAction Stop; 'OK 已移除 ' + $a.PackageFullName } catch { 'ERR:移除应用失败：' + $_.Exception.Message } }
                if ($pp.Count -eq 0 -and $ap.Count -eq 0) { 'OK 本机已没有应用安装程序' }
                """;
            var r = await ProcessRunner.PowerShellAsync(script, 600_000);
            var text = r.Combined.Trim();
            Logger.Info("撤销 winget 安装：" + text);
            WingetService.ResetCache();
            _cachedVersion = null;
            _ = WingetLocator.DetectAsync();
            if (text.Contains("ERR:")) throw new FriendlyException(Errors(text));
            if (!text.Contains("OK")) throw new FriendlyException("移除应用安装程序没有返回结果：" + ProcessRunner.Shorten(text));
        });
        HistoryService.RegisterUndoWarning(HistoryKind, e =>
            "撤销会移除应用安装程序（winget）：删除系统预配包（Remove-AppxProvisionedPackage）并为当前用户卸载（Remove-AppxPackage）。" +
            "移除后「装机必备」「软件更新」将无法使用。" +
            (e.Data.TryGetValue("prevPkg", out var p) && p.Length > 0 ? $"\n\n注意：安装前本机已有应用安装程序 {p}，撤销后它也会被移除。" : "") +
            "\n\n依赖框架包（VCLibs、Windows 应用运行时）可能被其他应用使用，不会移除。");
    }

    public static void EnsureRegistered() { }

    private static string Fmt(long b) => b >= 1 << 20 ? $"{b / 1048576.0:0.0} MB" : $"{Math.Max(1, b / 1024)} KB";
    private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
}
