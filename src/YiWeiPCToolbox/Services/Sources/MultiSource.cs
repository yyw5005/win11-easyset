using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services.Sources;

public enum SourceKind { Winget, Official, Github, Scoop, Choco }

/// <summary>某个软件在某个来源上的情况（卡片上显示「可用来源与版本」）。</summary>
public sealed record SourceOption(SourceKind Kind, string? Version, bool CanInstall, string? Note = null)
{
    public string Label => MultiSource.Label(Kind) + (Version is { Length: > 0 } ? " " + Version : "");
}

/// <summary>
/// v1.11.0 多下载源：装机必备 / 软件更新不再只依赖 winget。
/// 来源（顺序和开关在「设置 → 软件下载来源」里调整）：
///  1. winget：社区源；清单里写了商店 ID 且本机有应用商店时再试 msstore 源（LTSC 没有商店，跳过）。
///  2. 官网直链：按清单规则从软件官网 / 官方接口取当前下载地址（只接受清单里允许的域名）。
///  3. 官方 GitHub：开源软件用 GitHub 发布接口取最新正式版文件，按官方 SHA-256 摘要校验；可选镜像加速（校验仍以官方摘要为准）。
///  4. Scoop / Chocolatey：本机已经装了才用，不替用户安装它们。
/// 校验：有官方 SHA-256 就比对；没有就强制检查数字签名有效且发布者与清单一致，不一致拒绝安装。本程序不内置任何安装包。
/// 安装失败自动换下一个来源，并写明每个来源失败的原因。
/// </summary>
public static class MultiSource
{
    public static readonly SourceKind[] AllKinds = { SourceKind.Winget, SourceKind.Official, SourceKind.Github, SourceKind.Scoop, SourceKind.Choco };

    public static string Key(SourceKind k) => k switch
    {
        SourceKind.Winget => "winget", SourceKind.Official => "official", SourceKind.Github => "github", SourceKind.Scoop => "scoop", _ => "choco",
    };

    public static string Label(SourceKind k) => k switch
    {
        SourceKind.Winget => "winget",
        SourceKind.Official => "官网",
        SourceKind.Github => "官方 GitHub",
        SourceKind.Scoop => "Scoop",
        _ => "Chocolatey",
    };

    public static string Describe(SourceKind k) => k switch
    {
        SourceKind.Winget => "微软 Windows 包管理器（社区源；有应用商店时也试商店源）",
        SourceKind.Official => "软件官网 / 官方接口的当前下载地址（校验数字签名发布者）",
        SourceKind.Github => "开源软件的官方 GitHub 发布（校验官方 SHA-256）",
        SourceKind.Scoop => "已安装 Scoop 时使用",
        _ => "已安装 Chocolatey 时使用（需要管理员）",
    };

    /// <summary>按设置的顺序、去掉被禁用的来源。设置里没写到的来源排在最后。</summary>
    public static List<SourceKind> Order(IEnumerable<string>? order = null, IEnumerable<string>? disabled = null)
    {
        order ??= AppSettings.Current.SourceOrder;
        var off = new HashSet<string>(disabled ?? AppSettings.Current.DisabledSources, StringComparer.OrdinalIgnoreCase);
        var list = new List<SourceKind>();
        foreach (var k in order)
        {
            var kind = AllKinds.FirstOrDefault(x => Key(x).Equals(k, StringComparison.OrdinalIgnoreCase), (SourceKind)(-1));
            if ((int)kind >= 0 && !list.Contains(kind)) list.Add(kind);
        }
        foreach (var k in AllKinds) if (!list.Contains(k)) list.Add(k);
        return list.Where(k => !off.Contains(Key(k))).ToList();
    }

    public static bool HasScoop => ExtraUpdateSources.ScoopPath() != null;
    public static bool HasChoco => ExtraUpdateSources.ChocoPath() != null;

