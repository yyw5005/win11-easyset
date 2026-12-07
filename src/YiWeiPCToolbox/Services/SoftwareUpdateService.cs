using System.Globalization;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>一条可用的软件更新（来自 winget）。</summary>
public sealed partial class SoftwareUpdateItem : ObservableObject
{
    public required string Name { get; init; }
    /// <summary>winget 软件包 ID；无法确定完整 ID 时为空（只能通过「全部更新」处理）。</summary>
    public string Id { get; init; } = "";
    public string InstalledVersion { get; init; } = "";
    public string AvailableVersion { get; init; } = "";
    public string Source { get; init; } = "";
    public string Publisher { get; set; } = "";
    /// <summary>真实图标来源（与本机已安装程序按名称匹配后填入）。</summary>
    public IconSource? IconSrc { get; set; }
    /// <summary>非 winget 来源：手动更新命令（Scoop / Chocolatey）。</summary>
    public string Command { get; init; } = "";
    /// <summary>非 winget 来源：官方下载页。</summary>
    public string Url { get; init; } = "";

    [ObservableProperty] private bool _isChecked = true;
    [ObservableProperty] private bool _isIgnored;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public string VersionText => $"{(InstalledVersion.Length > 0 ? InstalledVersion : "未知版本")}  →  {AvailableVersion}";
    public string SourceText => Source switch
    {
        "winget" => "winget 官方源",
        "msstore" => "微软应用商店（winget）",
        "scoop" => "Scoop",
        "choco" => "Chocolatey",
        "github" => "官方 GitHub 发布",
        "multi:official" => "软件官网（可直接更新）",
        "multi:github" => "官方 GitHub（可直接更新）",
        "" => "来源未知",
        _ => Source,
    };
    public bool CanUpgrade => Id.Length > 0 && Source is not ("scoop" or "choco" or "github");
}

/// <summary>
/// 软件监测与更新：
/// 1) 已安装软件与版本：读取注册表的卸载信息（与「软件卸载」相同的数据）。
/// 2) 可用更新：优先使用微软官方 PowerShell 模块 Microsoft.WinGet.Client（Get-WinGetPackage，结构化数据）；
///    没有安装该模块时，解析 winget upgrade --include-unknown 的表格输出（按显示宽度切列，兼容中文软件名），
///    被截断的 ID 用 winget export 的完整 ID 补全。
/// 3) 更新：逐个执行 winget upgrade --id … -e（静默安装），忽略列表中的软件不会被更新。
/// </summary>
public static class SoftwareUpdateService
{
    public static event Action? CountChanged;

