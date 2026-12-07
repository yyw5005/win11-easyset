using System.Security.Cryptography;
using System.Text.Json;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.11.0：读取 GitHub 发布（releases）信息并下载、校验发布文件。供 TranslucentTB、多下载源（开源软件官方 GitHub）共用。
/// • 只用 GitHub 官方接口 api.github.com 返回的 sha256 摘要（asset digest）校验；
/// • 可选「国内镜像加速」：先从公开镜像下载，校验摘要；不一致或失败就丢弃，改从 github.com 官方地址下载。镜像只是加速，判定以官方摘要为准。
/// • 没有摘要的文件由调用方决定是否改用数字签名校验（见 <see cref="Authenticode"/>），这里返回 Sha256 为空。
/// </summary>
public static class GithubReleases
{
    public sealed record Asset(string Name, long Size, string Sha256, string Url);
    public sealed record Release(string Owner, string Repo, string Tag, string HtmlUrl, bool Prerelease, List<Asset> Assets);

    /// <summary>公开的 GitHub 下载加速镜像（前缀拼接方式）。只用于下载，内容必须与官方摘要一致。</summary>
    public static readonly string[] Mirrors = { "https://ghfast.top/", "https://gh-proxy.com/" };

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(12), AutomaticDecompression = System.Net.DecompressionMethods.All })
        { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("YiWeiPCToolbox/" + AppInfo.VersionText.TrimStart('v'));
        return h;
    }

    private static readonly Dictionary<string, (DateTime At, Release R)> Cache = new();

    /// <summary>tag 为 null 表示 releases/latest（GitHub 只返回最新的正式版，不含预发布与草稿）。结果缓存 30 分钟。</summary>
    public static async Task<Release> GetAsync(string owner, string repo, string? tag, CancellationToken ct)
    {
        var key = $"{owner}/{repo}@{tag ?? "latest"}";
        lock (Cache) if (Cache.TryGetValue(key, out var c) && DateTime.Now - c.At < TimeSpan.FromMinutes(30)) return c.R;
        var url = tag == null
            ? $"https://api.github.com/repos/{owner}/{repo}/releases/latest"
            : $"https://api.github.com/repos/{owner}/{repo}/releases/tags/{Uri.EscapeDataString(tag)}";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        string json;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req, cts.Token);
            json = await resp.Content.ReadAsStringAsync(cts.Token);
            if ((int)resp.StatusCode is 403 or 429)
                throw new FriendlyException("GitHub 暂时拒绝查询（同一网络 1 小时内查询次数过多），请稍后再试。");
            if (!resp.IsSuccessStatusCode) throw new FriendlyException($"查询 {owner}/{repo} 的发布信息失败：HTTP {(int)resp.StatusCode}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FriendlyException("连接 GitHub（api.github.com）超时，当前网络可能无法访问 GitHub。");
        }
        catch (HttpRequestException e)
        {
            throw new FriendlyException("无法连接 GitHub：" + e.Message, e);
        }
        var r = Parse(owner, repo, json);
        lock (Cache) Cache[key] = (DateTime.Now, r);
        return r;
    }

    /// <summary>解析 GitHub 发布接口的 JSON（单元测试直接调用）。</summary>
    public static Release Parse(string owner, string repo, string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new FriendlyException($"GitHub 返回的不是发布信息（{owner}/{repo}），网络可能被代理或认证页拦截。"); }
        using var _ = doc;
        var root = doc.RootElement;
        var assets = new List<Asset>();
        if (root.TryGetProperty("assets", out var arr))
            foreach (var a in arr.EnumerateArray())
            {
                var digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
                var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : "";
                assets.Add(new Asset(a.GetProperty("name").GetString() ?? "", a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0, sha,
                    a.GetProperty("browser_download_url").GetString() ?? ""));
            }
        return new Release(owner, repo, root.GetProperty("tag_name").GetString() ?? "",
            root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "",
            root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True, assets);
    }

    /// <summary>下载地址必须是这个仓库自己的发布文件地址（防止被引到别处）。</summary>
    public static bool IsOfficialAssetUrl(string url, string owner, string repo) =>
        url.StartsWith($"https://github.com/{owner}/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 下载并按官方 sha256 校验；sha256 为空时只下载不校验（调用方必须再做数字签名校验）。
    /// useMirror：先试镜像，失败或不一致丢弃后回退官方。log 以「[ nn%]」开头的行可驱动进度条。
    /// </summary>
    public static async Task<string> DownloadAsync(Asset a, string dir, Action<string> log, CancellationToken ct, bool? useMirror = null)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, a.Name);
        if (a.Sha256.Length == 64 && File.Exists(path) && await Sha256FileAsync(path, ct) == a.Sha256)
        {
            log($"{a.Name} 已下载过，SHA-256 一致，直接使用。");
            return path;
        }
        var mirror = useMirror ?? AppSettings.Current.UseGithubMirror;
        if (mirror && a.Sha256.Length == 64)
        {
            foreach (var m in Mirrors)
            {
                try
                {
                    log($"通过加速镜像下载 {a.Name}（{new Uri(m).Host}，下载后按 GitHub 官方摘要校验）…");
                    await FetchAsync(m + a.Url, path + ".part", a, log, ct);
                    var got = await Sha256FileAsync(path + ".part", ct);
                    if (got == a.Sha256) { File.Move(path + ".part", path, true); log("镜像文件与官方摘要一致。"); return path; }
                    log($"镜像文件与官方摘要不一致（{got[..12]}… ≠ {a.Sha256[..12]}…），已丢弃，改用官方地址。");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e) { log($"镜像下载失败：{e.Message}，换下一个。"); }
                TryDelete(path + ".part");
            }
        }
        log($"从 GitHub 官方地址下载 {a.Name}（{Fmt(a.Size)}）…");
        await FetchAsync(a.Url, path + ".part", a, log, ct);
        if (a.Sha256.Length == 64)
        {
            var actual = await Sha256FileAsync(path + ".part", ct);
            log($"    官方 SHA-256：{a.Sha256}");
            log($"    实际 SHA-256：{actual}");
            if (actual != a.Sha256)
            {
                TryDelete(path + ".part");
                throw new FriendlyException($"{a.Name} 与 GitHub 官方 SHA-256 不一致，已删除，停止安装。");
            }
        }
        File.Move(path + ".part", path, true);
        return path;
    }

    /// <summary>按 URL 下载到文件（60 秒收不到数据视为超时）。</summary>
    public static async Task FetchAsync(string url, string file, Asset? a, Action<string> log, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (!resp.IsSuccessStatusCode) throw new FriendlyException($"下载失败：HTTP {(int)resp.StatusCode}");
            var total = resp.Content.Headers.ContentLength ?? a?.Size ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(stall.Token);
            await using var fs = File.Create(file);
            var buf = new byte[1 << 16];
            long got = 0; var last = -1;
            while (true)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                var n = await src.ReadAsync(buf, stall.Token);
                if (n <= 0) break;
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                got += n;
                var pct = total > 0 ? (int)(got * 100 / total) : 0;
                if (pct != last) { last = pct; log($"[{pct,3}%] {Fmt(got)} / {Fmt(total)}"); }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryDelete(file);
            throw new FriendlyException("下载超时（60 秒没有收到数据）。");
        }
        catch (HttpRequestException e)
        {
            TryDelete(file);
            throw new FriendlyException("无法下载：" + e.Message, e);
        }
    }

    public static async Task<string> Sha256FileAsync(string path, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
    }

    public static string Fmt(long b) => b <= 0 ? "未知大小" : b >= 1 << 20 ? $"{b / 1048576.0:0.0} MB" : $"{Math.Max(1, b / 1024)} KB";
    private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
}
