using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

/// <summary>壁纸来源。</summary>
public enum WallpaperSource { Bing, Wallhaven, Picsum, Generated, Spotlight, Local }

/// <summary>可保存到收藏 / 历史的壁纸记录（只保存链接与署名，不保存图片本身）。</summary>
public sealed class WallpaperRecord
{
    public string Key { get; set; } = "";
    public WallpaperSource Source { get; set; }
    public string Title { get; set; } = "";
    public string Credit { get; set; } = "";
    public string ThumbUrl { get; set; } = "";
    public string FullUrl { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Palette { get; set; }
    public int Style { get; set; }
    public DateTime Time { get; set; }
}

public sealed partial class WallpaperItem : ObservableObject
{
    public required WallpaperRecord Record { get; init; }

    [ObservableProperty] private ImageSource? _thumb;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _thumbFailed;
    public string ThumbError { get; set; } = "";

    public string Title => Record.Title;
    public string Credit => Record.Credit;
    public string SourceText => Record.Source switch
    {
        WallpaperSource.Bing => "必应每日一图",
        WallpaperSource.Wallhaven => "Wallhaven",
        WallpaperSource.Picsum => "Unsplash（经 Picsum）",
        WallpaperSource.Spotlight => "Windows 聚焦",
        WallpaperSource.Local => "Windows 自带（本机）",
        _ => "本机生成 · 原创",
    };
    public string ResolutionText => Record.Width > 0 ? $"{Record.Width}×{Record.Height}" : "";
    public bool Is4K => Record.Width >= 3840 && Record.Height >= 2160 || Record.Height >= 3840 && Record.Width >= 2160;
    public string BadgeText => Record.Width >= 5120 ? "5K+" : Is4K ? "4K" : Record.Width > 0 ? "高清" : "";
}

/// <summary>一次获取的结果：Source 写明实际使用的来源；Notice 不为空时表示主来源失败、已自动换成备用来源（含原因）。</summary>
public sealed record WallpaperFetchResult(List<WallpaperRecord> Items, bool HasMore, string Source, string? Notice = null);

/// <summary>壁纸分类：在界面中按顺序显示。</summary>
public sealed record WallpaperCategory(string Key, string Title, string Hint);

/// <summary>
/// 壁纸：运行时从公开接口获取（不内置任何受版权保护的图片），支持预览、设为桌面 / 锁屏、下载、收藏、历史、每日自动更换。
/// 来源：
/// • 必应每日一图：https://www.bing.com/HPImageArchive.aspx（UHD 原图 3840×2160，含版权署名）。
/// • Wallhaven：https://wallhaven.cc/api/v1/search（无需密钥；只请求「安全（SFW）」与「常规」分类，最低 3840×2160）。
/// • Picsum：https://picsum.photos/v2/list（Unsplash 授权的摄影作品，含作者署名）。
/// • 原创渐变（v1.11.0 前叫「Mac 风格」）：本机生成的原创渐变壁纸。苹果壁纸受版权保护，没有可合规使用的公开图源，所以不提供。
/// </summary>
public static class WallpaperService
{
    public static readonly WallpaperCategory[] Categories =
    {
        new("local", "Windows 自带", "本机 C:\\Windows\\Web 里的系统壁纸，不需要联网，即时显示"),
        new("bing", "每日一图", "必应每日精选（cn.bing.com 国内直连），最近 15 天，均为 4K 原图"),
        new("spotlight", "Windows 聚焦", "微软锁屏聚焦图片（国内可直连），4K 横图"),
        new("landscape", "风景", "Wallhaven · 风景"),
        new("city", "城市", "Wallhaven · 城市"),
        new("space", "星空宇宙", "Wallhaven · 星空与宇宙"),
        new("minimalism", "极简", "Wallhaven · 极简"),
        new("abstract", "抽象", "Wallhaven · 抽象"),
        new("animals", "动物", "Wallhaven · 动物"),
        new("nature", "自然", "Wallhaven · 自然"),
        new("mac", "原创渐变", "本程序在本机生成的原创渐变壁纸，不需要联网，可自由使用"),
        new("photo", "摄影精选", "Unsplash 摄影作品（经 Picsum 提供，原图 4K 以上）"),
        new("fav", "我的收藏", "收藏的壁纸"),
        new("history", "历史记录", "最近设置或下载过的壁纸"),
    };

    private static readonly HttpClient Http = CreateHttp();

