using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed record ConnectionRow(string Protocol, string Local, string Remote, string State, int Pid, string Process)
{
    public string Key => $"{Protocol}|{Local}|{Remote}|{Pid}";
}

public sealed record PingResult(string Target, string Label, int Sent, int Received, double? Avg, double? Min, double? Max, double? Jitter)
{
    public double Loss => Sent == 0 ? 100 : (Sent - Received) * 100.0 / Sent;
}

public sealed record SpeedRecord(DateTime Time, double? DownMbps, double? UpMbps, double? PingMs, string Source, string Note);

public sealed record IpSourceResult(string Source, bool Ok, string Error, Dictionary<string, string> Fields);

public sealed record ReachResult(string Name, string Url, bool Ok, int? Status, double? Ms, string Note);

/// <summary>
/// 网络工具（v1.1）：连接监控、延迟 / 抖动测试、下载 / 上传测速、公网 IP 与纯净度、DNS 解析器、服务连通性。
/// 所有结果都来自真实测量；某个服务连接失败时如实显示失败原因，绝不填充数字。
/// </summary>
public static class NetToolsService
{
    private static readonly Dictionary<int, string> ProcCache = new();

    // ───────────── 连接监控 ─────────────

    private static string StateText(uint s) => s switch
    {
        1 => "已关闭", 2 => "监听中", 3 => "正在连接", 4 => "已收到连接请求", 5 => "已连接",
        6 => "等待关闭(FIN1)", 7 => "等待关闭(FIN2)", 8 => "等待关闭", 9 => "正在关闭", 10 => "最后确认",
        11 => "等待超时", 12 => "删除中", _ => "未知",
    };

    private static string ProcName(int pid)
    {
        if (pid == 0) return "系统空闲进程";
        if (pid == 4) return "系统（System）";
        lock (ProcCache)
        {
            if (ProcCache.TryGetValue(pid, out var n)) return n;
            try { n = Process.GetProcessById(pid).ProcessName + ".exe"; }
            catch { n = $"进程 {pid}（已退出）"; }
            ProcCache[pid] = n;
            return n;
        }
    }