    /// <summary>这个软件能用的来源（不联网，只看清单和本机工具）。</summary>
    public static List<SourceKind> CandidatesFor(string id, bool? wingetReady = null, bool? scoop = null, bool? choco = null)
    {
        var e = SourceManifest.Find(id);
        var w = wingetReady ?? WingetLocator.Current.Ready;
        var list = new List<SourceKind>();
        foreach (var k in Order())
        {
            var ok = k switch
            {
                SourceKind.Winget => w,
                SourceKind.Official => e?.Official is { Type: "direct" or "page" or "json" },
                SourceKind.Github => e?.Github != null,
                SourceKind.Scoop => (scoop ?? HasScoop) && !string.IsNullOrEmpty(e?.Scoop),
                SourceKind.Choco => (choco ?? HasChoco) && !string.IsNullOrEmpty(e?.Choco),
                _ => false,
            };
            if (ok) list.Add(k);
        }
        return list;
    }

    /// <summary>卡片上的来源文字，例如「来源：winget · 官网 · 官方 GitHub」。没有可自动安装的来源时说明原因。</summary>
    public static string SourcesText(string id)
    {
        var c = CandidatesFor(id);
        var e = SourceManifest.Find(id);
        if (c.Count > 0) return "来源：" + string.Join(" · ", c.Select(Label));
        if (e?.Official is { Type: "webpage" }) return "来源：官网下载页（需手动安装）";
        return WingetLocator.Current.State == WingetState.Unknown ? "来源：检测中…" : "暂无可用来源（可安装 winget 获得更多软件）";
    }