    /// <summary>列表接口超时：12 秒。中国大陆网络下 Wallhaven / Picsum 可能很慢或无法访问，超时后自动换备用来源。</summary>
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);
    /// <summary>单张缩略图超时：15 秒，超时只影响这一张（显示占位），不影响整页。</summary>
    private static readonly TimeSpan ThumbTimeout = TimeSpan.FromSeconds(15);
    /// <summary>下载原图时，连续 30 秒收不到数据视为卡住。</summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private static HttpClient CreateHttp()
    {
        // 每个请求自己控制超时（见上面三个常量）；连接阶段最多等 8 秒
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), AutomaticDecompression = System.Net.DecompressionMethods.All };
        var h = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("YiWeiPCToolbox", AppInfo.VersionText.TrimStart('v')));
        return h;
    }

    public static string DownloadDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "一维PC工具箱壁纸");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    private static string ThumbDir => Path.Combine(AppInfo.CacheDir, "wallpaper-thumbs");

    // ───────────────────────── 获取列表 ─────────────────────────

    /// <summary>
    /// 获取某个分类的一页壁纸。主来源失败（超时、无法连接、服务器错误）时自动降级到国内可访问的来源（必应 cn.bing.com / Windows 聚焦），
    /// 并在结果里写明实际来源和失败原因。不会无限等待。
    /// </summary>
    public static async Task<WallpaperFetchResult> FetchAsync(string category, int page, CancellationToken ct)
    {
        switch (category)
        {
            case "bing":
                return await Cached("bing", 1, async () => new WallpaperFetchResult(await FetchBingAsync(ct), false, "必应每日一图（" + BingHostUsed + "）"));
            case "mac":
                return new(GeneratedList(), false, "本机生成（原创渐变）");
            case "local":
                return new(await Task.Run(LocalList, ct), false, "本机 C:\\Windows\\Web");
            case "spotlight":
                return await Cached("spotlight", 1, async () => new WallpaperFetchResult(await FetchSpotlightAsync(ct), false, "Windows 聚焦"));
            case "fav":
                return new(Store.Favorites.ToList(), false, "我的收藏");
            case "history":
                return new(Store.History.ToList(), false, "历史记录");
            case "photo":
                try
                {
                    return await Cached("photo", page, async () =>
                    {
                        var (items, more) = await FetchPicsumAsync(page, ct);
                        return new WallpaperFetchResult(items, more, "Unsplash（经 Picsum）");
                    });
                }
                catch (FriendlyException e) when (!ct.IsCancellationRequested)
                {
                    if (page > 1) throw;
                    return await FallbackAsync("Picsum（Unsplash）", e.Message, ct);
                }
            default:
                try
                {
                    return await Cached(category, page, async () =>
                    {
                        var (items, more) = await FetchWallhavenAsync(category, page, ct);
                        return new WallpaperFetchResult(items, more, "Wallhaven");
                    });
                }
                catch (FriendlyException e) when (!ct.IsCancellationRequested)
                {
                    if (page > 1) throw;
                    return await FallbackAsync("Wallhaven", e.Message, ct);
                }
        }
    }

    // ───────────────────────── 列表缓存（v1.5.1） ─────────────────────────
    // 成功获取的列表在内存和磁盘各缓存 6 小时：再次打开同一分类时立即显示，不再等网络。

    private static readonly Dictionary<string, (DateTime At, WallpaperFetchResult R)> ListCache = new();
    private static readonly TimeSpan ListTtl = TimeSpan.FromHours(6);
    private static string ListCacheDir => Path.Combine(AppInfo.CacheDir, "wallpaper-lists");

    private sealed record CacheFile(DateTime At, List<WallpaperRecord> Items, bool HasMore, string Source);

    private static async Task<WallpaperFetchResult> Cached(string category, int page, Func<Task<WallpaperFetchResult>> fetch)
    {
        var key = $"{category}-{page}";
        lock (ListCache)
            if (ListCache.TryGetValue(key, out var m) && DateTime.Now - m.At < ListTtl) return m.R;
        var file = Path.Combine(ListCacheDir, key + ".json");
        try
        {
            if (File.Exists(file))
            {
                var c = JsonSerializer.Deserialize<CacheFile>(await File.ReadAllTextAsync(file));
                if (c != null && DateTime.Now - c.At < ListTtl && c.Items.Count > 0)
                {
                    var r0 = new WallpaperFetchResult(c.Items, c.HasMore, c.Source + "（缓存）");
                    lock (ListCache) ListCache[key] = (c.At, r0);
                    return r0;
                }
            }
        }
        catch { /* 缓存损坏就重新获取 */ }
        var r = await fetch();
        if (r.Items.Count > 0 && r.Notice == null)
        {
            lock (ListCache) ListCache[key] = (DateTime.Now, r);
            try
            {
                Directory.CreateDirectory(ListCacheDir);
                await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new CacheFile(DateTime.Now, r.Items, r.HasMore, r.Source)));
            }
            catch { }
        }
        return r;
    }

    /// <summary>
    /// Windows 自带壁纸：C:\Windows\Web 下的 Wallpaper、4K\Wallpaper、Screen、touchkeyboard（只读本机文件，零网络）。
    /// 4K 文件夹里同一张图有多个分辨率版本，只保留分辨率最高的一张。
    /// </summary>
    public static List<WallpaperRecord> LocalList()
    {
        var web = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web");
        var list = new List<WallpaperRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sub in new[] { "Wallpaper", "4K", "Screen", "touchkeyboard" })
        {
            var dir = Path.Combine(web, sub);
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToList(); }
            catch { continue; }
            foreach (var f in files)
            {
                int w = 0, h = 0;
                try
                {
                    using var fs = File.OpenRead(f);
                    var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    w = frame.PixelWidth; h = frame.PixelHeight;
                }
                catch { }
                if (w > 0 && w < 1024 && h < 1024) continue; // 跳过图标、小图
                var name = Path.GetFileNameWithoutExtension(f);
                var folder = Path.GetFileName(Path.GetDirectoryName(f)) ?? "";
                // 4K 文件夹：img0_3840x2160.jpg 这类，按「目录 + 去掉分辨率的名字」去重，保留最大的
                var baseName = System.Text.RegularExpressions.Regex.Replace(name, @"_\d+x\d+$", "");
                var group = (sub == "4K" ? "4K:" : sub + ":") + folder + "/" + baseName;
                var existing = list.FindIndex(x => x.Key == "local:" + group);
                if (existing >= 0)
                {
                    if (w * h > list[existing].Width * list[existing].Height) list[existing].FullUrl = list[existing].ThumbUrl = f;
                    if (w * h > list[existing].Width * list[existing].Height) { list[existing].Width = w; list[existing].Height = h; }
                    continue;
                }
                if (!seen.Add(f)) continue;
                list.Add(new WallpaperRecord
                {
                    Key = "local:" + group, Source = WallpaperSource.Local,
                    Title = sub switch { "Screen" => "锁屏 · ", "touchkeyboard" => "触摸键盘 · ", _ => folder.Length > 0 && folder != sub ? folder + " · " : "" } + baseName,
                    Credit = "Windows 自带壁纸（版权归微软）", FullUrl = f, ThumbUrl = f, PageUrl = "", Width = w, Height = h,
                });
            }
        }
        return list;
    }

    /// <summary>备用来源：Windows 聚焦（微软 CDN）+ 必应每日一图，两者在中国大陆通常都能访问。备用来源不区分分类。</summary>
    private static async Task<WallpaperFetchResult> FallbackAsync(string primary, string reason, CancellationToken ct)
    {
        Logger.Warn($"壁纸来源 {primary} 不可用（{reason}），改用备用来源");
        var list = new List<WallpaperRecord>();
        var errors = new List<string>();
        try { list.AddRange(await FetchSpotlightAsync(ct)); } catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { errors.Add("Windows 聚焦：" + e.Message); }
        try { list.AddRange(await FetchBingAsync(ct)); } catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { errors.Add("必应：" + e.Message); }
        if (list.Count == 0)
            throw new FriendlyException($"{primary} 无法访问（{reason}），备用来源也失败了：{string.Join("；", errors)}");
        return new(list, false, "Windows 聚焦 + 必应（备用）",
            $"{primary} 暂时无法访问（{reason}），已自动改用国内可访问的备用来源：Windows 聚焦与必应每日一图（备用来源不区分分类）。");
    }

    /// <summary>国外来源（Wallhaven、Picsum）在国内常常很慢：只等 6 秒就换国内可访问的备用来源（v1.5.1）。</summary>
    private static readonly TimeSpan ForeignApiTimeout = TimeSpan.FromSeconds(6);

    private static async Task<string> GetStringAsync(string url, CancellationToken ct, TimeSpan? timeout = null)
    {
        var limit = timeout ?? ApiTimeout;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        try
        {
            using var resp = await Http.GetAsync(url, cts.Token);
            if ((int)resp.StatusCode == 429) throw new FriendlyException("请求太频繁（该网站限制每分钟 45 次），请稍等一分钟再试。");
            if (!resp.IsSuccessStatusCode) throw new FriendlyException($"服务器返回错误 {(int)resp.StatusCode}");
            return await resp.Content.ReadAsStringAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FriendlyException($"连接超时（超过 {limit.TotalSeconds:0} 秒）");
        }
        catch (HttpRequestException e)
        {
            throw new FriendlyException("无法连接：" + (e.InnerException?.Message ?? e.Message));
        }
        catch (JsonException)
        {
            throw new FriendlyException("服务器返回的数据格式不对");
        }
    }

    private static string _bingHost = "cn.bing.com";
    /// <summary>必应接口实际使用的域名：先试 cn.bing.com（国内），失败再试 www.bing.com。</summary>
    public static string BingHostUsed => _bingHost;

    public static async Task<List<WallpaperRecord>> FetchBingAsync(CancellationToken ct, int count = 15)
    {
        var list = new List<WallpaperRecord>();
        var seen = new HashSet<string>();
        foreach (var idx in new[] { 0, 7 })
        {
            if (list.Count >= count) break;
            string json;
            try { json = await GetStringAsync($"https://{_bingHost}/HPImageArchive.aspx?format=js&idx={idx}&n=8&mkt=zh-CN", ct); }
            catch (FriendlyException) when (list.Count == 0)
            {
                _bingHost = _bingHost == "cn.bing.com" ? "www.bing.com" : "cn.bing.com";
                json = await GetStringAsync($"https://{_bingHost}/HPImageArchive.aspx?format=js&idx={idx}&n=8&mkt=zh-CN", ct);
            }
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.GetProperty("images").EnumerateArray())
            {
                var urlbase = e.TryGetProperty("urlbase", out var ub) ? ub.GetString() ?? "" : "";
                if (urlbase.Length == 0 || !seen.Add(urlbase)) continue;
                var date = e.TryGetProperty("startdate", out var sd) ? sd.GetString() ?? "" : "";
                var title = e.TryGetProperty("title", out var tt) ? tt.GetString() ?? "" : "";
                var copyright = e.TryGetProperty("copyright", out var cr) ? cr.GetString() ?? "" : "";
                var link = e.TryGetProperty("copyrightlink", out var cl) ? cl.GetString() ?? "" : "";
                var full = $"https://{_bingHost}" + urlbase + "_UHD.jpg";
                list.Add(new WallpaperRecord
                {
                    Key = "bing:" + urlbase, Source = WallpaperSource.Bing,
                    Title = (date.Length == 8 ? $"{date[4..6]}月{date[6..]}日 · " : "") + (title.Length > 0 ? title : "必应每日一图"),
                    Credit = copyright, FullUrl = full, ThumbUrl = full + "&w=480&h=270&c=1",
                    PageUrl = link.StartsWith("http") ? link : "https://cn.bing.com/", Width = 3840, Height = 2160,
                });
                if (list.Count >= count) break;
            }
        }
        return list;
    }

    /// <summary>Windows 聚焦（锁屏图片）公开接口：每次返回几张 3840×2160 横图，含标题与版权署名。</summary>
    public static async Task<List<WallpaperRecord>> FetchSpotlightAsync(CancellationToken ct)
    {
        var list = new List<WallpaperRecord>();
        var seen = new HashSet<string>();
        for (var round = 0; round < 3 && list.Count < 10; round++)
        {
            var json = await GetStringAsync("https://fd.api.iris.microsoft.com/v4/api/selection?placement=88000820&bcnt=4&country=CN&locale=zh-CN&fmt=json", ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("batchrsp", out var br) || !br.TryGetProperty("items", out var items)) break;
            foreach (var it in items.EnumerateArray())
            {
                var inner = it.TryGetProperty("item", out var s0) ? s0.GetString() : null;
                if (string.IsNullOrEmpty(inner)) continue;
                using var idoc = JsonDocument.Parse(inner);
                if (!idoc.RootElement.TryGetProperty("ad", out var ad)) continue;
                var url = ad.TryGetProperty("landscapeImage", out var li) && li.TryGetProperty("asset", out var la) ? la.GetString() ?? "" : "";
                if (url.Length == 0 || !seen.Add(url)) continue;
                var title = ad.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                var credit = ad.TryGetProperty("iconHoverText", out var ih) ? (ih.GetString() ?? "").Replace("\r\n", "\n").Split('\n').Skip(1).FirstOrDefault() ?? "" : "";
                var link = ad.TryGetProperty("ctaUri", out var cu) ? cu.GetString() ?? "" : "";
                list.Add(new WallpaperRecord
                {
                    Key = "spot:" + Hash(url), Source = WallpaperSource.Spotlight, Title = title.Length > 0 ? title : "Windows 聚焦",
                    Credit = credit.Length > 0 ? credit : "Windows 聚焦（版权归原作者）", FullUrl = url, ThumbUrl = url,
                    PageUrl = link.StartsWith("http") ? link : "", Width = 3840, Height = 2160,
                });
            }
        }
        return list;
    }

    private static async Task<(List<WallpaperRecord>, bool)> FetchWallhavenAsync(string query, int page, CancellationToken ct)
    {
        // categories=100：只要「常规」分类；purity=100：只要「安全（SFW）」内容
        var url = $"https://wallhaven.cc/api/v1/search?q={Uri.EscapeDataString(query)}&categories=100&purity=100&atleast=3840x2160&ratios=landscape&sorting=toplist&topRange=1y&page={page}";
        var json = await GetStringAsync(url, ct, ForeignApiTimeout);
        using var doc = JsonDocument.Parse(json);
        var list = new List<WallpaperRecord>();
        foreach (var e in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            if (e.TryGetProperty("purity", out var pu) && pu.GetString() != "sfw") continue;
            var id = e.GetProperty("id").GetString() ?? "";
            var src = e.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "";
            string? host = null;
            if (Uri.TryCreate(src, UriKind.Absolute, out var su)) host = su.Host.Replace("www.", "");
            list.Add(new WallpaperRecord
            {
                Key = "wh:" + id, Source = WallpaperSource.Wallhaven, Title = "Wallhaven #" + id,
                Credit = host != null ? $"用户上传 · 原始出处 {host}（版权归原作者）" : "用户上传（版权归原作者）",
                FullUrl = e.GetProperty("path").GetString() ?? "",
                ThumbUrl = e.GetProperty("thumbs").GetProperty("large").GetString() ?? "",
                PageUrl = e.GetProperty("url").GetString() ?? "",
                Width = e.TryGetProperty("dimension_x", out var dx) ? dx.GetInt32() : 0,
                Height = e.TryGetProperty("dimension_y", out var dy) ? dy.GetInt32() : 0,
            });
        }
        var meta = doc.RootElement.GetProperty("meta");
        var last = meta.TryGetProperty("last_page", out var lp) ? lp.GetInt32() : page;
        return (list, page < last);
    }

    private static async Task<(List<WallpaperRecord>, bool)> FetchPicsumAsync(int page, CancellationToken ct)
    {
        var json = await GetStringAsync($"https://picsum.photos/v2/list?page={page}&limit=60", ct, ForeignApiTimeout);
        using var doc = JsonDocument.Parse(json);
        var list = new List<WallpaperRecord>();
        var count = 0;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            count++;
            var w = e.GetProperty("width").GetInt32();
            var h = e.GetProperty("height").GetInt32();
            if (w < 3840 || h < 2160 || w < h) continue; // 只要横向且原图不低于 4K 的
            var id = e.GetProperty("id").GetString() ?? "";
            list.Add(new WallpaperRecord
            {
                Key = "picsum:" + id, Source = WallpaperSource.Picsum, Title = "摄影作品 #" + id,
                Credit = "摄影：" + (e.GetProperty("author").GetString() ?? "未知") + "（Unsplash 授权）",
                FullUrl = $"https://picsum.photos/id/{id}/3840/2160", ThumbUrl = $"https://picsum.photos/id/{id}/480/270",
                PageUrl = e.GetProperty("url").GetString() ?? "", Width = 3840, Height = 2160,
            });
        }
        return (list, count >= 60);
    }

    public static List<WallpaperRecord> GeneratedList()
    {
        var list = new List<WallpaperRecord>();
        var (w, h) = TargetSize();
        for (var p = 0; p < GradientWallpaperGenerator.Palettes.Length; p++)
            for (var s = 0; s < GradientWallpaperGenerator.Styles.Length; s++)
                list.Add(new WallpaperRecord
                {
                    Key = $"gen:{p}:{s}", Source = WallpaperSource.Generated, Title = GradientWallpaperGenerator.NameOf(p, s),
                    Credit = "一维PC工具箱原创生成 · 可自由使用", Palette = p, Style = s, Width = w, Height = h,
                });
        return list;
    }

    /// <summary>生成壁纸的分辨率：至少 3840×2160；主显示器更大时按主显示器分辨率。</summary>
    public static (int W, int H) TargetSize()
    {
        int w = 3840, h = 2160;
        try
        {
            // WPF 程序默认感知系统 DPI，这里得到的是主显示器的实际像素
            var sw = GetSystemMetrics(0);
            var sh = GetSystemMetrics(1);
            if (sw > w && sh > 0) { w = sw; h = sh; }
        }
        catch { }
        return (w, h);
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    // ───────────────────────── 缩略图 ─────────────────────────

    private static readonly SemaphoreSlim ThumbGate = new(8);

    /// <summary>加载缩略图（先查本地缓存）。生成类壁纸直接在本机渲染小图。</summary>
    public static async Task LoadThumbAsync(WallpaperItem item, CancellationToken ct)
    {
        if (item.Thumb != null) return;
        await ThumbGate.WaitAsync(ct);
        try
        {
            if (item.Record.Source == WallpaperSource.Generated)
            {
                var pal = item.Record.Palette; var sty = item.Record.Style;
                var px = await Task.Run(() => GradientWallpaperGenerator.Render(pal, sty, 480, 270), ct);
                var bmp = BitmapSource.Create(480, 270, 96, 96, PixelFormats.Bgra32, null, px, 480 * 4);
                bmp.Freeze();
                item.Thumb = bmp;
                return;
            }
            if (item.Record.Source == WallpaperSource.Local)
            {
                var local = item.Record.ThumbUrl;
                item.Thumb = await Task.Run(() => LoadBitmap(local, 480), ct);
                return;
            }
            Directory.CreateDirectory(ThumbDir);
            var file = Path.Combine(ThumbDir, Hash(item.Record.ThumbUrl) + ".jpg");
            if (!File.Exists(file))
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ThumbTimeout);
                byte[] bytes;
                try { bytes = await Http.GetByteArrayAsync(item.Record.ThumbUrl, cts.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"缩略图超过 {ThumbTimeout.TotalSeconds:0} 秒未加载"); }
                if (bytes.Length < 100) throw new InvalidDataException("缩略图数据为空");
                await File.WriteAllBytesAsync(file + ".part", bytes, ct);
                File.Move(file + ".part", file, true);
            }
            try { item.Thumb = await Task.Run(() => LoadBitmap(file, 480), ct); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                try { File.Delete(file); } catch { } // 缓存文件损坏：删掉，下次重新下载
                throw;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            item.ThumbError = e.Message;
            item.ThumbFailed = true;
            Logger.Warn("壁纸缩略图加载失败：" + e.Message);
        }
        finally
        {
            ThumbGate.Release();
        }
    }

    public static BitmapImage LoadBitmap(string file, int decodeWidth)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
        bi.UriSource = new Uri(file);
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    // ───────────────────────── 下载原图 ─────────────────────────

    /// <summary>下载原图到「图片\一维PC工具箱壁纸」（已下载过则直接返回），生成类壁纸在本机按目标分辨率渲染。</summary>
    public static async Task<string> DownloadAsync(WallpaperRecord r, IProgress<double>? progress, CancellationToken ct)
    {
        if (r.Source == WallpaperSource.Local)
        {
            if (!File.Exists(r.FullUrl)) throw new FriendlyException("本机找不到这张系统壁纸：" + r.FullUrl);
            return r.FullUrl; // 系统自带壁纸直接使用原文件，不复制
        }
        var name = r.Source switch
        {
            WallpaperSource.Bing => "必应_" + SafeName(r.Key.Split("OHR.").LastOrDefault() ?? Hash(r.Key)),
            WallpaperSource.Wallhaven => "Wallhaven_" + r.Key[3..],
            WallpaperSource.Picsum => "Unsplash_" + r.Key[7..],
            WallpaperSource.Spotlight => "聚焦_" + SafeName(SpotlightName(r)),
            _ => $"原创渐变_{GradientWallpaperGenerator.Palettes[r.Palette].Name}_{GradientWallpaperGenerator.Styles[r.Style]}_{r.Width}x{r.Height}",
        };
        var ext = r.Source == WallpaperSource.Generated ? ".png" : Path.GetExtension(new Uri(r.FullUrl).AbsolutePath) is { Length: > 1 and < 6 } x && r.Source == WallpaperSource.Wallhaven ? x : ".jpg";
        var file = Path.Combine(DownloadDir, name + ext);
        if (File.Exists(file) && new FileInfo(file).Length > 0) return file;

        if (r.Source == WallpaperSource.Generated)
        {
            var (w, h) = (r.Width > 0 ? r.Width : 3840, r.Height > 0 ? r.Height : 2160);
            var px = await Task.Run(() => GradientWallpaperGenerator.Render(r.Palette, r.Style, w, h), ct);
            await Task.Run(() =>
            {
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(file);
                enc.Save(fs);
            }, ct);
            return file;
        }

        var tmp = file + ".part";
        try
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(StallTimeout);
            using var resp = await Http.GetAsync(r.FullUrl, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (!resp.IsSuccessStatusCode) throw new FriendlyException($"下载失败：服务器返回 {(int)resp.StatusCode}");
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using (var src = await resp.Content.ReadAsStreamAsync(stall.Token))
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, stall.Token)) > 0)
                {
                    stall.CancelAfter(StallTimeout); // 收到数据就重新计时
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report(done * 100.0 / total);
                }
            }
            File.Move(tmp, file, true);
            return file;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FriendlyException($"下载超时：连续 {StallTimeout.TotalSeconds:0} 秒没有收到数据，请检查网络后重试。");
        }
        catch (HttpRequestException e)
        {
            throw new FriendlyException("下载失败：" + (e.InnerException?.Message ?? e.Message));
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    /// <summary>聚焦图片文件名：取地址里倒数第二段（如 gettyimages-659437730），取不到用记录的哈希。</summary>
    private static string SpotlightName(WallpaperRecord r)
    {
        var parts = Path.GetFileNameWithoutExtension(new Uri(r.FullUrl).AbsolutePath).Split('_');
        return parts.Length >= 2 ? parts[^2] : r.Key[5..];
    }

    private static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Length > 60 ? s[..60] : s;
    }

    // ───────────────────────── 设为桌面 / 锁屏 ─────────────────────────

    public static readonly (string Key, string Text)[] FitModes =
    {
        ("Fill", "填充"), ("Fit", "适应"), ("Stretch", "拉伸"), ("Center", "居中"), ("Tile", "平铺"), ("Span", "跨区（多显示器）"),
    };

    public sealed record MonitorInfo(string Id, string Name, int Width, int Height);

    public static List<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        var dw = DesktopWallpaperCom.Create();
        try
        {
            var count = dw.GetMonitorDevicePathCount();
            for (uint i = 0; i < count; i++)
            {
                string id;
                try { id = dw.GetMonitorDevicePathAt(i); } catch { continue; }
                if (string.IsNullOrEmpty(id)) continue;
                int w = 0, h = 0;
                try { var rc = dw.GetMonitorRECT(id); w = rc.Right - rc.Left; h = rc.Bottom - rc.Top; } catch { continue; } // 未连接的显示器会失败
                list.Add(new MonitorInfo(id, $"显示器 {list.Count + 1}（{w}×{h}）", w, h));
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dw);
        }
        return list;
    }

    /// <summary>设为桌面壁纸。monitorId 为空表示所有显示器。</summary>
    public static void SetDesktop(string file, string? monitorId, string fit)
    {
        var dw = DesktopWallpaperCom.Create();
        try
        {
            var pos = fit switch
            {
                "Center" => DesktopWallpaperPosition.Center,
                "Tile" => DesktopWallpaperPosition.Tile,
                "Stretch" => DesktopWallpaperPosition.Stretch,
                "Fit" => DesktopWallpaperPosition.Fit,
                "Span" => DesktopWallpaperPosition.Span,
                _ => DesktopWallpaperPosition.Fill,
            };
            dw.SetPosition(pos);
            dw.SetWallpaper(string.IsNullOrEmpty(monitorId) ? null : monitorId, file);
        }
        catch (COMException e)
        {
            throw new FriendlyException($"设置壁纸失败（0x{e.HResult:X8}）：{e.Message}");
        }
        finally
        {
            Marshal.ReleaseComObject(dw);
        }
        Logger.Success("已设置桌面壁纸：" + Path.GetFileName(file));
    }

    /// <summary>设为锁屏图片（Windows.System.UserProfile.LockScreen）。失败时返回 false，由界面引导用户手动设置。</summary>
    public static async Task<bool> TrySetLockScreenAsync(string file)
    {
        try
        {
            var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);
            await Windows.System.UserProfile.LockScreen.SetImageFileAsync(sf);
            Logger.Success("已设置锁屏图片：" + Path.GetFileName(file));
            return true;
        }
        catch (Exception e)
        {
            Logger.Warn("设置锁屏图片失败：" + e.Message);
            return false;
        }
    }

    // ───────────────────────── 每日自动更换 ─────────────────────────

    /// <summary>如果开启了「每日自动更换」且今天还没换过，就下载今天的必应图片并设为桌面壁纸。</summary>
    public static async Task DailyCheckAsync()
    {
        if (!AppSettings.Current.WallpaperDailyBing) return;
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (AppSettings.Current.WallpaperLastDailyDate == today) return;
        try
        {
            var list = await FetchBingAsync(CancellationToken.None, 1);
            if (list.Count == 0) return;
            var file = await DownloadAsync(list[0], null, CancellationToken.None);
            SetDesktop(file, null, AppSettings.Current.WallpaperFit);
            Store.AddHistory(list[0]);
            AppSettings.Current.WallpaperLastDailyDate = today;
            AppSettings.Current.Save();
        }
        catch (Exception e)
        {
            Logger.Warn("每日壁纸更换失败（稍后会再试）：" + e.Message);
        }
    }

    private static System.Windows.Threading.DispatcherTimer? _dailyTimer;

    /// <summary>程序运行期间（包括在托盘中）每小时检查一次，跨天后自动更换。</summary>
    public static void StartDailyTimer()
    {
        if (_dailyTimer != null) return;
        _dailyTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _dailyTimer.Tick += async (_, _) => await DailyCheckAsync();
        _dailyTimer.Start();
        _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Shell.RunOnUi(async () => await DailyCheckAsync()));
    }

    // ───────────────────────── 收藏与历史 ─────────────────────────

    public static class Store
    {
        private sealed class Data
        {
            public List<WallpaperRecord> Favorites { get; set; } = new();
            public List<WallpaperRecord> History { get; set; } = new();
        }

        private static Data? _data;
        private static string FilePath => Path.Combine(AppInfo.DataDir, "wallpapers.json");

        private static Data D
        {
            get
            {
                if (_data != null) return _data;
                try
                {
                    if (File.Exists(FilePath)) _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath));
                }
                catch (Exception e) { Logger.Warn("读取壁纸收藏失败：" + e.Message); }
                return _data ??= new Data();
            }
        }

        public static IReadOnlyList<WallpaperRecord> Favorites => D.Favorites;
        public static IReadOnlyList<WallpaperRecord> History => D.History;

        public static bool IsFavorite(string key) => D.Favorites.Any(f => f.Key == key);

        public static void SetFavorite(WallpaperRecord r, bool fav)
        {
            D.Favorites.RemoveAll(f => f.Key == r.Key);
            if (fav) D.Favorites.Insert(0, Clone(r));
            Save();
        }

        public static void AddHistory(WallpaperRecord r)
        {
            D.History.RemoveAll(f => f.Key == r.Key);
            D.History.Insert(0, Clone(r));
            if (D.History.Count > 60) D.History.RemoveRange(60, D.History.Count - 60);
            Save();
        }

        public static void ClearHistory()
        {
            D.History.Clear();
            Save();
        }

        private static WallpaperRecord Clone(WallpaperRecord r) => new()
        {
            Key = r.Key, Source = r.Source, Title = r.Title, Credit = r.Credit, ThumbUrl = r.ThumbUrl, FullUrl = r.FullUrl,
            PageUrl = r.PageUrl, Width = r.Width, Height = r.Height, Palette = r.Palette, Style = r.Style, Time = DateTime.Now,
        };

        private static void Save()
        {
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(D, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) { Logger.Warn("保存壁纸收藏失败：" + e.Message); }
        }
    }
}

