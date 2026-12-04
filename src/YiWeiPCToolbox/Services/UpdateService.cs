using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Core;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox.Services;

public sealed record ReleaseAsset(string Name, string Url, long Size);

public sealed record ReleaseInfo(Version Version, string Tag, string Url, string Notes, bool IsNewer, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>
    /// 安装包：优先新文件名 YiWeiPCToolbox-v版本-win-x64.zip（v1.3.0 起），
    /// 其次旧文件名 Win11EasySet-v版本-win-x64.zip（v1.2.0 及更早，或兼容包）。
    /// </summary>
    public ReleaseAsset? Zip => PickZip();

    /// <summary>与所选安装包同名的校验文件（xxx.zip → xxx.sha256.txt），不会混用另一套文件名的校验文件。</summary>
    public ReleaseAsset? Sha => Zip is { } z
        ? Assets.FirstOrDefault(a => a.Name.Equals(z.Name[..^4] + ".sha256.txt", StringComparison.OrdinalIgnoreCase))
        : null;

    private static readonly string[] Prefixes = { AppInfo.AssetPrefix, AppInfo.LegacyName };

    private ReleaseAsset? PickZip()
    {
        foreach (var p in Prefixes)
        {
            var exact = Assets.FirstOrDefault(a => a.Name.Equals($"{p}-{Tag}-win-x64.zip", StringComparison.OrdinalIgnoreCase));
            if (exact != null && HasSha(exact)) return exact;
        }
        foreach (var p in Prefixes)
        {
            var any = Assets.FirstOrDefault(a => a.Name.StartsWith(p + "-", StringComparison.OrdinalIgnoreCase)
                                                 && a.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) && HasSha(a));
            if (any != null) return any;
        }
        // 没有配套校验文件时仍返回安装包（下载前会因缺少校验文件而拒绝自动安装，并提示去网页下载）
        return Prefixes.Select(p => Assets.FirstOrDefault(a => a.Name.StartsWith(p + "-", StringComparison.OrdinalIgnoreCase)
                                                               && a.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)))
                       .FirstOrDefault(a => a != null);
    }

    private bool HasSha(ReleaseAsset zip) =>
        Assets.Any(a => a.Name.Equals(zip.Name[..^4] + ".sha256.txt", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 自动更新：通过 GitHub Releases 接口检查新版本 → 下载 zip → 用 .sha256.txt 校验（不一致则拒绝安装）→ 解压 →
/// 生成一个小的 PowerShell 更新脚本：等本程序退出后替换 exe（保留 .bak 备份，替换失败自动还原）并重新启动。
/// </summary>
public static class UpdateService
{
    private static HttpClient Client(int timeoutSec)
    {
        // 明确开启自动跟随跳转：仓库在 GitHub 改名后，旧地址（含 API 地址）会 301 跳转到新地址
        var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.AssetPrefix, AppInfo.VersionText.TrimStart('v')));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public static async Task<ReleaseInfo> CheckAsync()
    {
        using var http = Client(15);
        HttpResponseMessage resp;
        try
        {
            resp = await http.GetAsync(AppInfo.LatestReleaseApi);
        }
        catch (TaskCanceledException)
        {
            throw new FriendlyException("连接 GitHub 超时，请检查网络后再试。");
        }
        catch (HttpRequestException)
        {
            throw new FriendlyException("无法连接 GitHub，请检查网络连接（部分网络环境可能无法访问 GitHub）。");
        }
        if (resp.StatusCode == HttpStatusCode.NotFound)
            throw new FriendlyException("仓库暂未发布任何版本。");
        if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            var reset = resp.Headers.TryGetValues("X-RateLimit-Reset", out var v) && long.TryParse(v.FirstOrDefault(), out var unix)
                ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("HH:mm") : null;
            throw new FriendlyException("GitHub 接口访问次数已达上限（未登录时每小时 60 次）" + (reset != null ? $"，请在 {reset} 之后再试。" : "，请稍后再试。"));
        }
        if (!resp.IsSuccessStatusCode)
            throw new FriendlyException($"GitHub 返回错误 {(int)resp.StatusCode}，请稍后再试。");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? AppInfo.ReleasesUrl : AppInfo.ReleasesUrl;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var a in arr.EnumerateArray())
                assets.Add(new ReleaseAsset(a.GetProperty("name").GetString() ?? "", a.GetProperty("browser_download_url").GetString() ?? "", a.TryGetProperty("size", out var s) ? s.GetInt64() : 0));
        var ver = ParseVersion(tag);
        var cur = AppInfo.Version;
        var isNewer = ver > new Version(cur.Major, cur.Minor, Math.Max(cur.Build, 0));
        return new ReleaseInfo(ver, tag, url, notes, isNewer, assets);
    }

    public static Version ParseVersion(string tag)
    {
        var s = tag.Trim().TrimStart('v', 'V');
        var dash = s.IndexOfAny(new[] { '-', '+' });
        if (dash > 0) s = s[..dash];
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);
    }

    /// <summary>启动后的静默检查：失败只写日志，不打扰用户。</summary>
    public static async Task BackgroundCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            var r = await CheckAsync();
            if (!r.IsNewer || r.Tag == AppSettings.Current.SkippedVersion) return;
            Logger.Info($"发现新版本 {r.Tag}");
            string? exe = null;
            if (AppSettings.Current.AutoDownloadUpdate)
            {
                try { exe = await DownloadAndVerifyAsync(r, null, CancellationToken.None); }
                catch (Exception e) { Logger.Warn("自动下载更新失败：" + e.Message); }
            }
            Shell.RunOnUi(() =>
            {
                if (Application.Current?.MainWindow is { IsVisible: true })
                    _ = PromptAsync(r, exe);
                else
                    Shell.Toast.Info("发现新版本", $"一维PC工具箱 {r.Tag} 已发布。");
            });
        }
        catch (Exception e)
        {
            Logger.Warn("自动检查更新失败：" + e.Message);
        }
    }

    /// <summary>显示更新对话框（更新说明 + 立即更新 / 跳过此版本 / 以后再说）。</summary>
    public static async Task PromptAsync(ReleaseInfo r, string? downloadedExe = null)
    {
        var notes = string.IsNullOrWhiteSpace(r.Notes) ? "（这个版本没有填写更新说明）" : r.Notes.Trim();
        var content = new StackPanel { MinWidth = 520, MaxWidth = 640 };
        content.Children.Add(new System.Windows.Controls.TextBlock { Text = $"当前版本 {AppInfo.VersionText}  →  新版本 {r.Tag}", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        content.Children.Add(new System.Windows.Controls.ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new System.Windows.Controls.TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap, LineHeight = 20 },
        });
        var status = new System.Windows.Controls.TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        status.Text = r.Zip == null ? "⚠ 这个版本没有找到安装包，只能前往网页下载。" :
            downloadedExe != null ? "安装包已下载并通过 SHA-256 校验。" : $"安装包：{r.Zip.Name}（{SystemInfoService.FormatBytes(r.Zip.Size)}），下载后会先校验 SHA-256。";
        content.Children.Add(status);

        var res = await Shell.Dialogs.ShowAsync($"发现新版本 {r.Tag}", content, r.Zip != null ? "立即更新" : "前往下载页", "以后再说", "跳过此版本");
        if (res == ContentDialogResult.Secondary)
        {
            AppSettings.Current.SkippedVersion = r.Tag;
            AppSettings.Current.Save();
            Shell.Toast.Info("检查更新", $"已跳过 {r.Tag}，有更新的版本时会再提醒。");
            return;
        }
        if (res != ContentDialogResult.Primary) return;
        if (r.Zip == null) { ProcessRunner.ShellOpen(r.Url); return; }
        await UpdateNowAsync(r, downloadedExe);
    }

    public static async Task UpdateNowAsync(ReleaseInfo r, string? downloadedExe = null)
    {
        try
        {
            if (downloadedExe == null)
            {
                Shell.Toast.Info("正在更新", "正在下载新版本，完成后会自动校验并重启程序…");
                var progress = new Progress<double>(p => Logger.Info($"下载更新：{p:0}%"));
                downloadedExe = await DownloadAndVerifyAsync(r, progress, CancellationToken.None);
            }
            if (!await Shell.Dialogs.ConfirmAsync("安装更新", $"新版本 {r.Tag} 已下载并通过校验。\n程序将关闭、替换为新版本后自动重新打开（旧版本会备份为 .bak）。", "立即重启并更新")) return;
            LaunchUpdater(downloadedExe);
        }
        catch (Exception e)
        {
            Shell.ShowError("更新失败", e);
        }
    }

    /// <summary>下载 zip 与校验文件，校验通过后解压，返回新 exe 路径。校验不一致时删除下载内容并抛出异常。</summary>
    public static async Task<string> DownloadAndVerifyAsync(ReleaseInfo r, IProgress<double>? progress, CancellationToken ct)
    {
        if (r.Zip == null) throw new FriendlyException("该版本没有可下载的安装包。");
        if (r.Sha == null) throw new FriendlyException("该版本缺少 SHA-256 校验文件，为安全起见拒绝自动安装，请前往网页手动下载。");
        var dir = Path.Combine(Path.GetTempPath(), AppInfo.AssetPrefix + "_update", r.Tag);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        using var http = Client(600);

        string shaText;
        try { shaText = await http.GetStringAsync(r.Sha.Url, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new FriendlyException("下载校验文件失败：" + e.Message); }
        var expected = ParseSha(shaText);
        if (!expected.TryGetValue(r.Zip.Name, out var zipHash)) throw new FriendlyException("校验文件中没有安装包的哈希值，拒绝安装。");

        var zipPath = Path.Combine(dir, r.Zip.Name);
        using (var resp = await http.GetAsync(r.Zip.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!resp.IsSuccessStatusCode) throw new FriendlyException($"下载安装包失败：GitHub 返回 {(int)resp.StatusCode}");
            var total = resp.Content.Headers.ContentLength ?? r.Zip.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zipPath);
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report(done * 100.0 / total);
            }
        }

        var actual = await HashAsync(zipPath);
        if (!actual.Equals(zipHash, StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(dir, true); } catch { }
            Logger.Error($"更新包校验失败：期望 {zipHash}，实际 {actual}");
            throw new FriendlyException("安装包 SHA-256 校验不一致，可能下载不完整或被篡改，已拒绝安装。");
        }

        var extract = Path.Combine(dir, "files");
        ZipFile.ExtractToDirectory(zipPath, extract, true);
        // 程序文件名：新包里是 YiWeiPCToolbox.exe，旧包 / 兼容包里是 Win11EasySet.exe，两种都接受。
        // 下载的新程序会覆盖「当前正在运行的文件」，文件名保持当前的不变（改名由启动时的改名提示完成）。
        var exe = new[] { AppInfo.ExeName, AppInfo.LegacyExeName }
                      .Select(n => Directory.GetFiles(extract, n, SearchOption.AllDirectories).FirstOrDefault())
                      .FirstOrDefault(f => f != null)
                  ?? throw new FriendlyException("安装包中没有找到程序文件。");
        if (expected.TryGetValue(Path.GetFileName(exe), out var exeHash) && !(await HashAsync(exe)).Equals(exeHash, StringComparison.OrdinalIgnoreCase))
            throw new FriendlyException("程序文件 SHA-256 校验不一致，已拒绝安装。");
        Logger.Success($"新版本 {r.Tag} 已下载并通过 SHA-256 校验");
        return exe;
    }

    private static Dictionary<string, string> ParseSha(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length == 64) d[parts[^1]] = parts[0];
        }
        return d;
    }

    private static async Task<string> HashAsync(string file)
    {
        await using var fs = File.OpenRead(file);
        using var sha = SHA256.Create();
        return Convert.ToHexString(await sha.ComputeHashAsync(fs));
    }

    /// <summary>生成并启动更新脚本，然后退出本程序。</summary>
    public static void LaunchUpdater(string newExe)
    {
        var current = Environment.ProcessPath ?? throw new FriendlyException("无法确定当前程序路径。");
        var log = Path.Combine(AppInfo.LogDir, "update.log");
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $log = {{Q(log)}}
            function L($m) { Add-Content -Path $log -Value ("[" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + "] " + $m) -Encoding UTF8 }
            $src = {{Q(newExe)}}; $dst = {{Q(current)}}; $bak = $dst + '.bak'
            L "开始更新：等待旧版本退出（PID {{Environment.ProcessId}}）"
            try { Wait-Process -Id {{Environment.ProcessId}} -Timeout 60 -ErrorAction SilentlyContinue } catch {}
            Start-Sleep -Milliseconds 600
            $ok = $false
            for ($i = 0; $i -lt 20 -and -not $ok; $i++) {
              try { Copy-Item -LiteralPath $dst -Destination $bak -Force; Copy-Item -LiteralPath $src -Destination $dst -Force; $ok = $true }
              catch { L ("替换失败，重试：" + $_.Exception.Message); Start-Sleep -Milliseconds 500 }
            }
            if ($ok) { L "替换成功，旧版本已备份为 .bak" }
            else {
              L "替换失败，正在还原旧版本"
              if (Test-Path -LiteralPath $bak) { try { Copy-Item -LiteralPath $bak -Destination $dst -Force } catch { L ("还原失败：" + $_.Exception.Message) } }
            }
            Start-Process -FilePath $dst
            """;
        var file = Path.Combine(Path.GetTempPath(), $"{AppInfo.AssetPrefix}_update_{Guid.NewGuid():N}.ps1");
        File.WriteAllText(file, script, new UTF8Encoding(true));
        var ps = Path.Combine(ProcessRunner.System32, "WindowsPowerShell", "v1.0", "powershell.exe");
        Process.Start(new ProcessStartInfo(ps, $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{file}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        Logger.Info("已启动更新程序，正在退出以完成替换");
        App.ExitApp();
    }
}