    private static string Ep(IPAddress ip, int port) => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]:{port}" : $"{ip}:{port}";

    public static List<ConnectionRow> ReadConnections(bool includeUdp)
    {
        lock (ProcCache) if (ProcCache.Count > 2000) ProcCache.Clear();
        var list = new List<ConnectionRow>();
        foreach (var r in NativeEx.ReadTable<NativeEx.MIB_TCPROW_OWNER_PID>((IntPtr b, ref int sz) => NativeEx.GetExtendedTcpTable(b, ref sz, true, NativeEx.AF_INET, NativeEx.TCP_TABLE_OWNER_PID_ALL, 0)))
            list.Add(new ConnectionRow("TCP", Ep(new IPAddress(r.localAddr), NativeEx.NetPort(r.localPort)),
                r.state == 2 ? "—" : Ep(new IPAddress(r.remoteAddr), NativeEx.NetPort(r.remotePort)), StateText(r.state), (int)r.owningPid, ProcName((int)r.owningPid)));
        foreach (var r in NativeEx.ReadTable<NativeEx.MIB_TCP6ROW_OWNER_PID>((IntPtr b, ref int sz) => NativeEx.GetExtendedTcpTable(b, ref sz, true, NativeEx.AF_INET6, NativeEx.TCP_TABLE_OWNER_PID_ALL, 0)))
            list.Add(new ConnectionRow("TCPv6", Ep(new IPAddress(r.localAddr), NativeEx.NetPort(r.localPort)),
                r.state == 2 ? "—" : Ep(new IPAddress(r.remoteAddr), NativeEx.NetPort(r.remotePort)), StateText(r.state), (int)r.owningPid, ProcName((int)r.owningPid)));
        if (includeUdp)
        {
            foreach (var r in NativeEx.ReadTable<NativeEx.MIB_UDPROW_OWNER_PID>((IntPtr b, ref int sz) => NativeEx.GetExtendedUdpTable(b, ref sz, true, NativeEx.AF_INET, NativeEx.UDP_TABLE_OWNER_PID, 0)))
                list.Add(new ConnectionRow("UDP", Ep(new IPAddress(r.localAddr), NativeEx.NetPort(r.localPort)), "—", "无连接", (int)r.owningPid, ProcName((int)r.owningPid)));
            foreach (var r in NativeEx.ReadTable<NativeEx.MIB_UDP6ROW_OWNER_PID>((IntPtr b, ref int sz) => NativeEx.GetExtendedUdpTable(b, ref sz, true, NativeEx.AF_INET6, NativeEx.UDP_TABLE_OWNER_PID, 0)))
                list.Add(new ConnectionRow("UDPv6", Ep(new IPAddress(r.localAddr), NativeEx.NetPort(r.localPort)), "—", "无连接", (int)r.owningPid, ProcName((int)r.owningPid)));
        }
        return list;
    }

    /// <summary>所有活动网卡的累计收发字节（用于计算总体实时速率）。</summary>
    public static (long Rx, long Tx) AdapterTotals()
    {
        long rx = 0, tx = 0;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var st = ni.GetIPStatistics();
                rx += st.BytesReceived;
                tx += st.BytesSent;
            }
            catch { }
        }
        return (rx, tx);
    }

    // ───────────── 延迟 ─────────────

    public static readonly (string Ip, string Label)[] PingTargets =
    {
        ("223.5.5.5", "阿里 DNS"), ("119.29.29.29", "腾讯 DNSPod"), ("114.114.114.114", "114 DNS"), ("1.1.1.1", "Cloudflare"), ("8.8.8.8", "Google DNS"),
    };

    public static async Task<PingResult> PingAsync(string target, string label, int count = 10, CancellationToken ct = default)
    {
        using var ping = new Ping();
        var times = new List<long>();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var r = await ping.SendPingAsync(target, 1500);
                if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime);
            }
            catch { /* 计为丢包 */ }
            await Task.Delay(150, ct);
        }
        if (times.Count == 0) return new PingResult(target, label, count, 0, null, null, null, null);
        double? jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        return new PingResult(target, label, count, times.Count, times.Average(), times.Min(), times.Max(), jitter);
    }

    // ───────────── 测速 ─────────────

    private static HttpClient NewClient(int timeoutSec = 30)
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("YiWeiPCToolbox", AppInfo.VersionText.TrimStart('v')));
        return h;
    }

    /// <summary>可用的下载测速源。国内镜像的文件名在运行时从目录页读取，避免写死过期链接。</summary>
    public static readonly (string Name, Func<HttpClient, Task<string>> Resolve)[] DownloadSources =
    {
        ("Cloudflare 测速服务（speed.cloudflare.com）", _ => Task.FromResult("https://speed.cloudflare.com/__down?bytes=200000000")),
        ("阿里云开源镜像（mirrors.aliyun.com）", c => MirrorIsoAsync(c, "https://mirrors.aliyun.com/ubuntu-releases/24.04/")),
        ("中科大开源镜像（mirrors.ustc.edu.cn）", c => MirrorIsoAsync(c, "https://mirrors.ustc.edu.cn/ubuntu-releases/24.04/")),
    };

    private static async Task<string> MirrorIsoAsync(HttpClient c, string dir)
    {
        var html = await c.GetStringAsync(dir);
        var m = Regex.Matches(html, @"ubuntu-24\.04[0-9.]*-live-server-amd64\.iso").Select(x => x.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).LastOrDefault();
        if (m == null) throw new FriendlyException("镜像目录中没有找到测速用的大文件");
        return dir + m;
    }

    /// <summary>下载测速：最多下载 durationSec 秒，返回 Mbps。progress 实时回报当前速率。</summary>
    public static async Task<double> MeasureDownloadAsync(string url, int durationSec, IProgress<double>? progress, CancellationToken ct)
    {
        using var c = NewClient(durationSec + 20);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var resp = await c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new FriendlyException($"服务器返回 {(int)resp.StatusCode}");
        await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
        var buf = new byte[1 << 16];
        long total = 0, lastBytes = 0;
        var sw = Stopwatch.StartNew();
        var lastReport = 0L;
        while (sw.Elapsed.TotalSeconds < durationSec)
        {
            int n;
            try { n = await s.ReadAsync(buf, cts.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
            if (n <= 0) break;
            total += n;
            var ms = sw.ElapsedMilliseconds;
            if (ms - lastReport >= 250)
            {
                progress?.Report((total - lastBytes) * 8 / 1e6 / ((ms - lastReport) / 1000.0));
                lastBytes = total;
                lastReport = ms;
            }
        }
        var sec = sw.Elapsed.TotalSeconds;
        if (total < 256 * 1024 || sec <= 0) throw new FriendlyException("下载的数据太少，无法计算速度");
        return total * 8 / 1e6 / sec;
    }

    /// <summary>上传测速：向 Cloudflare 测速服务上传随机数据。</summary>
    public static async Task<double> MeasureUploadAsync(int megabytes, IProgress<double>? progress, CancellationToken ct)
    {
        using var c = NewClient(120);
        var data = new byte[megabytes * 1024 * 1024];
        RandomNumberGenerator.Fill(data); // 随机内容防止链路压缩影响结果
        var content = new ProgressContent(data, progress);
        var sw = Stopwatch.StartNew();
        using var resp = await c.PostAsync("https://speed.cloudflare.com/__up", content, ct);
        sw.Stop();
        if (!resp.IsSuccessStatusCode) throw new FriendlyException($"服务器返回 {(int)resp.StatusCode}");
        return data.Length * 8 / 1e6 / sw.Elapsed.TotalSeconds;
    }

    private sealed class ProgressContent : HttpContent
    {
        private readonly byte[] _data;
        private readonly IProgress<double>? _progress;
        public ProgressContent(byte[] data, IProgress<double>? progress)
        {
            _data = data;
            _progress = progress;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var sw = Stopwatch.StartNew();
            const int chunk = 1 << 16;
            long sent = 0, lastSent = 0, lastMs = 0;
            for (var off = 0; off < _data.Length; off += chunk)
            {
                var n = Math.Min(chunk, _data.Length - off);
                await stream.WriteAsync(_data.AsMemory(off, n));
                sent += n;
                var ms = sw.ElapsedMilliseconds;
                if (ms - lastMs >= 250)
                {
                    _progress?.Report((sent - lastSent) * 8 / 1e6 / ((ms - lastMs) / 1000.0));
                    lastSent = sent;
                    lastMs = ms;
                }
            }
        }
        protected override bool TryComputeLength(out long length) { length = _data.Length; return true; }
    }

    private static string HistoryFile => Path.Combine(AppInfo.DataDir, "speedtest.json");

    public static List<SpeedRecord> LoadHistory()
    {
        try { return File.Exists(HistoryFile) ? JsonSerializer.Deserialize<List<SpeedRecord>>(File.ReadAllText(HistoryFile)) ?? new() : new(); }
        catch { return new(); }
    }

    public static void SaveRecord(SpeedRecord r)
    {
        var list = LoadHistory();
        list.Insert(0, r);
        try { File.WriteAllText(HistoryFile, JsonSerializer.Serialize(list.Take(50).ToList())); }
        catch (Exception e) { Logger.Warn("保存测速记录失败：" + e.Message); }
    }

    // ───────────── 公网 IP 与纯净度 ─────────────

    private static async Task<IpSourceResult> TryJsonAsync(string source, string url, Func<JsonElement, Dictionary<string, string>> map)
    {
        try
        {
            using var c = NewClient(10);
            var resp = await c.GetAsync(url);
            if ((int)resp.StatusCode == 429) return new IpSourceResult(source, false, "请求过于频繁，被服务限流（429），请稍后再试", new());
            if (!resp.IsSuccessStatusCode) return new IpSourceResult(source, false, $"服务返回 {(int)resp.StatusCode}", new());
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return new IpSourceResult(source, true, "", map(doc.RootElement));
        }
        catch (Exception e)
        {
            return new IpSourceResult(source, false, "无法访问：" + Short(e), new());
        }
    }

    private static string Short(Exception e) => e switch
    {
        TaskCanceledException => "连接超时",
        HttpRequestException h => h.Message.Length > 80 ? h.Message[..80] : h.Message,
        _ => e.Message,
    };

    private static string S(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.True => "是",
            JsonValueKind.False => "否",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";

    public static Task<IpSourceResult> IpApiAsync() => TryJsonAsync("ip-api.com",
        "http://ip-api.com/json/?lang=zh-CN&fields=status,message,country,regionName,city,isp,org,as,asname,mobile,proxy,hosting,query",
        e =>
        {
            if (S(e, "status") == "fail") throw new FriendlyException(S(e, "message"));
            return new()
            {
                ["IP"] = S(e, "query"), ["位置"] = $"{S(e, "country")} {S(e, "regionName")} {S(e, "city")}".Trim(), ["运营商"] = S(e, "isp"),
                ["组织"] = S(e, "org"), ["自治系统（ASN）"] = $"{S(e, "as")}", ["代理 / VPN 标记"] = S(e, "proxy"), ["机房 / 托管标记"] = S(e, "hosting"), ["移动网络标记"] = S(e, "mobile"),
            };
        });

    public static Task<IpSourceResult> IpInfoAsync() => TryJsonAsync("ipinfo.io", "https://ipinfo.io/json", e => new()
    {
        ["IP"] = S(e, "ip"), ["位置"] = $"{S(e, "country")} {S(e, "region")} {S(e, "city")}".Trim(), ["组织 / ASN"] = S(e, "org"), ["时区"] = S(e, "timezone"),
    });

    public static async Task<IpSourceResult> CloudflareTraceAsync()
    {
        try
        {
            using var c = NewClient(10);
            var text = await c.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace");
            var kv = text.Split('\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1].Trim());
            return new IpSourceResult("Cloudflare（cdn-cgi/trace）", true, "", new()
            {
                ["IP"] = kv.GetValueOrDefault("ip", ""), ["国家 / 地区代码"] = kv.GetValueOrDefault("loc", ""), ["接入节点"] = kv.GetValueOrDefault("colo", ""),
                ["WARP"] = kv.GetValueOrDefault("warp", "") switch { "off" => "未使用", "on" => "使用中", "plus" => "使用中（Plus）", var w => w },
            });
        }
        catch (Exception e)
        {
            return new IpSourceResult("Cloudflare（cdn-cgi/trace）", false, "无法访问：" + Short(e), new());
        }
    }

    /// <summary>查询公网 IPv4 / IPv6（两个独立服务，失败时如实返回原因）。</summary>
    public static async Task<(string V4, string V6)> PublicIpsAsync()
    {
        async Task<string> Get(string url)
        {
            try
            {
                using var c = NewClient(8);
                using var doc = JsonDocument.Parse(await c.GetStringAsync(url));
                return doc.RootElement.GetProperty("ip").GetString() ?? "无法读取";
            }
            catch (Exception e) { return "无法获取（" + Short(e) + "）"; }
        }
        var v4 = Get("https://api.ipify.org?format=json");
        var v6 = Get("https://api6.ipify.org?format=json");
        await Task.WhenAll(v4, v6);
        var six = v6.Result;
        if (six.StartsWith("无法获取")) six = "无法获取（可能没有 IPv6 网络）";
        return (v4.Result, six);
    }

    /// <summary>
    /// 你的 DNS 解析器出口 IP：解析 whoami.akamai.net，Akamai 的权威 DNS 会把「向它发起查询的解析器 IP」作为结果返回。
    /// </summary>
    public static async Task<string> DnsResolverAsync()
    {
        try
        {
            var addrs = await Dns.GetHostAddressesAsync("whoami.akamai.net");
            return addrs.Length == 0 ? "无法读取" : string.Join("，", addrs.Select(a => a.ToString()));
        }
        catch (Exception e)
        {
            return "无法读取（" + Short(e) + "）";
        }
    }

    public static readonly (string Name, string Url)[] ReachTargets =
    {
        ("百度", "https://www.baidu.com"), ("GitHub", "https://github.com"), ("Google", "https://www.google.com"), ("YouTube", "https://www.youtube.com"),
        ("Netflix", "https://www.netflix.com"), ("ChatGPT", "https://chatgpt.com"), ("Claude", "https://claude.ai"), ("Gemini", "https://gemini.google.com"),
    };

    /// <summary>连通性检测：只看能否建立 HTTPS 连接与返回的 HTTP 状态码，不代表服务一定可用或已解锁。</summary>
    public static async Task<ReachResult> ReachAsync(string name, string url)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var c = NewClient(10);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await c.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            sw.Stop();
            var code = (int)resp.StatusCode;
            var note = code switch
            {
                < 400 => "可以连接",
                403 => "已连接，但服务拒绝访问（403，可能限制了当前地区或 IP）",
                429 => "已连接，但请求过多（429）",
                _ => $"已连接，服务返回 {code}",
            };
            return new ReachResult(name, url, code < 400, code, sw.Elapsed.TotalMilliseconds, note);
        }
        catch (Exception e)
        {
            return new ReachResult(name, url, false, null, null, "无法连接：" + Short(e));
        }
    }
}