// ───────────────────────── IDesktopWallpaper（Windows 8+ 官方 COM 接口）─────────────────────────

internal enum DesktopWallpaperPosition { Center = 0, Tile = 1, Stretch = 2, Fit = 3, Fill = 4, Span = 5 }

[StructLayout(LayoutKind.Sequential)]
internal struct WallpaperRect { public int Left, Top, Right, Bottom; }

[ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
    [return: MarshalAs(UnmanagedType.U4)] uint GetMonitorDevicePathCount();
    [return: MarshalAs(UnmanagedType.Struct)] WallpaperRect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
    void SetBackgroundColor([MarshalAs(UnmanagedType.U4)] uint color);
    [return: MarshalAs(UnmanagedType.U4)] uint GetBackgroundColor();
    void SetPosition([MarshalAs(UnmanagedType.I4)] DesktopWallpaperPosition position);
    [return: MarshalAs(UnmanagedType.I4)] DesktopWallpaperPosition GetPosition();
    void SetSlideshow(IntPtr items);
    IntPtr GetSlideshow();
    void SetSlideshowOptions(int options, uint slideshowTick);
    void GetSlideshowOptions(out int options, out uint slideshowTick);
    void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, int direction);
    int GetStatus();
    void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
}

internal static class DesktopWallpaperCom
{
    private static readonly Guid Clsid = new("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD");

    public static IDesktopWallpaper Create()
    {
        var t = Type.GetTypeFromCLSID(Clsid) ?? throw new FriendlyException("当前系统不支持桌面壁纸接口（需要 Windows 8 及以上）。");
        return (IDesktopWallpaper)(Activator.CreateInstance(t) ?? throw new FriendlyException("无法创建桌面壁纸接口。"));
    }
}
