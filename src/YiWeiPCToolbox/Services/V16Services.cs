using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>v1.6.0 新页面用到的服务：公文字体、应用兼容性与显卡偏好、顽固杀软、U 盘启动盘（Ventoy）、磁盘分区一览、打印机管理。</summary>
public static class V16Services
{
    private static string Sys(string exe) => Path.Combine(ProcessRunner.System32, exe);
    private static readonly HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    public static void EnsureRegistered()
    {
        HistoryService.RegisterUndo("fontinstall", e =>
        {
            foreach (var kv in e.Data)
            {
                if (!kv.Key.StartsWith("file:")) continue;
                var file = kv.Value;
                try { RemoveFontResource(file); } catch { }
                try { File.Delete(file); } catch { }
            }
            foreach (var kv in e.Data.Where(k => k.Key.StartsWith("reg:")))
                try { RegistryHelper.DeleteValue(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", kv.Value); } catch { }
            BroadcastFontChange();
            return Task.CompletedTask;
        });
    }

    // ───────────────────────── 公文字体 ─────────────────────────

    public sealed record GovFont(string Name, string Use, string[] Families, string? Substitute, string Source, bool Commercial);

    /// <summary>党政机关公文常用字体（GB/T 9704 版式常见用法）。</summary>
    public static readonly GovFont[] GovFonts =
    {
        new("方正小标宋简体", "公文标题（2 号）", new[] { "方正小标宋简体", "FZXiaoBiaoSong-B05S" }, null,
            "方正字库商用字体。方正官网对个人非商业使用提供免费下载；单位 / 商业使用需要向方正购买授权。本程序不内置、不从第三方网盘下载。", true),
        new("仿宋_GB2312", "正文（3 号）", new[] { "仿宋_GB2312", "FangSong_GB2312" }, "仿宋",
            "原版来自中易，已没有官方免费下载渠道。Windows 自带的「仿宋」字形与之基本一致，可用「一键映射」让写着仿宋_GB2312 的文档自动用系统仿宋显示。", false),
        new("楷体_GB2312", "二级标题", new[] { "楷体_GB2312", "KaiTi_GB2312" }, "楷体",
            "同上，可用 Windows 自带的「楷体」代替。", false),
        new("黑体", "一级标题", new[] { "黑体", "SimHei" }, null, "Windows 自带。", false),
        new("仿宋", "正文（替代仿宋_GB2312）", new[] { "仿宋", "FangSong" }, null, "Windows 自带。", false),
        new("楷体", "二级标题（替代楷体_GB2312）", new[] { "楷体", "KaiTi" }, null, "Windows 自带。", false),
        new("宋体", "表格、附件等", new[] { "宋体", "SimSun" }, null, "Windows 自带。", false),
    };

    /// <summary>本机已安装的字体族名（含中文名）。</summary>
    public static HashSet<string> InstalledFamilies()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies)
        {
            set.Add(f.Source);
            foreach (var n in f.FamilyNames.Values) set.Add(n);
        }
        // 注册表里登记的字体名（「方正小标宋简体 (TrueType)」这类）
        foreach (var root in new[] { @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", @"HKCU\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts" })
        {
            try
            {
                using var k = RegistryHelper.OpenRead(root);
                if (k == null) continue;
                foreach (var v in k.GetValueNames()) foreach (var part in v.Split('&')) set.Add(Regex.Replace(part, @"\s*\(.*\)\s*$", "").Trim());
            }
            catch { }
        }
        return set;
    }

    private const string Substitutes = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontSubstitutes";

    public static bool SubstitutesApplied() =>
        RegistryHelper.GetString(Substitutes, "仿宋_GB2312") == "仿宋" && RegistryHelper.GetString(Substitutes, "楷体_GB2312") == "楷体";

    /// <summary>字体替换：没有仿宋_GB2312 / 楷体_GB2312 时，系统用自带的仿宋 / 楷体显示（大多数软件生效）。可撤销。</summary>
    public static async Task<string> ApplyGovSubstitutesAsync()
    {
        var installed = InstalledFamilies();
        var names = new List<(string From, string To)>();
        if (!installed.Contains("仿宋_GB2312")) names.Add(("仿宋_GB2312", "仿宋"));
        if (!installed.Contains("楷体_GB2312")) names.Add(("楷体_GB2312", "楷体"));
        if (names.Count == 0) return "本机已经安装了仿宋_GB2312 和楷体_GB2312，不需要映射。";
        await TweakEngine.RecordRegistryChangeAsync("公文字体映射（" + string.Join("、", names.Select(n => n.From)) + "）", "未映射", "映射到系统字体",
            new[] { RegTarget.Values(Substitutes, names.Select(n => n.From).ToArray()) },
            () => { foreach (var (f, t) in names) RegistryHelper.SetRaw(Substitutes, f, t, RegistryValueKind.String); return Task.CompletedTask; });
        BroadcastFontChange();
        return "已映射：" + string.Join("；", names.Select(n => $"{n.From} → {n.To}")) +
               "。重新打开 Word / WPS 后，写着这些字体名的文档会用系统字体显示（打印效果与原字体基本一致）。可在操作历史撤销。\n提示：WPS / Word 自己也有「字体替换」设置，个别版本以软件内设置为准。";
    }

    /// <summary>安装用户选择的本地字体文件（.ttf / .otf / .ttc），装到 C:\Windows\Fonts 供所有用户使用。可撤销（删除这些文件）。</summary>
    public static async Task<string> InstallFontFilesAsync(IReadOnlyList<string> files)
    {
        var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var entry = new HistoryEntry { Kind = "fontinstall", Title = $"安装字体 {files.Count} 个", FromLabel = "未安装", ToLabel = "已安装" };
        var ok = new List<string>(); var skipped = new List<string>();
        await Task.Run(() =>
        {
            var i = 0;
            foreach (var src in files)
            {
                var ext = Path.GetExtension(src).ToLowerInvariant();
                if (ext is not (".ttf" or ".otf" or ".ttc")) { skipped.Add(Path.GetFileName(src) + "（格式不支持）"); continue; }
                var dst = Path.Combine(fontsDir, Path.GetFileName(src));
                if (File.Exists(dst)) { skipped.Add(Path.GetFileName(src) + "（已存在）"); continue; }
                File.Copy(src, dst);
                var name = FontDisplayName(dst) ?? Path.GetFileNameWithoutExtension(src);
                var regName = name + (ext == ".otf" ? " (OpenType)" : " (TrueType)");
                RegistryHelper.SetRaw(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", regName, Path.GetFileName(src), RegistryValueKind.String);
                AddFontResource(dst);
                entry.Data["file:" + i] = dst; entry.Data["reg:" + i] = regName; i++;
                ok.Add(name);
            }
        });
        BroadcastFontChange();
        if (ok.Count > 0) HistoryService.Add(entry);
        return (ok.Count > 0 ? $"已安装 {ok.Count} 个字体：{string.Join("、", ok)}。重新打开 Word / WPS 即可使用。可在操作历史撤销（删除这些字体）。" : "没有安装任何字体。")
               + (skipped.Count > 0 ? "\n跳过：" + string.Join("、", skipped) : "");
    }

    private static string? FontDisplayName(string file)
    {
        try
        {
            var g = new System.Windows.Media.GlyphTypeface(new Uri(file));
            var zh = g.FamilyNames.FirstOrDefault(n => n.Key.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)).Value;
            return zh ?? g.FamilyNames.Values.FirstOrDefault();
        }
        catch { return null; }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int AddFontResource(string file);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool RemoveFontResource(string file);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    private static void BroadcastFontChange() { try { SendMessageTimeout((IntPtr)0xFFFF, 0x001D, IntPtr.Zero, IntPtr.Zero, 2, 1000, out _); } catch { } }

    // ───────────────────────── 应用兼容性与 DPI、显卡偏好 ─────────────────────────

    public const string LayersKey = @"HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    public const string GpuKey = @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences";

    public sealed record LayerEntry(string Exe, string Flags, bool Machine);

    public static List<LayerEntry> ReadLayers()
    {
        var list = new List<LayerEntry>();
        foreach (var (root, machine) in new[] { (LayersKey, false), (@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", true) })
        {
            try
            {
                using var k = RegistryHelper.OpenRead(root);
                if (k == null) continue;
                foreach (var n in k.GetValueNames()) list.Add(new LayerEntry(n, (k.GetValue(n) as string ?? "").Trim(), machine));
            }
            catch { }
        }
        return list;
    }

    public static string FlagsText(string flags)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["HIGHDPIAWARE"] = "DPI 缩放由应用程序执行", ["DPIUNAWARE"] = "DPI 缩放由系统执行", ["GDIDPISCALING"] = "系统（增强）",
            ["RUNASADMIN"] = "以管理员身份运行", ["WIN7RTM"] = "兼容 Windows 7", ["WIN8RTM"] = "兼容 Windows 8", ["WINXPSP3"] = "兼容 Windows XP SP3",
            ["DISABLEDXMAXIMIZEDWINDOWEDMODE"] = "禁用全屏优化", ["256COLOR"] = "256 色", ["640X480"] = "640×480 分辨率",
        };
        var parts = flags.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p != "~" && p != "$").Select(p => map.TryGetValue(p, out var t) ? t : p);
        return string.Join("、", parts);
    }

    /// <summary>写入（或删除，flags 为空）某个程序的兼容性设置。可撤销。</summary>
    public static Task SetLayerAsync(string exe, string flags) =>
        TweakEngine.RecordRegistryChangeAsync($"兼容性设置：{Path.GetFileName(exe)}", "原设置", flags.Length == 0 ? "清除" : FlagsText(flags),
            new[] { RegTarget.Values(LayersKey, exe) },
            () =>
            {
                if (flags.Length == 0) RegistryHelper.DeleteValue(LayersKey, exe);
                else RegistryHelper.SetRaw(LayersKey, exe, "~ " + flags, RegistryValueKind.String);
                return Task.CompletedTask;
            });

    public sealed record GpuEntry(string Exe, int Preference);

    public static List<GpuEntry> ReadGpuPreferences()
    {
        var list = new List<GpuEntry>();
        try
        {
            using var k = RegistryHelper.OpenRead(GpuKey);
            if (k == null) return list;
            foreach (var n in k.GetValueNames())
            {
                var v = k.GetValue(n) as string ?? "";
                var m = Regex.Match(v, @"GpuPreference=(\d)");
                list.Add(new GpuEntry(n, m.Success ? int.Parse(m.Groups[1].Value) : 0));
            }
        }
        catch { }
        return list;
    }

    public static string GpuText(int p) => p switch { 1 => "节能（集成显卡）", 2 => "高性能（独立显卡）", _ => "让 Windows 决定" };

    /// <summary>按应用指定显卡（与「设置 → 显示 → 显卡」相同的注册表值）。preference：0 让系统决定 / 1 节能 / 2 高性能；-1 删除。可撤销。</summary>
    public static Task SetGpuPreferenceAsync(string exe, int preference) =>
        TweakEngine.RecordRegistryChangeAsync($"显卡偏好：{Path.GetFileName(exe)}", "原设置", preference < 0 ? "清除" : GpuText(preference),
            new[] { RegTarget.Values(GpuKey, exe) },
            () =>
            {
                if (preference < 0) RegistryHelper.DeleteValue(GpuKey, exe);
                else RegistryHelper.SetRaw(GpuKey, exe, $"GpuPreference={preference};", RegistryValueKind.String);
                return Task.CompletedTask;
            });

    public static List<string> GpuNames()
    {
        try { return Wmi.Query(@"root\cimv2", "SELECT Name FROM Win32_VideoController").Select(r => r.TryGetValue("Name", out var n) ? n?.ToString() ?? "" : "").Where(n => n.Length > 0).ToList(); }
        catch { return new(); }
    }

    /// <summary>清除自定义缩放（LogPixels / Win8DpiScaling），恢复「设置 → 显示 → 缩放」的推荐值。注销后生效。可撤销。</summary>
    public static async Task<string> ResetCustomScalingAsync()
    {
        const string desk = @"HKCU\Control Panel\Desktop";
        var lp = RegistryHelper.GetValue(desk, "LogPixels");
        var w8 = RegistryHelper.GetValue(desk, "Win8DpiScaling");
        if (lp == null && (w8 == null || Convert.ToInt32(w8) == 0)) return "没有发现自定义缩放（LogPixels），当前使用的是系统缩放设置。";
        await TweakEngine.RecordRegistryChangeAsync("清除自定义缩放", lp != null ? $"自定义 {Convert.ToInt32(lp) * 100 / 96}%" : "自定义", "系统推荐缩放",
            new[] { RegTarget.Values(desk, "LogPixels", "Win8DpiScaling") },
            () =>
            {
                try { RegistryHelper.DeleteValue(desk, "LogPixels"); } catch { }
                RegistryHelper.SetRaw(desk, "Win8DpiScaling", 0, RegistryValueKind.DWord);
                return Task.CompletedTask;
            });
        return "已清除自定义缩放，注销并重新登录后恢复为「设置 → 显示 → 缩放」里的推荐值。可在操作历史撤销。";
    }

    // ───────────────────────── 顽固杀软卸载 ─────────────────────────

    public sealed record AvTool(string Vendor, string[] Match, string Tool, string Url);

    /// <summary>各厂商官方卸载工具（只打开厂商官网页面，由用户从官网下载）。</summary>
    public static readonly AvTool[] AvTools =
    {
        new("McAfee 迈克菲", new[] { "McAfee" }, "McAfee Consumer Product Removal（MCPR）", "https://www.mcafee.com/support/s/article/000001616?language=en_US"),
        new("Norton 诺顿", new[] { "Norton", "Symantec" }, "Norton Remove and Reinstall", "https://support.norton.com/sp/en/us/home/current/solutions/kb20080710133834EN"),
        new("Avast", new[] { "Avast" }, "Avast Clear（avastclear）", "https://www.avast.com/uninstall-utility"),
        new("AVG", new[] { "AVG" }, "AVG Clear / AVG Remover", "https://support.avg.com/SupportArticleView?l=en&urlname=Use-AVG-Remover"),
        new("卡巴斯基 Kaspersky", new[] { "Kaspersky" }, "kavremover", "https://support.kaspersky.com/common/uninstall/1464"),
        new("ESET", new[] { "ESET" }, "ESET Uninstaller", "https://support.eset.com/en/kb2289-uninstall-eset-manually-using-the-eset-uninstaller-tool"),
        new("Bitdefender 比特梵德", new[] { "Bitdefender" }, "Bitdefender Uninstall Tool", "https://www.bitdefender.com/consumer/support/answer/2791/"),
    };

    /// <summary>安全中心登记的杀毒软件（root\SecurityCenter2），Windows Server 上没有这个接口。</summary>
    public static List<(string Name, bool Enabled)> RegisteredAntivirus()
    {
        var list = new List<(string, bool)>();
        try
        {
            foreach (var r in Wmi.Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            {
                var name = r.TryGetValue("displayName", out var n) ? n?.ToString() ?? "" : "";
                var state = r.TryGetValue("productState", out var s) && s != null ? Convert.ToInt64(s) : 0;
                if (name.Length > 0) list.Add((name, ((state >> 12) & 0xF) == 1));
            }
        }
        catch { }
        return list;
    }

    // ───────────────────────── U 盘启动盘（Ventoy） ─────────────────────────

    public static string VentoyDir => Path.Combine(AppInfo.CacheDir, "ventoy");

    /// <summary>
    /// 从 Ventoy 官方 GitHub Releases 下载最新 Windows 版，并用同一发布里的 sha256.txt 校验；校验不一致直接删除、拒绝运行。
    /// 返回 Ventoy2Disk.exe 路径。Ventoy 为 GPLv3 开源软件，本程序不内置、不修改它。
    /// </summary>
    public static async Task<string> PrepareVentoyAsync(Action<string> log, CancellationToken ct)
    {
        log("正在查询 Ventoy 最新版本（github.com/ventoy/Ventoy）…");
        using var noRedirect = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = TimeSpan.FromSeconds(20) };
        using var head = await noRedirect.SendAsync(new HttpRequestMessage(HttpMethod.Head, "https://github.com/ventoy/Ventoy/releases/latest"), ct);
        var tag = Regex.Match(head.Headers.Location?.ToString() ?? "", @"/tag/(v[\d.]+)").Groups[1].Value;
        if (tag.Length == 0) throw new FriendlyException("无法读取 Ventoy 最新版本（GitHub 可能无法访问）。可以到官网 www.ventoy.net 手动下载。");
        var ver = tag.TrimStart('v');
        var dir = Path.Combine(VentoyDir, ver);
        var exe = Path.Combine(dir, $"ventoy-{ver}", "Ventoy2Disk.exe");
        if (File.Exists(exe)) { log($"已下载过 Ventoy {ver}。"); return exe; }
        var baseUrl = $"https://github.com/ventoy/Ventoy/releases/download/{tag}/";
        var zipName = $"ventoy-{ver}-windows.zip";
        log($"最新版本 {ver}，正在下载官方校验文件 sha256.txt…");
        var shaText = await Http.GetStringAsync(baseUrl + "sha256.txt", ct);
        var expected = Regex.Match(shaText, @"([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(zipName)).Groups[1].Value.ToLowerInvariant();
        if (expected.Length != 64) throw new FriendlyException("官方 sha256.txt 里找不到 Windows 安装包的校验值，已停止。");
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, zipName);
        log($"正在下载 {zipName}（约 16 MB）…");
        using (var resp = await Http.GetAsync(baseUrl + zipName, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(zip);
            await resp.Content.CopyToAsync(fs, ct);
        }
        string actual;
        await using (var fs = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        log($"SHA-256 官方：{expected}");
        log($"SHA-256 实际：{actual}");
        if (actual != expected) { File.Delete(zip); throw new FriendlyException("下载的文件与官方校验值不一致，已删除，没有运行。请稍后重试或从官网下载。"); }
        log("校验通过，正在解压…");
        ZipFile.ExtractToDirectory(zip, dir, true);
        File.Delete(zip);
        if (!File.Exists(exe)) throw new FriendlyException("解压后没有找到 Ventoy2Disk.exe。");
        return exe;
    }

    public sealed record UsbDisk(int Number, string Model, long Size, string Style);

    public static async Task<List<UsbDisk>> ListUsbDisksAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("@(Get-Disk | Where-Object { $_.BusType -eq 'USB' } | ForEach-Object { [pscustomobject]@{ N=[int]$_.Number; M=[string]$_.FriendlyName; S=[int64]$_.Size; P=[string]$_.PartitionStyle } }) | ConvertTo-Json -Compress", 60_000);
        var list = new List<UsbDisk>();
        var j = r.StdOut.Trim();
        if (!j.StartsWith("[") && !j.StartsWith("{")) return list;
        using var d = JsonDocument.Parse(j);
        IEnumerable<JsonElement> items = d.RootElement.ValueKind == JsonValueKind.Array ? d.RootElement.EnumerateArray() : new[] { d.RootElement };
        foreach (var e in items)
            list.Add(new UsbDisk(e.GetProperty("N").GetInt32(), e.GetProperty("M").GetString() ?? "", e.GetProperty("S").GetInt64(), e.GetProperty("P").GetString() ?? ""));
        return list;
    }

    // ───────────────────────── 磁盘分区一览（只读） ─────────────────────────

    public sealed record PartInfo(int Disk, int Number, string Letter, string Label, string FileSystem, long Size, long Free, long Offset, string Type, bool Aligned4K, bool Aligned1M);
    public sealed record DiskInfo(int Number, string Model, string Bus, string Media, string Style, long Size, string Health, List<PartInfo> Parts);

    public static async Task<List<DiskInfo>> ReadDisksAsync()
    {
        const string script = """
            $pd = @{}; try { Get-PhysicalDisk | ForEach-Object { $pd[[string]$_.DeviceId] = [string]$_.MediaType } } catch {}
            $out = @(Get-Disk | Sort-Object Number | ForEach-Object {
              $d = $_
              $parts = @(Get-Partition -DiskNumber $d.Number -ErrorAction SilentlyContinue | ForEach-Object {
                $v = $null; try { $v = $_ | Get-Volume -ErrorAction Stop } catch {}
                [pscustomobject]@{ N=[int]$_.PartitionNumber; L=[string]$_.DriveLetter; Lb=[string]$(if($v){$v.FileSystemLabel}); Fs=[string]$(if($v){$v.FileSystem});
                  S=[int64]$_.Size; F=[int64]$(if($v){$v.SizeRemaining}else{0}); O=[int64]$_.Offset; T=[string]$_.Type }
              })
              [pscustomobject]@{ N=[int]$d.Number; M=[string]$d.FriendlyName; B=[string]$d.BusType; Md=[string]$pd[[string]$d.Number]; P=[string]$d.PartitionStyle; S=[int64]$d.Size; H=[string]$d.HealthStatus; Parts=$parts }
            })
            ConvertTo-Json -InputObject $out -Depth 4 -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        var j = r.StdOut.Trim();
        var start = j.IndexOf('[');
        if (start < 0) throw new FriendlyException("无法读取磁盘信息：" + r.Combined.Trim());
        using var doc = JsonDocument.Parse(j[start..]);
        var list = new List<DiskInfo>();
        foreach (var d in doc.RootElement.EnumerateArray())
        {
            var parts = new List<PartInfo>();
            if (d.TryGetProperty("Parts", out var ps) && ps.ValueKind == JsonValueKind.Array)
                foreach (var p in ps.EnumerateArray())
                {
                    var off = p.GetProperty("O").GetInt64();
                    var letter = p.GetProperty("L").GetString() ?? "";
                    parts.Add(new PartInfo(d.GetProperty("N").GetInt32(), p.GetProperty("N").GetInt32(), letter.Trim('\0', ' '), p.GetProperty("Lb").GetString() ?? "",
                        p.GetProperty("Fs").GetString() ?? "", p.GetProperty("S").GetInt64(), p.GetProperty("F").GetInt64(), off, p.GetProperty("T").GetString() ?? "",
                        off % 4096 == 0, off % (1024 * 1024) == 0));
                }
            list.Add(new DiskInfo(d.GetProperty("N").GetInt32(), d.GetProperty("M").GetString() ?? "", d.GetProperty("B").GetString() ?? "", d.GetProperty("Md").GetString() ?? "",
                d.GetProperty("P").GetString() ?? "", d.GetProperty("S").GetInt64(), d.GetProperty("H").GetString() ?? "", parts));
        }
        return list;
    }

    // ───────────────────────── 打印机管理 ─────────────────────────

    public sealed record PrinterInfo(string Name, string Status, string Port, string Driver, bool Shared);

    public static async Task<List<PrinterInfo>> ListPrintersAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("@(Get-Printer | ForEach-Object { [pscustomobject]@{ N=[string]$_.Name; S=[string]$_.PrinterStatus; P=[string]$_.PortName; D=[string]$_.DriverName; Sh=[bool]$_.Shared } }) | ConvertTo-Json -Compress", 60_000);
        var j = r.StdOut.Trim();
        var list = new List<PrinterInfo>();
        if (!j.StartsWith("[") && !j.StartsWith("{")) return list;
        using var d = JsonDocument.Parse(j);
        IEnumerable<JsonElement> items = d.RootElement.ValueKind == JsonValueKind.Array ? d.RootElement.EnumerateArray() : new[] { d.RootElement };
        foreach (var e in items) list.Add(new PrinterInfo(e.GetProperty("N").GetString() ?? "", e.GetProperty("S").GetString() ?? "", e.GetProperty("P").GetString() ?? "", e.GetProperty("D").GetString() ?? "", e.GetProperty("Sh").GetBoolean()));
        return list;
    }

    private static string Ps(string s) => "'" + s.Replace("'", "''") + "'";

    public static async Task<string> RemovePrintersAsync(IEnumerable<string> names)
    {
        var n = 0; var errs = new List<string>();
        foreach (var name in names)
        {
            var r = await ProcessRunner.PowerShellAsync($"Remove-Printer -Name {Ps(name)} -ErrorAction Stop", 60_000);
            if (r.ExitCode == 0 && !r.StdErr.Contains("Exception")) n++; else errs.Add(name);
        }
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"删除打印机 {n} 台", FromLabel = "已安装", ToLabel = "已删除（需要时重新添加）" });
        return $"已删除 {n} 台打印机。" + (errs.Count > 0 ? "删除失败：" + string.Join("、", errs) + "（可能正在打印，先清空打印队列再试）" : "");
    }

    public static async Task<string> PrintTestPageAsync(string name)
    {
        var r = await ProcessRunner.PowerShellAsync($"$p = Get-CimInstance Win32_Printer -Filter \"Name='{name.Replace("'", "''").Replace("\\", "\\\\")}'\"; if ($p) {{ (Invoke-CimMethod -InputObject $p -MethodName PrintTestPage).ReturnValue }} else {{ 'NOTFOUND' }}", 60_000);
        var o = r.StdOut.Trim();
        return o == "0" ? $"已向「{name}」发送测试页。" : o.Contains("NOTFOUND") ? "找不到这台打印机。" : $"发送测试页失败（返回 {o}），请检查打印机是否开机、是否联网。";
    }

    public static async Task<List<string>> PrinterDriversAsync()
    {
        var r = await ProcessRunner.PowerShellAsync("Get-PrinterDriver | ForEach-Object { $_.Name }", 60_000);
        return r.StdOut.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().OrderBy(l => l).ToList();
    }

    /// <summary>按 IP 添加网络打印机（标准 TCP/IP 端口），使用本机已有的驱动。</summary>
    public static async Task<string> AddIpPrinterAsync(string ip, string name, string driver)
    {
        if (!System.Net.IPAddress.TryParse(ip.Trim(), out _)) throw new FriendlyException("IP 地址格式不对，例如 192.168.1.20。");
        var port = "IP_" + ip.Trim();
        var script = $"""
            if (-not (Get-PrinterPort -Name {Ps(port)} -ErrorAction SilentlyContinue)) {"{"} Add-PrinterPort -Name {Ps(port)} -PrinterHostAddress {Ps(ip.Trim())} -ErrorAction Stop {"}"}
            Add-Printer -Name {Ps(name)} -DriverName {Ps(driver)} -PortName {Ps(port)} -ErrorAction Stop
            'OK'
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        if (!r.StdOut.Contains("OK")) throw new FriendlyException("添加失败：" + r.Combined.Trim());
        HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"添加网络打印机 {name}（{ip}）", FromLabel = "无", ToLabel = "已添加（不需要时在打印机管理里删除）" });
        return $"已添加打印机「{name}」（{ip}）。可以点「打印测试页」试一下。";
    }
}