    public static async Task<List<SoftwareUpdateItem>> CheckAsync(Action<string>? stage = null, CancellationToken ct = default)
    {
        // v1.11.0：没有 winget 不再报错——跳过 winget 部分，其余来源（官网、官方 GitHub、Scoop、Chocolatey）照常检查
        var wingetOk = (await WingetLocator.EnsureAsync()).Ready;
        List<SoftwareUpdateItem>? list = null;
        if (wingetOk)
        {
            stage?.Invoke("正在通过 winget 检查可用更新…");
            try { list = await TryModuleAsync(ct); }
            catch (Exception e) { Logger.Warn("Microsoft.WinGet.Client 模块不可用，改用命令行解析：" + e.Message); }
        }
        else
        {
            stage?.Invoke("没有可用的 winget，跳过 winget 来源，检查其它来源…");
            list = new();
        }

        if (list == null)
        {
            var winget = WingetService.FindWinget()!;
            var r = await ProcessRunner.RunAsync(winget, "upgrade --include-unknown --accept-source-agreements --disable-interactivity",
                300_000, new UTF8Encoding(false), null, ct);
            list = WingetTableParser.Parse(r.StdOut).Select(x => new SoftwareUpdateItem { Name = x.Name, Id = x.Id, InstalledVersion = x.Version, AvailableVersion = x.Available, Source = x.Source }).ToList();
            if (list.Any(i => i.Id.EndsWith('…') || i.Name.EndsWith('…')))
            {
                stage?.Invoke("正在补全被截断的软件 ID…");
                await ResolveTruncatedAsync(list, winget, ct);
            }
            list = list.Select(i => i.Id.EndsWith('…') ? new SoftwareUpdateItem
            {
                Name = i.Name, Id = "", InstalledVersion = i.InstalledVersion, AvailableVersion = i.AvailableVersion, Source = i.Source,
            } : i).ToList();
        }

        // v1.5.1：其它来源（只查不装），每个来源独立失败、不影响 winget 结果
        try { stage?.Invoke("正在检查 Scoop…"); list.AddRange(await ExtraUpdateSources.ScoopAsync(ct)); }
        catch (Exception e) { Logger.Warn("Scoop 检查失败：" + e.Message); }
        try { stage?.Invoke("正在检查 Chocolatey…"); list.AddRange(await ExtraUpdateSources.ChocoAsync(ct)); }
        catch (Exception e) { Logger.Warn("Chocolatey 检查失败：" + e.Message); }
        try
        {
            stage?.Invoke("正在对比软件官网与官方 GitHub 的最新版本…");
            list.AddRange(await Sources.MultiSource.ManifestUpdatesAsync(list.Select(i => i.Name).Concat(list.Select(i => i.Id)).ToList(), ct));
        }
        catch (Exception e) { Logger.Warn("多来源版本检查失败：" + e.Message); }
        try
        {
            stage?.Invoke("正在对比官方版本源（GitHub Releases）…");
            list.AddRange(await ExtraUpdateSources.OfficialAsync(list.Select(i => i.Name).ToList(), ct));
        }
        catch (Exception e) { Logger.Warn("官方版本源检查失败：" + e.Message); }

        var ignored = new HashSet<string>(AppSettings.Current.IgnoredSoftwareUpdates, StringComparer.OrdinalIgnoreCase);
        foreach (var i in list)
        {
            i.IsIgnored = i.Id.Length > 0 && ignored.Contains(i.Id);
            i.IsChecked = !i.IsIgnored && i.CanUpgrade;
        }
        AppSettings.Current.SoftwareLastChecked = DateTime.Now;
        AppSettings.Current.SoftwareUpdateCount = list.Count(i => !i.IsIgnored);
        AppSettings.Current.Save();
        Shell.RunOnUi(() => CountChanged?.Invoke());
        Logger.Info($"软件更新检查完成：{list.Count} 个可更新（忽略 {list.Count(i => i.IsIgnored)} 个）");
        return list.OrderBy(i => i.IsIgnored).ThenBy(i => i.Name, StringComparer.CurrentCulture).ToList();
    }

