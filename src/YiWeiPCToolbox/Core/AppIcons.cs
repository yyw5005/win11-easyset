using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// 一个软件图标的「来源描述」：按顺序尝试，取到第一个就用。
/// 1) DisplayIcon（卸载注册表项，形如 "C:\x\a.exe,0" / "%ProgramFiles%\a.ico" / 带引号）；
/// 2) ExeHint（卸载命令、启动命令里的程序路径）；
/// 3) InstallLocation 下最像主程序的 exe；
/// 4) AppxLocation（应用商店应用的安装目录，读 AppxManifest.xml 里的 Logo）；
/// 5) Url（未安装的软件：运行时从软件官方来源在线获取，缓存到 %LocalAppData%\YiWeiPCToolbox\icons）。
/// 5') CatalogId（装机必备的 winget ID，v1.5.1）：开发时预先抓好的图标放在本仓库 assets/app-icons，运行时依次从
///     jsDelivr 镜像（国内可访问）→ raw.githubusercontent.com 获取，再不行才用官网图标（Url）。
/// 本程序不打包任何第三方图标。
/// </summary>
public sealed record IconSource(
    string? DisplayIcon = null,
    string? ExeHint = null,
    string? InstallLocation = null,
    string? AppxLocation = null,
    string? Url = null,
    string Name = "",
    string? CatalogId = null)
{
    public string Key => $"{DisplayIcon}|{ExeHint}|{InstallLocation}|{AppxLocation}|{Url}|{Name}|{CatalogId}";
    public bool IsEmpty => string.IsNullOrWhiteSpace(DisplayIcon) && string.IsNullOrWhiteSpace(ExeHint) && string.IsNullOrWhiteSpace(InstallLocation)
                           && string.IsNullOrWhiteSpace(AppxLocation) && string.IsNullOrWhiteSpace(Url) && string.IsNullOrWhiteSpace(CatalogId);
}