    // ───────────── 版本 ─────────────

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) YiWeiPCToolbox/" + AppInfo.VersionText.TrimStart('v'));
        return h;
    }

    /// <summary>从 JSON 里按「a.b.c」路径取字符串。</summary>
    public static string? JsonPath(JsonElement root, string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var cur = root;
        foreach (var part in path.Split('.'))
        {
            if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(part, out cur)) return null;
        }
        return cur.ValueKind == JsonValueKind.String ? cur.GetString() : cur.ValueKind is JsonValueKind.Number ? cur.GetRawText() : null;
    }

    /// <summary>地址的域名是否在允许列表里（等于或以「.后缀」结尾）。</summary>
    public static bool HostAllowed(string url, IReadOnlyCollection<string> hosts)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return false;
        if (hosts.Count == 0) return u.Scheme == Uri.UriSchemeHttps;
        return hosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>页面里取下载地址：pick=max 时按地址里的版本号取最大。</summary>
    public static string? PickFromPage(string html, OfficialRule r)
    {
        if (string.IsNullOrEmpty(r.Regex)) return null;
        var ms = Regex.Matches(html, r.Regex).Select(m => m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value : m.Value)
            .Select(u => u.Replace("\\/", "/").Replace("\u200b", "")).Where(u => u.Length > 0).Distinct().ToList();
        if (ms.Count == 0) return null;
        if (r.Pick == "max" && r.Version != null)
            return ms.OrderByDescending(u => ExtraUpdateSources.Parts(Regex.Match(u, r.Version).Groups[1].Value), new PartsComparer()).First();
        return ms[0];
    }

    private sealed class PartsComparer : IComparer<int[]>
    {
        public int Compare(int[]? a, int[]? b)
        {
            a ??= Array.Empty<int>(); b ??= Array.Empty<int>();
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var x = i < a.Length ? a[i] : 0; var y = i < b.Length ? b[i] : 0;
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }
    }

    /// <summary>按官网规则取当前下载地址与版本号。webpage 类型返回 null（只能打开下载页）。</summary>
    public static async Task<(string Url, string? Version)?> ResolveOfficialAsync(OfficialRule r, CancellationToken ct)
    {
        string? url = null, ver = null;
        switch (r.Type)
        {
            case "direct":
                url = r.Url;
                // 跟随跳转拿到真实文件地址（版本号通常在里面）
                using (var req = new HttpRequestMessage(HttpMethod.Head, r.Url))
                using (var resp = await Http.SendAsync(req, ct))
                    url = resp.RequestMessage?.RequestUri?.ToString() ?? r.Url;
                break;
            case "page":
                url = PickFromPage(await Http.GetStringAsync(r.Url, ct), r);
                if (url == null) throw new FriendlyException("官网页面上没有找到下载地址（官网可能改版了）");
                break;
            case "json":
                using (var doc = JsonDocument.Parse(await Http.GetStringAsync(r.Url, ct)))
                {
                    url = JsonPath(doc.RootElement, r.Path) ?? JsonPath(doc.RootElement, r.FallbackPath);
                    ver = JsonPath(doc.RootElement, r.VersionPath);
                }
                if (string.IsNullOrEmpty(url)) throw new FriendlyException("官方接口没有返回下载地址（接口可能改版了）");
                break;
            default:
                return null;
        }
        if (url!.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[7..]; // 官网页面里偶尔写的是 http，统一走 https
        if (!HostAllowed(url!, r.Hosts)) throw new FriendlyException($"下载地址 {new Uri(url!).Host} 不在清单允许的官方域名里，已拒绝");
        if (r.Version != null)
        {
            var m = Regex.Match(ver ?? url!, r.Version);
            if (m.Success) ver = m.Groups[1].Value;
            else if (ver == null) { var m2 = Regex.Match(url!, r.Version); if (m2.Success) ver = m2.Groups[1].Value; }
        }
        return (url!, ver);
    }

    /// <summary>官方 GitHub 最新正式版的版本号（读 releases/latest 跳转，不占 API 额度）。</summary>
    public static async Task<string?> GithubLatestAsync(GithubRule g, CancellationToken ct)
    {
        var tag = await ExtraUpdateSources.LatestTagAsync(g.Repo, ct);
        return tag == null ? null : Regex.Match(tag, @"\d+(\.\d+)+").Value is { Length: > 0 } v ? v : tag;
    }

    /// <summary>各来源上的最新版本（联网，失败的来源只记原因）。</summary>
    public static async Task<List<SourceOption>> ProbeAsync(string id, CancellationToken ct)
    {
        var e = SourceManifest.Find(id);
        var result = new List<SourceOption>();
        foreach (var k in CandidatesFor(id))
        {
            try
            {
                string? v = k switch
                {
                    SourceKind.Official when e?.Official != null => (await ResolveOfficialAsync(e.Official, ct))?.Version,
                    SourceKind.Github when e?.Github != null => await GithubLatestAsync(e.Github, ct),
                    SourceKind.Choco when e?.Choco != null => await ChocoLatestAsync(e.Choco, ct),
                    _ => null,
                };
                result.Add(new SourceOption(k, v, true));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { result.Add(new SourceOption(k, null, false, ex.Message)); }
        }
        return result;
    }

    private static async Task<string?> ChocoLatestAsync(string name, CancellationToken ct)
    {
        var choco = ExtraUpdateSources.ChocoPath();
        if (choco == null) return null;
        var r = await ProcessRunner.RunAsync(choco, $"search {ProcessRunner.QuoteArg(name)} --exact -r", 60_000, Encoding.UTF8, null, ct);
        var line = r.StdOut.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(name + "|", StringComparison.OrdinalIgnoreCase));
        return line?.Split('|').ElementAtOrDefault(1);
    }

    // ───────────── 已安装检测（不依赖 winget） ─────────────

    /// <summary>读注册表卸载信息，按清单的 match 正则（没有就按名称前缀）判断是否已安装、读到版本。</summary>
    public static async Task<Dictionary<string, string?>> DetectInstalledAsync(IEnumerable<SoftwareItem> items)
    {
        var installed = await UninstallService.LoadWin32Async();
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in items)
        {
            var e = SourceManifest.Find(s.Id);
            Regex rx;
            if (!string.IsNullOrEmpty(e?.Match)) rx = new Regex(e.Match, RegexOptions.IgnoreCase);
            else
            {
                var key = Regex.Replace(s.Name, @"[\s（(].*$", "").Trim();
                if (key.Length < 2) continue;
                rx = new Regex("^" + Regex.Escape(key) + @"($|[\s(\-_,.0-9])", RegexOptions.IgnoreCase);
            }
            var p = installed.FirstOrDefault(x => rx.IsMatch(x.Name));
            if (p != null) map[s.Id] = p.Version;
        }
        return map;
    }

    /// <summary>软件更新页用：清单里有官网 / 官方 GitHub 规则、本机已安装的软件，对比最新版本（跳过其它来源已经报过的）。</summary>
    public static async Task<List<SoftwareUpdateItem>> ManifestUpdatesAsync(IReadOnlyCollection<string> already, CancellationToken ct)
    {
        var items = WingetService.Catalog.Where(c => SourceManifest.Find(c.Id) is { } e && (e.Github != null || e.Official is { Type: not "webpage" })).ToList();
        var installed = await DetectInstalledAsync(items);
        var result = new List<SoftwareUpdateItem>();
        using var gate = new SemaphoreSlim(4);
        var tasks = items.Where(i => installed.TryGetValue(i.Id, out var v) && !string.IsNullOrEmpty(v) &&
                                     !already.Any(a => a.Equals(i.Id, StringComparison.OrdinalIgnoreCase) || a.StartsWith(i.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(async i =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var e = SourceManifest.Find(i.Id)!;
                    string? latest = null; var src = "";
                    if (e.Official is { Type: not "webpage" } && !AppSettings.Current.DisabledSources.Contains("official"))
                    {
                        try { latest = (await ResolveOfficialAsync(e.Official, ct))?.Version; src = "multi:official"; } catch { }
                    }
                    if (latest == null && e.Github != null && !AppSettings.Current.DisabledSources.Contains("github"))
                    {
                        try { latest = await GithubLatestAsync(e.Github, ct); src = "multi:github"; } catch { }
                    }
                    var cur = installed[i.Id]!;
                    if (latest == null || !ExtraUpdateSources.IsNewer(latest, cur)) return null;
                    return new SoftwareUpdateItem { Name = i.Name, Id = i.Id, InstalledVersion = cur, AvailableVersion = latest, Source = src, Url = e.Homepage ?? i.Homepage };
                }
                finally { gate.Release(); }
            });
        foreach (var r in await Task.WhenAll(tasks)) if (r != null) result.Add(r);
        return result;
    }

    // ───────────── 安装 ─────────────

    /// <summary>
    /// 按来源顺序安装（或更新）；一个来源失败就换下一个，返回实际使用的来源说明。全部失败时抛出的异常里列出每个来源的原因。
    /// </summary>
    public static async Task<string> InstallAsync(SoftwareItem item, Action<string> log, CancellationToken ct, bool update = false, SourceKind? only = null)
    {
        await WingetLocator.EnsureAsync();
        var e = SourceManifest.Find(item.Id);
        var cands = only != null ? new List<SourceKind> { only.Value } : CandidatesFor(item.Id);
        if (cands.Count == 0)
        {
            if (e?.Official is { Type: "webpage" } w) throw new FriendlyException($"「{item.Name}」没有可自动安装的来源，请打开官网下载页手动安装：{w.Url}");
            throw new FriendlyException($"「{item.Name}」没有可用的下载来源。可以安装 winget 获得更多软件，或在设置里启用被关闭的来源。");
        }
        var errors = new List<string>();
        foreach (var k in cands)
        {
            ct.ThrowIfCancellationRequested();
            log($"使用来源：{Label(k)}…");
            try
            {
                switch (k)
                {
                    case SourceKind.Winget:
                        if (update) await WingetService.UpgradeAsync(item, log); else await WingetService.InstallAsync(item, log);
                        break;
                    case SourceKind.Official:
                        await InstallOfficialAsync(item, e!, log, ct);
                        break;
                    case SourceKind.Github:
                        await InstallGithubAsync(item, e!, log, ct);
                        break;
                    case SourceKind.Scoop:
                        await RunScoopAsync(e!.Scoop!, update, log, ct);
                        break;
                    case SourceKind.Choco:
                        await RunChocoAsync(e!.Choco!, update, log, ct);
                        break;
                }
                return Label(k);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // winget 的社区源失败后再试商店源（有应用商店、清单写了商店 ID 时）
                if (k == SourceKind.Winget && IsSafeId(e?.MsStore) && !SystemActions.IsLtsc && WingetService.FindWinget() is { } wg)
                {
                    log("winget 社区源失败，改试微软商店源…");
                    var r = await ProcessRunner.RunAsync(wg, $"install --id {e!.MsStore} -e --source msstore --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", 1_800_000, new UTF8Encoding(false), log, ct);
                    if (r.ExitCode == 0) return "winget（微软商店源）";
                }
                var why = $"{Label(k)}：{ex.Message}";
                errors.Add(why);
                log("失败 — " + why + (k != cands[^1] ? "，换下一个来源" : ""));
            }
        }
        var tail = e?.Homepage != null ? $"\n也可以打开官网手动下载：{e.Homepage}" : "";
        throw new FriendlyException($"「{item.Name}」所有来源都失败了：\n" + string.Join("\n", errors.Select(x => "· " + x)) + tail);
    }

    private static string DownloadDir(string id) => Path.Combine(AppInfo.CacheDir, "installers", Regex.Replace(id, @"[^\w.-]", "_"));

    private static async Task InstallOfficialAsync(SoftwareItem item, SourceEntry e, Action<string> log, CancellationToken ct)
    {
        var res = await ResolveOfficialAsync(e.Official!, ct) ?? throw new FriendlyException("这个软件的官网只提供下载页，无法自动安装");
        var (url, ver) = res;
        log($"官网当前版本：{ver ?? "（官网没有标版本号）"}，地址：{new Uri(url).Host}");
        var name = Path.GetFileName(new Uri(url).AbsolutePath);
        if (string.IsNullOrEmpty(name) || !Regex.IsMatch(name, @"\.(exe|msi)$", RegexOptions.IgnoreCase)) name = Regex.Replace(item.Id, @"[^\w.-]", "_") + ".exe";
        var dir = DownloadDir(item.Id);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        await GithubReleases.FetchAsync(url, file, null, log, ct);
        await VerifyAndRunAsync(item, e, file, null, log, ct);
    }

    private static async Task InstallGithubAsync(SoftwareItem item, SourceEntry e, Action<string> log, CancellationToken ct)
    {
        var parts = e.Github!.Repo.Split('/');
        var rel = await GithubReleases.GetAsync(parts[0], parts[1], null, ct);
        if (rel.Prerelease) throw new FriendlyException("最新版本是预发布版，已跳过");
        var rx = new Regex(e.Github.Asset, RegexOptions.IgnoreCase);
        var asset = rel.Assets.FirstOrDefault(a => rx.IsMatch(a.Name)) ?? throw new FriendlyException($"{rel.Tag} 里没有匹配的安装文件（{e.Github.Asset}）");
        if (!GithubReleases.IsOfficialAssetUrl(asset.Url, parts[0], parts[1])) throw new FriendlyException("下载地址不在官方仓库，已拒绝");
        log($"官方 GitHub 最新正式版 {rel.Tag}：{asset.Name}（{GithubReleases.Fmt(asset.Size)}）");
        var file = await GithubReleases.DownloadAsync(asset, DownloadDir(item.Id), log, ct);
        await VerifyAndRunAsync(item, e, file, asset.Sha256, log, ct);
    }

    /// <summary>校验规则（单元测试覆盖）：有官方 SHA-256 → 必须一致；没有 → 必须有期望发布者，且签名有效、发布者一致。</summary>
    public static string? VerificationRule(string? officialSha, IReadOnlyCollection<string> publishers) =>
        officialSha is { Length: 64 } ? "sha256" : publishers.Count > 0 ? "publisher" : null;

    private static async Task VerifyAndRunAsync(SoftwareItem item, SourceEntry e, string file, string? officialSha, Action<string> log, CancellationToken ct)
    {
        switch (VerificationRule(officialSha, e.Publisher))
        {
            case "sha256":
                var actual = await GithubReleases.Sha256FileAsync(file, ct);
                if (actual != officialSha) { TryDelete(file); throw new FriendlyException("与官方 SHA-256 不一致，已删除"); }
                log("SHA-256 与官方一致。");
                break;
            case "publisher":
                var (ok, text) = await Authenticode.VerifyPublisherAsync(file, e.Publisher, ct);
                log(text);
                if (!ok) { TryDelete(file); throw new FriendlyException(text); }
                break;
            default:
                TryDelete(file);
                throw new FriendlyException("清单里既没有官方 SHA-256 也没有期望的签名发布者，无法校验，拒绝安装");
        }
        var isMsi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        ProcessResult r;
        if (isMsi)
        {
            log("> msiexec /i " + Path.GetFileName(file) + " /qn /norestart");
            r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "msiexec.exe"), $"/i \"{file}\" /qn /norestart", 1_800_000, null, null, ct);
        }
        else
        {
            var args = e.Silent ?? "";
            log(args.Length > 0 ? $"> {Path.GetFileName(file)} {args}（静默安装）" : $"> {Path.GetFileName(file)}（这个安装程序不支持静默安装，请在弹出的安装界面里完成）");
            r = await ProcessRunner.RunAsync(file, args, 1_800_000, null, null, ct);
        }
        if (r.ExitCode is not (0 or 3010 or 1641))
            throw new FriendlyException($"安装程序退出码 {r.ExitCode}" + (r.ExitCode == 1602 || r.ExitCode == 1223 ? "（用户取消）" : ""));
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"安装软件：{item.Name}", FromLabel = "—", ToLabel = "已安装（" + Path.GetFileName(file) + "）" });
        if (r.ExitCode is 3010 or 1641) log("安装完成，需要重启电脑后生效。");
        TryDelete(file);
    }

    private static async Task RunScoopAsync(string name, bool update, Action<string> log, CancellationToken ct)
    {
        var scoop = ExtraUpdateSources.ScoopPath() ?? throw new FriendlyException("没有安装 Scoop");
        var verb = update ? "update" : "install";
        RequireSafeId(name, "Scoop 包名");
        log($"> scoop {verb} {name}");
        var r = await ProcessRunner.PowerShellAsync($"& '{scoop.Replace("'", "''")}' {verb} {name} 2>&1 | ForEach-Object {{ [string]$_ }}; 'EXIT=' + $LASTEXITCODE", 1_800_000, log, ct);
        if (!Regex.IsMatch(r.StdOut, @"EXIT=(0|)\s*$", RegexOptions.Multiline)) throw new FriendlyException("Scoop 执行失败：" + ProcessRunner.Shorten(r.StdOut));
    }

    private static async Task RunChocoAsync(string name, bool update, Action<string> log, CancellationToken ct)
    {
        var choco = ExtraUpdateSources.ChocoPath() ?? throw new FriendlyException("没有安装 Chocolatey");
        var verb = update ? "upgrade" : "install";
        log($"> choco {verb} {name} -y");
        var r = await ProcessRunner.RunAsync(choco, $"{verb} {ProcessRunner.QuoteArg(name)} -y --no-progress", 1_800_000, Encoding.UTF8, log, ct);
        if (r.ExitCode is not (0 or 1641 or 3010)) throw new FriendlyException($"Chocolatey 退出码 {r.ExitCode}");
    }

    private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

    /// <summary>
    /// v1.11.0 检查：清单可从仓库在线刷新，包名 / 商店 ID 会拼进命令行（Scoop 走 PowerShell），只允许字母、数字和 . _ - / 这几种字符，
    /// 防止清单内容被当成命令执行。
    /// </summary>
    public static bool IsSafeId(string? s) => !string.IsNullOrEmpty(s) && s.Length <= 128 && Regex.IsMatch(s, @"^[A-Za-z0-9][A-Za-z0-9._/\-]*$");

    private static void RequireSafeId(string s, string what)
    {
        if (!IsSafeId(s)) throw new FriendlyException($"清单里的{what}「{s}」含有不允许的字符，已拒绝执行");
    }
}