    public static void SetIgnored(SoftwareUpdateItem item, bool ignored)
    {
        if (item.Id.Length == 0) return;
        var l = AppSettings.Current.IgnoredSoftwareUpdates;
        l.RemoveAll(x => x.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
        if (ignored) l.Add(item.Id);
        item.IsIgnored = ignored;
        if (ignored) item.IsChecked = false;
        if (AppSettings.Current.SoftwareUpdateCount >= 0)
            AppSettings.Current.SoftwareUpdateCount = Math.Max(0, AppSettings.Current.SoftwareUpdateCount + (ignored ? -1 : 1));
        AppSettings.Current.Save();
        CountChanged?.Invoke();
    }

    public static void ClearIgnored()
    {
        AppSettings.Current.IgnoredSoftwareUpdates.Clear();
        AppSettings.Current.Save();
    }

    public static void SetCount(int n)
    {
        AppSettings.Current.SoftwareUpdateCount = n;
        AppSettings.Current.Save();
        CountChanged?.Invoke();
    }

    /// <summary>更新一个软件（静默）。</summary>
    public static async Task UpgradeAsync(SoftwareUpdateItem item, Action<string> progress, CancellationToken ct = default)
    {
        if (!item.CanUpgrade) throw new FriendlyException($"「{item.Name}」的软件 ID 无法完整读取，请使用 winget 命令行或软件自带的更新功能。");
        // v1.11.0：官网 / 官方 GitHub 来源的更新走多来源安装（校验后覆盖安装新版本）
        if (item.Source.StartsWith("multi:"))
        {
            var cat = WingetService.Catalog.FirstOrDefault(c => c.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase)) ?? throw new FriendlyException("目录里找不到这个软件。");
            var via = await Sources.MultiSource.InstallAsync(cat, progress, ct, update: true);
            HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"更新软件：{item.Name}（来源：{via}）", FromLabel = item.InstalledVersion, ToLabel = item.AvailableVersion });
            return;
        }
        var winget = WingetService.FindWinget() ?? throw new FriendlyException("未找到 winget。");
        var args = $"upgrade --id {ProcessRunner.QuoteArg(item.Id)} -e --include-unknown --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";
        if (item.Source is "winget" or "msstore") args += " --source " + item.Source;
        Logger.Info($"winget 更新：{item.Name}（{item.Id}）");
        var r = await ProcessRunner.RunAsync(winget, args, 1_800_000, new UTF8Encoding(false), line =>
        {
            var l = line.Trim();
            if (l.Length > 0 && l.Any(char.IsLetterOrDigit) && !l.All(c => "█▒-\\|/ ".Contains(c))) progress(l.Length > 90 ? l[..90] : l);
        }, ct);
        if (r.ExitCode != 0 && r.ExitCode != unchecked((int)0x8A15002B))
        {
            var hint = r.ExitCode switch
            {
                unchecked((int)0x8A150014) => "在 winget 源中找不到该软件",
                unchecked((int)0x8A150011) => "安装包哈希校验失败",
                unchecked((int)0x8A150101) => "安装程序正在被其它程序使用",
                unchecked((int)0x8A15010B) => "需要重启电脑才能继续",
                unchecked((int)0x8A150109) => "请先关闭正在运行的该软件",
                unchecked((int)0x8A15004F) => "软件安装方式与新版本不一致，需要先卸载再安装",
                unchecked((int)0x8A150056) => "软件被固定（pin）在当前版本",
                unchecked((int)0x8A150061) => "该软件需要明确指定版本才能更新",
                _ => $"退出码 0x{r.ExitCode:X8}",
            };
            throw new FriendlyException($"更新「{item.Name}」失败：{hint}");
        }
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"更新软件：{item.Name}", FromLabel = item.InstalledVersion.Length > 0 ? item.InstalledVersion : "旧版本", ToLabel = item.AvailableVersion });
        Logger.Success($"已更新 {item.Name} 到 {item.AvailableVersion}");
    }

    /// <summary>启动后的后台检查：只在设置开启时运行，结果写入角标并在托盘 / 窗口提示数量。</summary>
    public static async Task BackgroundCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25));
            var list = await CheckAsync();
            var n = list.Count(i => !i.IsIgnored);
            if (n == 0) return;
            Shell.RunOnUi(() =>
            {
                if (System.Windows.Application.Current?.MainWindow is { IsVisible: true })
                    Shell.Toast.Info("软件更新", $"发现 {n} 个软件有新版本。", "查看", () => { Shell.Navigate(typeof(Views.Pages.SoftwareUpdatePage)); return Task.CompletedTask; });
                else
                    TrayIcon.Balloon("软件更新", $"发现 {n} 个软件有新版本，点击打开一维PC工具箱查看。");
            });
        }
        catch (Exception e)
        {
            Logger.Warn("后台检查软件更新失败：" + e.Message);
        }
    }

    // ───────────────────────── Microsoft.WinGet.Client 模块 ─────────────────────────

    private static async Task<List<SoftwareUpdateItem>?> TryModuleAsync(CancellationToken ct)
    {
        const string script = """
            if (-not (Get-Module -ListAvailable -Name Microsoft.WinGet.Client)) { Write-Output 'NOMODULE'; return }
            try {
              Import-Module Microsoft.WinGet.Client -ErrorAction Stop
              $p = @(Get-WinGetPackage -ErrorAction Stop | Where-Object { $_.IsUpdateAvailable } | ForEach-Object {
                [pscustomobject]@{ Name=[string]$_.Name; Id=[string]$_.Id; Installed=[string]$_.InstalledVersion;
                  Available=[string]$(if ($_.AvailableVersions) { $_.AvailableVersions[0] } else { '' }); Source=[string]$_.Source }
              })
              Write-Output ('JSON:' + (ConvertTo-Json -InputObject $p -Depth 3 -Compress))
            } catch { Write-Output ('ERR:' + $_.Exception.Message) }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 300_000, null, ct);
        var lines = r.StdOut.Split('\n').Select(l => l.Trim()).ToList();
        if (lines.Contains("NOMODULE")) return null;
        var err = lines.FirstOrDefault(l => l.StartsWith("ERR:"));
        if (err != null) throw new Exception(err[4..]);
        var jl = lines.FirstOrDefault(l => l.StartsWith("JSON:"));
        if (jl == null) return null;
        using var doc = JsonDocument.Parse(jl[5..]);
        var list = new List<SoftwareUpdateItem>();
        var root = doc.RootElement;
        IEnumerable<JsonElement> items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : root.ValueKind == JsonValueKind.Object ? new[] { root } : Array.Empty<JsonElement>();
        foreach (var e in items)
        {
            var id = DriverUpdateService.Str(e, "Id");
            var avail = DriverUpdateService.Str(e, "Available");
            if (id.Length == 0 || avail.Length == 0) continue;
            list.Add(new SoftwareUpdateItem
            {
                Name = DriverUpdateService.Str(e, "Name") is { Length: > 0 } n ? n : id, Id = id,
                InstalledVersion = DriverUpdateService.Str(e, "Installed"), AvailableVersion = avail, Source = DriverUpdateService.Str(e, "Source"),
            });
        }
        Logger.Info("软件更新：使用 Microsoft.WinGet.Client 模块读取");
        return list;
    }

    /// <summary>用 winget export 的完整 ID 补全被截断（以「…」结尾）的 ID。</summary>
    private static async Task ResolveTruncatedAsync(List<SoftwareUpdateItem> list, string winget, CancellationToken ct)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"yiwei_winget_{Guid.NewGuid():N}.json");
        try
        {
            await ProcessRunner.RunAsync(winget, $"export -o \"{tmp}\" --include-versions --accept-source-agreements --disable-interactivity", 300_000, new UTF8Encoding(false), null, ct);
            if (!File.Exists(tmp)) return;
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(tmp, ct));
            var all = new List<(string Id, string Source)>();
            if (doc.RootElement.TryGetProperty("Sources", out var sources))
                foreach (var s in sources.EnumerateArray())
                {
                    var srcName = s.TryGetProperty("SourceDetails", out var sd) && sd.TryGetProperty("Name", out var sn) ? sn.GetString() ?? "" : "";
                    if (!s.TryGetProperty("Packages", out var pkgs)) continue;
                    foreach (var p in pkgs.EnumerateArray())
                        if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { Length: > 0 } v) all.Add((v, srcName));
                }
            for (var k = 0; k < list.Count; k++)
            {
                var i = list[k];
                if (!i.Id.EndsWith('…')) continue;
                var prefix = i.Id.TrimEnd('…');
                var m = all.Where(a => a.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (m.Count != 1) continue;
                list[k] = new SoftwareUpdateItem
                {
                    Name = i.Name, Id = m[0].Id, InstalledVersion = i.InstalledVersion, AvailableVersion = i.AvailableVersion,
                    Source = i.Source.Length > 0 ? i.Source : m[0].Source,
                };
            }
        }
        catch (Exception e)
        {
            Logger.Warn("补全软件 ID 失败：" + e.Message);
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }
}
