using System.Text.Json;
using System.Text.Json.Serialization;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services.Sources;

/// <summary>官方直链规则。type：direct（固定地址，可跳转）/ page（抓官网页面，用正则取下载地址）/ json（官方接口，按路径取地址）/ webpage（只能打开官网下载页，不自动安装）。</summary>
public sealed class OfficialRule
{
    [JsonPropertyName("type")] public string Type { get; set; } = "webpage";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("regex")] public string? Regex { get; set; }
    /// <summary>页面里有多个匹配时：first（默认）/ max（按版本号取最大）。</summary>
    [JsonPropertyName("pick")] public string? Pick { get; set; }
    [JsonPropertyName("path")] public string? Path { get; set; }
    [JsonPropertyName("fallbackPath")] public string? FallbackPath { get; set; }
    [JsonPropertyName("versionPath")] public string? VersionPath { get; set; }
    /// <summary>从下载地址（或 versionPath 的值）里取版本号的正则（第 1 组）。</summary>
    [JsonPropertyName("version")] public string? Version { get; set; }
    /// <summary>最终下载地址允许的域名后缀（防止规则被引到别的网站）。</summary>
    [JsonPropertyName("hosts")] public List<string> Hosts { get; set; } = new();
}

public sealed class GithubRule
{
    [JsonPropertyName("repo")] public string Repo { get; set; } = "";
    [JsonPropertyName("asset")] public string Asset { get; set; } = "";
}

public sealed class SourceEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>匹配本机已安装程序显示名称的正则（不用 winget 也能判断是否已安装、读到版本）。</summary>
    [JsonPropertyName("match")] public string? Match { get; set; }
    [JsonPropertyName("official")] public OfficialRule? Official { get; set; }
    [JsonPropertyName("github")] public GithubRule? Github { get; set; }
    /// <summary>期望的数字签名发布者（没有官方 SHA-256 时强制校验）。</summary>
    [JsonPropertyName("publisher")] public List<string> Publisher { get; set; } = new();
    /// <summary>静默安装参数；为空表示打开安装程序界面由用户操作（.msi 自动用 msiexec /qn）。</summary>
    [JsonPropertyName("silent")] public string? Silent { get; set; }
    [JsonPropertyName("scoop")] public string? Scoop { get; set; }
    [JsonPropertyName("choco")] public string? Choco { get; set; }
    /// <summary>微软商店产品 ID（通过 winget 的 msstore 源安装；没有商店的 LTSC 跳过）。</summary>
    [JsonPropertyName("msstore")] public string? MsStore { get; set; }
    [JsonPropertyName("homepage")] public string? Homepage { get; set; }
}

public sealed class SourceManifestFile
{
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("updated")] public string Updated { get; set; } = "";
    [JsonPropertyName("items")] public List<SourceEntry> Items { get; set; } = new();
}

/// <summary>
/// v1.11.0 多下载源清单：随程序内嵌一份（data/software-sources.json），启动后从本仓库 raw 地址刷新并缓存到本地；
/// 远程文件格式不对或下载失败时继续使用内嵌 / 已缓存的版本。
/// </summary>
public static class SourceManifest
{
    public const string RemoteUrl = "https://raw.githubusercontent.com/yyw5005/win11-easyset/main/data/software-sources.json";
    private static string CacheFile => System.IO.Path.Combine(AppInfo.CacheDir, "software-sources.json");
    private static SourceManifestFile? _current;
    public static string LoadedFrom { get; private set; } = "内置";

    public static SourceManifestFile Current => _current ??= LoadLocal();

    public static SourceEntry? Find(string id) => Current.Items.FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static SourceManifestFile Parse(string json)
    {
        var m = JsonSerializer.Deserialize<SourceManifestFile>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                ?? throw new FormatException("清单为空");
        if (m.Items.Count == 0) throw new FormatException("清单没有任何条目");
        foreach (var e in m.Items)
        {
            if (string.IsNullOrWhiteSpace(e.Id)) throw new FormatException("有条目缺少 id");
            if (e.Github != null && !System.Text.RegularExpressions.Regex.IsMatch(e.Github.Repo, @"^[\w.-]+/[\w.-]+$")) throw new FormatException($"{e.Id} 的 GitHub 仓库名格式不对");
            if (e.Official is { Type: not "webpage" } o && !o.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new FormatException($"{e.Id} 的官方地址必须是 https");
            if (e.Official is { Type: "page" or "json" or "direct" } o2 && o2.Type != "direct" && o2.Hosts.Count == 0) throw new FormatException($"{e.Id} 缺少允许的下载域名");
        }
        return m;
    }

    private static SourceManifestFile LoadLocal()
    {
        try
        {
            if (File.Exists(CacheFile))
            {
                var cached = Parse(File.ReadAllText(CacheFile));
                var embedded = LoadEmbedded();
                if (cached.Version >= embedded.Version && string.CompareOrdinal(cached.Updated, embedded.Updated) >= 0) { LoadedFrom = "在线清单（缓存）"; return cached; }
                return embedded;
            }
        }
        catch (Exception e) { Logger.Warn("读取缓存的下载源清单失败：" + e.Message); }
        return LoadEmbedded();
    }

    private static SourceManifestFile LoadEmbedded()
    {
        using var s = typeof(SourceManifest).Assembly.GetManifestResourceStream("YiWeiPCToolbox.data.software-sources.json");
        if (s == null) return new SourceManifestFile();
        using var r = new StreamReader(s);
        LoadedFrom = "内置";
        return Parse(r.ReadToEnd());
    }

    /// <summary>启动后后台刷新（失败只写日志）。</summary>
    public static async Task RefreshRemoteAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("YiWeiPCToolbox/" + AppInfo.VersionText.TrimStart('v'));
            var json = await http.GetStringAsync(RemoteUrl);
            var m = Parse(json);
            if (m.Version < Current.Version) return;
            await File.WriteAllTextAsync(CacheFile, json);
            _current = m;
            LoadedFrom = "在线清单 " + m.Updated;
            Logger.Info($"下载源清单已更新：{m.Items.Count} 项（{m.Updated}）");
        }
        catch (Exception e) { Logger.Info("刷新下载源清单失败（继续用本地清单）：" + e.Message); }
    }
}
