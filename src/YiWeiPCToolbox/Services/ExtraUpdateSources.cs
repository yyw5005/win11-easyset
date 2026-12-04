using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.5.1 软件更新的其它来源（winget 之外）。只查不装：
/// • Scoop：检测到本机已装 Scoop 时运行 scoop status（不替用户安装 Scoop）；更新命令 scoop update 名称。
/// • Chocolatey：检测到已装 choco 时运行 choco outdated -r；更新命令 choco upgrade 名称（需管理员）。
/// • 官方版本源：装机必备里主页在 GitHub 的软件，读其 Releases 最新版本号（github.com/…/releases/latest 跳转，不占 API 额度），
///   与本机卸载信息里的版本比较；只给官方下载页链接，不自动下载安装。
/// • Microsoft Store：触发商店自己的更新扫描（MDM 接口 UpdateScanMethod），并打开商店「下载和更新」页。
/// 每条结果都标注来源。
/// </summary>
public static class ExtraUpdateSources
{
    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(6) }) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("YiWeiPCToolbox/" + AppInfo.VersionText.TrimStart('v'));
        return h;
    }

    // ───────────── 版本比较（语义化归一） ─────────────

    /// <summary>取出版本号里的数字段：「v3.9.12.17 (x64)」→ [3,9,12,17]。</summary>
    public static int[] Parts(string v)
    {
        var m = Regex.Match(v ?? "", @"\d+(\.\d+)*");
        if (!m.Success) return Array.Empty<int>();
        return m.Value.Split('.').Select(p => int.TryParse(p.Length > 9 ? p[..9] : p, out var n) ? n : 0).ToArray();
    }

    /// <summary>
    /// latest 是否比 installed 新。只比较两者共有的位数：3.9.12.17 与 3.9.12 视为同一版本（厂商只公布前三位很常见），
    /// 末尾的 0 不影响（1.2 = 1.2.0）。读不出数字时返回 false（不报假更新）。
    /// </summary>
    public static bool IsNewer(string latest, string installed)
    {
        var a = Parts(latest); var b = Parts(installed);
        if (a.Length == 0 || b.Length == 0) return false;
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
            if (a[i] != b[i]) return a[i] > b[i];
        // 共有部分相同：latest 多出的部分全是 0，或者 installed 更长 → 视为相同
        return false;
    }

    // ───────────── Scoop ─────────────

    public static string? ScoopPath()
    {
        var home = Environment.GetEnvironmentVariable("SCOOP") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop");
        var p = Path.Combine(home, "shims", "scoop.ps1");
        return File.Exists(p) ? p : null;
    }

    public static async Task<List<SoftwareUpdateItem>> ScoopAsync(CancellationToken ct)
    {
        var list = new List<SoftwareUpdateItem>();
        var scoop = ScoopPath();
        if (scoop == null) return list;
        var script = $$"""
            $ErrorActionPreference='SilentlyContinue'
            $s = & '{{scoop.Replace("'", "''")}}' status 6>$null 2>$null
            $o = @($s | Where-Object { $_.Name } | ForEach-Object { [pscustomobject]@{ Name=[string]$_.Name; Installed=[string]$_.'Installed Version'; Latest=[string]$_.'Latest Version' } })
            Write-Output ('JSON:' + (ConvertTo-Json -InputObject $o -Compress))
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 180_000, null, ct);
        var jl = r.StdOut.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("JSON:"));
        if (jl == null) return list;
        using var doc = JsonDocument.Parse(jl[5..]);
        IEnumerable<JsonElement> items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray() : new[] { doc.RootElement };
        foreach (var e in items)
        {
            var name = DriverUpdateService.Str(e, "Name"); var latest = DriverUpdateService.Str(e, "Latest");
            if (name.Length == 0 || latest.Length == 0) continue;
            list.Add(new SoftwareUpdateItem
            {
                Name = name, InstalledVersion = DriverUpdateService.Str(e, "Installed"), AvailableVersion = latest, Source = "scoop",
                Command = "scoop update " + name,
            });
        }
        return list;
    }

    // ───────────── Chocolatey ─────────────

    public static string? ChocoPath()
    {
        var root = Environment.GetEnvironmentVariable("ChocolateyInstall") ?? @"C:\ProgramData\chocolatey";
        var p = Path.Combine(root, "bin", "choco.exe");
        return File.Exists(p) ? p : null;
    }

    public static async Task<List<SoftwareUpdateItem>> ChocoAsync(CancellationToken ct)
    {
        var list = new List<SoftwareUpdateItem>();
        var choco = ChocoPath();
        if (choco == null) return list;
        var r = await ProcessRunner.RunAsync(choco, "outdated -r --ignore-unfound", 180_000, Encoding.UTF8, null, ct);
        foreach (var line in r.StdOut.Split('\n'))
        {
            var p = line.Trim().Split('|');
            if (p.Length < 3 || p[0].Length == 0) continue;
            if (p.Length >= 4 && p[3].Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) continue; // 被固定（pinned）的不提示
            list.Add(new SoftwareUpdateItem { Name = p[0], InstalledVersion = p[1], AvailableVersion = p[2], Source = "choco", Command = "choco upgrade " + p[0] + " -y" });
        }
        return list;
    }

    // ───────────── 官方版本源（GitHub Releases） ─────────────

    /// <summary>
    /// 对装机必备里主页在 GitHub 的软件：本机已安装（按名称匹配卸载信息）且 winget 没报更新的，读官方 Releases 最新版本。
    /// </summary>
    public static async Task<List<SoftwareUpdateItem>> OfficialAsync(IReadOnlyCollection<string> alreadyFoundNames, CancellationToken ct)
    {
        var result = new List<SoftwareUpdateItem>();
        var installed = await UninstallService.LoadWin32Async();
        var candidates = new List<(SoftwareItem Item, string Repo, string Installed, string InstalledName)>();
        foreach (var s in WingetService.Catalog)
        {
            var m = Regex.Match(s.Homepage ?? "", @"^https?://github\.com/([^/]+/[^/#?]+)");
            if (!m.Success) continue;
            var key = Regex.Replace(s.Name, @"[\s（(].*$", "").Trim();
            if (key.Length < 2) continue;
            var p = installed.FirstOrDefault(x => x.Name.StartsWith(key, StringComparison.OrdinalIgnoreCase));
            if (p == null || string.IsNullOrWhiteSpace(p.Version)) continue;
            if (alreadyFoundNames.Any(n => n.StartsWith(key, StringComparison.OrdinalIgnoreCase))) continue;
            candidates.Add((s, m.Groups[1].Value.TrimEnd('/'), p.Version, p.Name));
        }
        using var gate = new SemaphoreSlim(6);
        var tasks = candidates.Select(async c =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var tag = await LatestTagAsync(c.Repo, ct);
                if (tag == null || !IsNewer(tag, c.Installed)) return null;
                return new SoftwareUpdateItem
                {
                    Name = c.InstalledName, InstalledVersion = c.Installed, AvailableVersion = tag.TrimStart('v', 'V'), Source = "github",
                    Url = $"https://github.com/{c.Repo}/releases/latest", Publisher = "官方 GitHub 发布页",
                };
            }
            catch (Exception e) { Logger.Info($"读取 {c.Repo} 最新版本失败：{e.Message}"); return null; }
            finally { gate.Release(); }
        });
        foreach (var r in await Task.WhenAll(tasks)) if (r != null) result.Add(r);
        return result;
    }

    /// <summary>读 github.com/{repo}/releases/latest 的跳转地址里的标签名（不调用 API，不受每小时 60 次限制）。</summary>
    private static async Task<string?> LatestTagAsync(string repo, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, $"https://github.com/{repo}/releases/latest");
        using var resp = await Http.SendAsync(req, ct);
        var loc = resp.Headers.Location?.ToString() ?? "";
        var m = Regex.Match(loc, @"/releases/tag/([^/?#]+)");
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
    }

    // ───────────── Microsoft Store ─────────────

    /// <summary>让微软商店扫描应用更新（与商店「获取更新」按钮相同），然后打开「下载和更新」页面。</summary>
    public static async Task<string> StoreScanAsync(CancellationToken ct)
    {
        const string script = """
            try {
              $o = Get-CimInstance -Namespace 'root\cimv2\mdm\dmmap' -ClassName 'MDM_EnterpriseModernAppManagement_AppManagement01' -ErrorAction Stop
              $r = $o | Invoke-CimMethod -MethodName UpdateScanMethod -ErrorAction Stop
              Write-Output ('OK:' + $r.ReturnValue)
            } catch { Write-Output ('ERR:' + $_.Exception.Message) }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000, null, ct);
        try { ProcessRunner.ShellOpen("ms-windows-store://downloadsandupdates"); } catch { }
        var line = r.StdOut.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("OK:") || l.StartsWith("ERR:")) ?? "";
        return line.StartsWith("OK:")
            ? "已让微软商店开始检查应用更新，商店「下载和更新」页面会显示进度。"
            : "无法直接触发商店扫描（" + (line.Length > 4 ? line[4..] : "无返回") + "），已打开商店「下载和更新」页，请点「获取更新」。";
    }
}
