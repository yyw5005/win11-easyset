using System.Net.Http.Headers;
using System.Text.Json;
using Win11EasySet.Core;

namespace Win11EasySet.Services;

public sealed record ReleaseInfo(Version Version, string Tag, string Url, string Notes, bool IsNewer);

/// <summary>通过 GitHub Releases API 检查新版本（仓库由 AppInfo.RepoOwner / RepoName 常量决定）。</summary>
public static class UpdateService
{
    public static async Task<ReleaseInfo> CheckAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Win11EasySet", AppInfo.VersionText.TrimStart('v')));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        HttpResponseMessage resp;
        try
        {
            resp = await http.GetAsync(AppInfo.LatestReleaseApi);
        }
        catch (Exception e)
        {
            throw new FriendlyException("无法连接 GitHub：" + e.Message);
        }
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new FriendlyException("仓库暂未发布任何版本。");
        if (!resp.IsSuccessStatusCode)
            throw new FriendlyException($"GitHub 返回 {(int)resp.StatusCode}，请稍后再试。");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? AppInfo.ReleasesUrl : AppInfo.ReleasesUrl;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var ver = ParseVersion(tag);
        var cur = AppInfo.Version;
        var isNewer = ver > new Version(cur.Major, cur.Minor, Math.Max(cur.Build, 0));
        return new ReleaseInfo(ver, tag, url, notes, isNewer);
    }

    public static Version ParseVersion(string tag)
    {
        var s = tag.Trim().TrimStart('v', 'V');
        var dash = s.IndexOfAny(new[] { '-', '+' });
        if (dash > 0) s = s[..dash];
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);
    }
}