/// <summary>
/// 真实应用图标：后台专用线程（STA）提取本机图标，在线图标异步下载；按来源缓存在内存，下载的图标缓存在磁盘。
/// 列表只在图标控件真正显示（Loaded）时才请求，提取不在界面线程进行，不会拖慢滚动。
/// </summary>
public static class AppIconService
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Memory = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<Action> Queue = new();
    private static readonly SemaphoreSlim NetGate = new(8);
    private static Thread? _worker;
    private static int _pixel = 32;

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), AutomaticDecompression = System.Net.DecompressionMethods.All };
        var h = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("YiWeiPCToolbox", AppInfo.VersionText.TrimStart('v')));
        return h;
    }

    public static string CacheDir => Path.Combine(AppInfo.DataDir, "icons");

    /// <summary>按显示器缩放选择提取尺寸：100% → 32px，125%~150% → 48px，175% 以上 → 64px。</summary>
    public static void SetDpiScale(double scale) => _pixel = scale >= 1.75 ? 64 : scale > 1.01 ? 48 : 32;

    /// <summary>只查内存缓存（界面线程同步调用，命中则不闪烁）。</summary>
    public static bool TryGetCached(IconSource src, out ImageSource? img) => Memory.TryGetValue(src.Key, out img);

    public static Task<ImageSource?> GetAsync(IconSource src)
    {
        if (src.IsEmpty) return Task.FromResult<ImageSource?>(null);
        if (Memory.TryGetValue(src.Key, out var hit)) return Task.FromResult(hit);
        return Pending.GetOrAdd(src.Key, _ => LoadAsync(src));
    }

    private static async Task<ImageSource?> LoadAsync(IconSource src)
    {
        ImageSource? img = null;
        try
        {
            img = await RunOnWorker(() => LoadLocal(src));
            if (img == null && !string.IsNullOrWhiteSpace(src.CatalogId))
                foreach (var u in RepoIconUrls(src.CatalogId!))
                {
                    img = await LoadOnlineAsync(u, TimeSpan.FromSeconds(6));
                    if (img != null) break;
                }
            if (img == null && !string.IsNullOrWhiteSpace(src.Url)) img = await LoadOnlineAsync(src.Url!);
        }
        catch (Exception e)
        {
            Logger.Warn($"读取图标失败（{src.Name}）：{e.Message}");
        }
        Memory[src.Key] = img;
        Pending.TryRemove(src.Key, out _);
        return img;
    }

    // ───────────────────────── 后台 STA 线程 ─────────────────────────

    private static Task<T> RunOnWorker<T>(Func<T> f)
    {
        EnsureWorker();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task;
    }

    private static void EnsureWorker()
    {
        if (_worker != null) return;
        lock (Queue)
        {
            if (_worker != null) return;
            var t = new Thread(() =>
            {
                foreach (var a in Queue.GetConsumingEnumerable()) a();
            }) { IsBackground = true, Name = "AppIconWorker", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA); // SHGetFileInfo 要求 COM 已初始化
            t.Start();
            _worker = t;
        }
    }

    // ───────────────────────── 本机图标 ─────────────────────────

    private static readonly Regex Skip = new(@"unins|uninst|setup|install|update|updater|crash|report|helper|elevat|service|launcher_|vc_redist|dotnet|createdump|notification", RegexOptions.IgnoreCase);

    private static ImageSource? LoadLocal(IconSource s)
    {
        if (!string.IsNullOrWhiteSpace(s.DisplayIcon))
        {
            var (file, index) = ParseSpec(s.DisplayIcon!);
            if (file != null && !IsSystemHost(file)) { var img = FromFile(file, index); if (img != null) return img; }
        }
        if (!string.IsNullOrWhiteSpace(s.ExeHint))
        {
            var (file, _) = ParseSpec(s.ExeHint!);
            if (file != null && !IsSystemHost(file) && !Skip.IsMatch(Path.GetFileName(file))) { var img = FromFile(file, 0); if (img != null) return img; }
        }
        if (!string.IsNullOrWhiteSpace(s.InstallLocation))
        {
            var exe = FindMainExe(s.InstallLocation!.Trim().Trim('"'), s.Name);
            if (exe != null) { var img = FromFile(exe, 0); if (img != null) return img; }
        }
        if (!string.IsNullOrWhiteSpace(s.AppxLocation))
        {
            var img = FromAppx(s.AppxLocation!);
            if (img != null) return img;
        }
        return null;
    }

    /// <summary>解析 "路径,索引"：处理引号、环境变量、命令行参数（"a.exe" /x）。</summary>
    public static (string? File, int Index) ParseSpec(string spec)
    {
        var s = Environment.ExpandEnvironmentVariables(spec.Trim());
        var index = 0;
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end > 1)
            {
                var rest = s[(end + 1)..].Trim();
                if (rest.StartsWith(',') && int.TryParse(rest[1..].Trim(), out var i1)) index = i1;
                s = s[1..end];
            }
        }
        else
        {
            var comma = s.LastIndexOf(',');
            if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out var i2)) { index = i2; s = s[..comma]; }
            if (!File.Exists(s))
            {
                // 没有引号的命令行：截到 .exe / .ico / .dll 为止
                var m = Regex.Match(s, @"^(.+?\.(exe|ico|dll))(\s|$)", RegexOptions.IgnoreCase);
                if (m.Success) s = m.Groups[1].Value;
            }
        }
        s = s.Trim().Trim('"');
        return File.Exists(s) ? (s, index) : (null, 0);
    }

    private static bool IsSystemHost(string file)
    {
        var n = Path.GetFileName(file).ToLowerInvariant();
        return n is "msiexec.exe" or "rundll32.exe" or "cmd.exe" or "powershell.exe" or "wscript.exe" or "cscript.exe" or "explorer.exe" or "conhost.exe" or "schtasks.exe" or "regsvr32.exe";
    }

    private static string? FindMainExe(string dir, string name)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var files = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).ToList();
            var bin = Path.Combine(dir, "bin");
            if (files.Count == 0 && Directory.Exists(bin)) files = Directory.EnumerateFiles(bin, "*.exe").ToList();
            files = files.Where(f => !Skip.IsMatch(Path.GetFileName(f))).ToList();
            if (files.Count == 0) return null;
            var key = Normalize(name);
            return files
                .Select(f => (f, score: Score(Normalize(Path.GetFileNameWithoutExtension(f)), key), size: SafeSize(f)))
                .OrderByDescending(x => x.score).ThenByDescending(x => x.size)
                .First().f;
        }
        catch { return null; }
    }

    private static string Normalize(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static int Score(string exe, string name)
    {
        if (exe.Length == 0 || name.Length == 0) return 0;
        if (name.StartsWith(exe) || exe.StartsWith(name)) return 3;
        if (name.Contains(exe) || exe.Contains(name)) return 2;
        return 0;
    }

    private static long SafeSize(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static ImageSource? FromFile(string file, int index)
    {
        if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            try { return DecodeBytes(File.ReadAllBytes(file)); } catch { return null; }
        }
        try
        {
            var arr = new IntPtr[1];
            var n = PrivateExtractIcons(file, index, _pixel, _pixel, arr, null, 1, 0);
            if (n > 0 && n != 0xFFFFFFFF && arr[0] != IntPtr.Zero)
            {
                try { return ToImage(arr[0]); }
                finally { DestroyIcon(arr[0]); }
            }
        }
        catch { }
        try { return IconHelper.FromShell(file); } catch { return null; }
    }

    private static ImageSource ToImage(IntPtr hIcon)
    {
        var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        bmp.Freeze();
        return bmp;
    }

    /// <summary>应用商店应用：读 AppxManifest.xml 的 Square44x44Logo（没有就用 Properties/Logo），选最接近目标尺寸的 png。</summary>
    private static ImageSource? FromAppx(string dir)
    {
        try
        {
            var manifest = Path.Combine(dir, "AppxManifest.xml");
            if (!File.Exists(manifest)) return null;
            var doc = XDocument.Load(manifest);
            string? logo = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements")?.Attribute("Square44x44Logo")?.Value
                           ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;
            if (string.IsNullOrWhiteSpace(logo)) return null;
            var full = Path.Combine(dir, logo.Replace('/', '\\'));
            var folder = Path.GetDirectoryName(full)!;
            if (!Directory.Exists(folder)) return null;
            var stem = Path.GetFileNameWithoutExtension(full);
            var candidates = Directory.EnumerateFiles(folder, stem + "*.png").ToList();
            if (File.Exists(full)) candidates.Add(full);
            if (candidates.Count == 0) return null;
            int Rank(string f)
            {
                var n = Path.GetFileName(f).ToLowerInvariant();
                if (n.Contains("contrast")) return -10;
                if (n.Contains($"targetsize-{_pixel}_altform-unplated")) return 10;
                if (n.Contains("targetsize-48_altform-unplated") || n.Contains("targetsize-32_altform-unplated")) return 9;
                if (n.Contains($"targetsize-{_pixel}") && !n.Contains("altform-lightunplated")) return 8;
                if (n.Contains("scale-200")) return 7;
                if (n.Contains("scale-150")) return 6;
                if (n.Contains("scale-100")) return 5;
                return 1;
            }
            var best = candidates.OrderByDescending(Rank).First();
            return DecodeBytes(File.ReadAllBytes(best));
        }
        catch { return null; }
    }

    // ───────────────────────── 在线图标 ─────────────────────────

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    /// <summary>仓库里预抓好的图标（assets/app-icons/{winget ID}.png）：先 jsDelivr（国内可访问），再 GitHub 原始文件。</summary>
    public static IEnumerable<string> RepoIconUrls(string catalogId)
    {
        var file = System.Text.RegularExpressions.Regex.Replace(catalogId, "[^A-Za-z0-9._-]", "_") + ".png";
        yield return $"https://cdn.jsdelivr.net/gh/{AppInfo.RepoOwner}/{AppInfo.RepoName}@main/assets/app-icons/{file}";
        yield return $"https://raw.githubusercontent.com/{AppInfo.RepoOwner}/{AppInfo.RepoName}/main/assets/app-icons/{file}";
    }

    private static async Task<ImageSource?> LoadOnlineAsync(string url, TimeSpan? timeout = null)
    {
        Directory.CreateDirectory(CacheDir);
        var file = Path.Combine(CacheDir, Hash(url) + ".img");
        var fail = Path.Combine(CacheDir, Hash(url) + ".fail");
        try
        {
            if (File.Exists(file)) return await Task.Run(() => DecodeBytes(File.ReadAllBytes(file)));
            // 失败过的链接 12 小时内不再请求（国内网络访问部分站点很慢，避免每次打开都等待）
            if (File.Exists(fail) && DateTime.Now - File.GetLastWriteTime(fail) < TimeSpan.FromHours(12)) return null;
        }
        catch { }

        await NetGate.WaitAsync();
        try
        {
            using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
            var bytes = await Http.GetByteArrayAsync(url, cts.Token);
            if (bytes.Length < 64 || bytes.Length > 2_000_000) throw new InvalidDataException("图标大小异常");
            var img = await Task.Run(() => DecodeBytes(bytes));
            if (img == null) throw new InvalidDataException("无法识别的图片格式");
            await File.WriteAllBytesAsync(file, bytes);
            return img;
        }
        catch (Exception e)
        {
            try { await File.WriteAllTextAsync(fail, e.Message); } catch { }
            Logger.Info($"在线图标获取失败（已改用文字图标）：{url} - {e.Message}");
            return null;
        }
        finally
        {
            NetGate.Release();
        }
    }

    /// <summary>解码 png / ico / jpg / gif / bmp；ICO 选最接近目标尺寸（不小于它）的一帧。</summary>
    public static ImageSource? DecodeBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            if (dec.Frames.Count == 0) return null;
            var target = _pixel;
            var frame = dec.Frames
                .OrderBy(f => f.PixelWidth >= target ? 0 : 1)
                .ThenBy(f => Math.Abs(f.PixelWidth - target))
                .ThenByDescending(f => f.Format.BitsPerPixel)
                .First();
            BitmapSource result = frame;
            if (frame.PixelWidth > target * 2)
            {
                var scale = (double)target * 2 / frame.PixelWidth;
                result = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            }
            result.Freeze();
            return result;
        }
        catch { return null; }
    }
}
