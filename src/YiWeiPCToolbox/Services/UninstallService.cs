using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>已安装的程序（来自注册表卸载信息或应用商店包）。</summary>
public sealed partial class InstalledProgram : ObservableObject
{
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime? InstallDate { get; init; }
    public long SizeBytes { get; init; }
    public string InstallLocation { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public string QuietUninstallString { get; init; } = "";
    /// <summary>卸载信息所在的注册表键（商店应用为空）。</summary>
    public string RegistryKey { get; init; } = "";
    public string DisplayIcon { get; init; } = "";
    /// <summary>官网 / 帮助链接（URLInfoAbout 或 HelpLink，v1.6.0）。</summary>
    public string HomeUrl { get; init; } = "";
    public bool IsStoreApp { get; init; }
    public bool Is32Bit { get; init; }
    public bool IsUserScope { get; init; }
    public AppxItem? Appx { get; init; }

    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private bool _isBusy;

    /// <summary>卸载程序文件已不存在（损坏的条目，只能强制删除）。</summary>
    public bool IsBroken { get; set; }

    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    private IconSource? _iconSrc;
    /// <summary>真实图标来源：DisplayIcon → 卸载程序所在 exe → 安装目录主程序 → 应用商店包 Logo。</summary>
    public IconSource IconSrc => _iconSrc ??= new IconSource(DisplayIcon, null, InstallLocation, Appx?.InstallLocation, null, Name);
    /// <summary>v1.7.0：实测安装目录大小（-1 = 还没测 / 无法测）。注册表 EstimatedSize 常常不准或缺失。</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SizeText), nameof(SizeCaption), nameof(EffectiveSize))] private long _measuredBytes = -1;
    /// <summary>排序与合计用：有实测值用实测值，否则用注册表登记值。</summary>
    public long EffectiveSize => MeasuredBytes > 0 ? MeasuredBytes : SizeBytes;
    public string SizeText => EffectiveSize > 0 ? SystemInfoService.FormatBytes(EffectiveSize) : "—";
    public string SizeCaption => MeasuredBytes > 0 ? "实测大小" : SizeBytes > 0 ? "登记大小" : "大小";
    public string DateText => InstallDate?.ToString("yyyy-MM-dd") ?? "—";
    public string KindText => IsStoreApp ? "应用商店" : IsUserScope ? "当前用户" : Is32Bit ? "32 位" : "64 位";
    public bool HasQuiet => !string.IsNullOrWhiteSpace(QuietUninstallString) || IsMsi;
    public bool IsMsi => Regex.IsMatch(UninstallString, @"msiexec", RegexOptions.IgnoreCase) && MsiProductCode != null;
    public string? MsiProductCode
    {
        get
        {
            var m = Regex.Match(UninstallString, @"\{[0-9A-Fa-f\-]{36}\}");
            return m.Success ? m.Value : null;
        }
    }
    public string SubText => string.Join(" · ", new[] { Publisher, Version.Length > 0 ? "版本 " + Version : "" }.Where(s => s.Length > 0));
}

/// <summary>卸载后发现的残留项。</summary>
public sealed partial class Leftover : ObservableObject
{
    public required string Path { get; init; }
    public required bool IsRegistry { get; init; }
    /// <summary>可信度：高 = 名称完全匹配或来自安装目录；中 = 名称部分匹配。</summary>
    public required string Confidence { get; init; }
    public string Reason { get; init; } = "";
    public long Size { get; init; }
    [ObservableProperty] private bool _isChecked;
    public string KindText => IsRegistry ? "注册表" : "文件夹";
    public string Glyph => IsRegistry ? YiWeiPCToolbox.Glyphs.Code : YiWeiPCToolbox.Glyphs.Folder;
    public string SizeText => IsRegistry ? "" : SystemInfoService.FormatBytes(Size);
}

/// <summary>
/// 软件卸载（参考同类工具的通用做法，自行实现）：
/// 读取 HKLM（64 / 32 位）与 HKCU 的 Uninstall 键 + 应用商店包；运行官方卸载程序或静默卸载；
/// 卸载后扫描残留的注册表键与文件夹，先导出 .reg 备份、文件夹移入回收站后再删除；损坏条目可强制删除。
/// </summary>
public static class UninstallService
{
    private static readonly (string Path, bool Is32, bool User)[] Roots =
    {
        (@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false, false),
        (@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", true, false),
        (@"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall", false, true),
    };

    /// <summary>这些名字太通用，绝不作为残留匹配依据，避免误删共享目录。</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "microsoft corporation", "common files", "intel", "nvidia", "amd", "google", "adobe",
        "apple", "packages", "programs", "temp", "app", "apps", "tools", "software", "system", "update", "updater",
        "installer", "setup", "inc", "llc", "ltd", "corporation", "company", "the", "x64", "x86", "64-bit", "32-bit",
        "microsoft shared", "windowsapps", "windows nt", "internet explorer", "windows defender", "windows mail",
        "windows media player", "windows photo viewer", "windows sidebar", "windowspowershell", "reference assemblies",
        "msbuild", "dotnet", "package cache", "nuget", "default", "public", "users", "documents", "desktop",
    };

    public static async Task<List<InstalledProgram>> LoadWin32Async() => await Task.Run(() =>
    {
        var list = new List<InstalledProgram>();
        foreach (var (root, is32, user) in Roots)
        {
            foreach (var sub in RegistryHelper.SubKeyNames(root))
            {
                var keyPath = root + "\\" + sub;
                try
                {
                    using var k = RegistryHelper.OpenRead(keyPath);
                    if (k == null) continue;
                    var name = (k.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (!string.IsNullOrEmpty(k.GetValue("ParentKeyName") as string)) continue;
                    var rel = k.GetValue("ReleaseType") as string;
                    if (rel != null && (rel.Contains("Update", StringComparison.OrdinalIgnoreCase) || rel.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))) continue;
                    var uninst = (k.GetValue("UninstallString") as string ?? "").Trim();
                    var quiet = (k.GetValue("QuietUninstallString") as string ?? "").Trim();
                    if (uninst.Length == 0 && quiet.Length == 0 && k.GetValue("NoRemove") is int nr && nr == 1) continue;

                    long size = 0;
                    if (k.GetValue("EstimatedSize") is int kb && kb > 0) size = kb * 1024L;
                    DateTime? date = null;
                    if (k.GetValue("InstallDate") is string ds && DateTime.TryParseExact(ds.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) date = d;

                    var p = new InstalledProgram
                    {
                        Name = name,
                        Publisher = (k.GetValue("Publisher") as string ?? "").Trim(),
                        Version = (k.GetValue("DisplayVersion") as string ?? "").Trim(),
                        InstallDate = date,
                        SizeBytes = size,
                        InstallLocation = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"'),
                        UninstallString = uninst,
                        QuietUninstallString = quiet,
                        RegistryKey = keyPath,
                        DisplayIcon = (k.GetValue("DisplayIcon") as string ?? "").Trim(),
                        HomeUrl = new[] { k.GetValue("URLInfoAbout") as string, k.GetValue("HelpLink") as string, k.GetValue("URLUpdateInfo") as string }
                            .Select(u => (u ?? "").Trim()).FirstOrDefault(u => u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? "",
                        Is32Bit = is32,
                        IsUserScope = user,
                    };
                    p.IsBroken = DetectBroken(p);
                    list.Add(p);
                }
                catch (Exception e)
                {
                    Logger.Warn($"读取卸载信息失败（{keyPath}）：{e.Message}");
                }
            }
        }
        // 同名同版本（64/32 位重复登记）只保留一个
        return list.GroupBy(p => (p.Name.ToLowerInvariant(), p.Version))
            .Select(g => g.First())
            .OrderBy(p => p.Name, StringComparer.Create(new CultureInfo("zh-CN"), true))
            .ToList();
    });

    /// <summary>应用商店应用（复用预装应用模块的读取逻辑，排除受保护的系统组件）。</summary>
    public static async Task<List<InstalledProgram>> LoadStoreAsync()
    {
        var appx = await AppxService.LoadAsync();
        return appx.Where(a => !a.IsProtected).Select(a => new InstalledProgram
        {
            Name = a.Title,
            Publisher = a.Publisher,
            Version = a.Version,
            IsStoreApp = true,
            Appx = a,
        }).ToList();
    }

    public static void LoadIcons(IEnumerable<InstalledProgram> programs)
    {
        _ = Task.Run(() =>
        {
            foreach (var p in programs.Where(p => !p.IsStoreApp).ToList())
            {
                var spec = p.DisplayIcon;
                if (string.IsNullOrWhiteSpace(spec))
                {
                    var exe = ExtractExe(p.UninstallString);
                    if (exe != null && !exe.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)) spec = exe;
                }
                var img = IconHelper.FromSpec(spec);
                if (img != null) Shell.RunOnUi(() => p.Icon = img);
            }
        });
    }

    private static bool DetectBroken(InstalledProgram p)
    {
        if (p.IsMsi) return false;
        var cmd = p.UninstallString.Length > 0 ? p.UninstallString : p.QuietUninstallString;
        if (cmd.Length == 0) return true;
        var exe = ExtractExe(cmd);
        if (exe == null) return false; // 无法解析的命令不判定为损坏
        if (!Path.IsPathRooted(exe)) return false;
        return !File.Exists(exe);
    }

    /// <summary>从命令行中解析出可执行文件路径。</summary>
    public static string? ExtractExe(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        var idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) return c[..(idx + 4)];
        return c.Split(' ')[0];
    }

    private static (string File, string Args) SplitCommand(string command)
    {
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        var exe = ExtractExe(c) ?? c;
        var rest = c.StartsWith('"') ? c[(exe.Length + 2)..] : c[Math.Min(exe.Length, c.Length)..];
        return (exe, rest.Trim());
    }

    /// <summary>
    /// 运行卸载程序。quiet=true 时优先使用 QuietUninstallString，MSI 程序使用 msiexec /x /qn。
    /// 等待卸载程序退出，再轮询最多 30 秒确认卸载信息是否已从注册表移除。返回是否已卸载。
    /// </summary>
    public static async Task<bool> UninstallAsync(InstalledProgram p, bool quiet, Action<string> report, CancellationToken ct = default)
    {
        if (p.IsStoreApp)
        {
            if (p.Appx == null) throw new FriendlyException("缺少应用包信息。");
            report("正在卸载应用商店应用…");
            await AppxService.UninstallAsync(p.Appx, false);
            HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"卸载应用：{p.Name}", FromLabel = "已安装", ToLabel = "已卸载" });
            return true;
        }

        string file, args;
        if (p.IsMsi)
        {
            file = Path.Combine(ProcessRunner.System32, "msiexec.exe");
            args = quiet ? $"/x {p.MsiProductCode} /qn /norestart" : $"/x {p.MsiProductCode}";
        }
        else if (quiet && p.QuietUninstallString.Length > 0)
        {
            (file, args) = SplitCommand(p.QuietUninstallString);
        }
        else
        {
            if (p.UninstallString.Length == 0) throw new FriendlyException("该程序没有登记卸载命令，请使用「强制删除」。");
            (file, args) = SplitCommand(p.UninstallString);
        }
        if (Path.IsPathRooted(file) && !File.Exists(file))
            throw new FriendlyException("卸载程序文件已不存在（条目已损坏），请使用「强制删除」。");

        report(quiet ? "正在静默卸载…" : "已启动卸载程序，请在弹出的窗口中完成卸载…");
        Logger.Info($"卸载：{p.Name}　命令：{file} {args}");
        using (var proc = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }))
        {
            if (proc == null) throw new FriendlyException("无法启动卸载程序。");
            try { await proc.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { report("已停止等待（卸载程序仍可能在运行）"); return false; }
            if (p.IsMsi && proc.ExitCode is 1602) { report("已取消卸载"); return false; }
            if (p.IsMsi && proc.ExitCode is not (0 or 3010 or 1605)) report($"msiexec 返回代码 {proc.ExitCode}");
        }

        // 很多卸载程序会复制自身到临时目录再运行，主进程立刻退出。轮询注册表确认结果。
        for (var i = 0; i < 30; i++)
        {
            if (!RegistryHelper.KeyExists(p.RegistryKey)) break;
            if (i == 0) report("等待卸载完成…");
            await Task.Delay(1000, CancellationToken.None);
        }
        var removed = !RegistryHelper.KeyExists(p.RegistryKey);
        Logger.Write(removed ? LogLevel.Success : LogLevel.Warning, removed ? $"已卸载：{p.Name}" : $"卸载程序已退出，但「{p.Name}」的卸载信息仍在（可能被取消或需要重启）");
        if (removed) HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"卸载软件：{p.Name}", FromLabel = "已安装", ToLabel = "已卸载" });
        return removed;
    }

    /// <summary>强制删除损坏条目：先备份并删除注册表卸载信息（可在操作历史撤销）。</summary>
    public static async Task ForceRemoveEntryAsync(InstalledProgram p)
    {
        if (p.IsStoreApp || p.RegistryKey.Length == 0) throw new FriendlyException("应用商店应用不支持强制删除。");
        await TweakEngine.RecordRegistryChangeAsync($"强制删除卸载条目：{p.Name}", "存在", "已删除",
            new[] { RegTarget.Tree(p.RegistryKey) },
            () => Task.Run(() => RegistryHelper.DeleteKeyTree(p.RegistryKey)));
    }

    // ───────────── 残留扫描 ─────────────

    private static IEnumerable<string> Tokens(InstalledProgram p)
    {
        var name = Regex.Replace(p.Name, @"\s*[\(\[（].*?[\)\]）]\s*", " ").Trim();
        name = Regex.Replace(name, @"\s+v?\d+(\.\d+)+.*$", "", RegexOptions.IgnoreCase).Trim(); // 去掉版本号
        name = Regex.Replace(name, @"\s+(x64|x86|64-bit|32-bit|\(64-bit\))$", "", RegexOptions.IgnoreCase).Trim();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (name.Length >= 3) set.Add(name);
        if (name.Replace(" ", "").Length >= 4) set.Add(name.Replace(" ", ""));
        if (!string.IsNullOrEmpty(p.InstallLocation))
        {
            var dir = Path.GetFileName(p.InstallLocation.TrimEnd('\\', '/'));
            if (dir.Length >= 3) set.Add(dir);
        }
        return set.Where(t => !Generic.Contains(t));
    }

    private static string PublisherDir(InstalledProgram p)
    {
        var pub = Regex.Replace(p.Publisher, @"[,\.]?\s*(Inc|LLC|Ltd|Co|Corp|Corporation|GmbH|Limited|S\.A\.)\.?$", "", RegexOptions.IgnoreCase).Trim();
        return Generic.Contains(pub) || pub.Length < 3 ? "" : pub;
    }

    /// <summary>扫描残留。只在常见位置按名称精确或前缀匹配，并排除通用目录名。</summary>
    public static async Task<List<Leftover>> ScanLeftoversAsync(InstalledProgram p) => await Task.Run(() =>
    {
        var result = new List<Leftover>();
        var tokens = Tokens(p).ToList();
        var pub = PublisherDir(p);
        if (tokens.Count == 0) return result;

        void AddDir(string path, string confidence, string reason)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                var full = Path.GetFullPath(path).TrimEnd('\\');
                if (result.Any(r => !r.IsRegistry && string.Equals(r.Path, full, StringComparison.OrdinalIgnoreCase))) return;
                if (IsProtectedPath(full)) return;
                result.Add(new Leftover { Path = full, IsRegistry = false, Confidence = confidence, Reason = reason, Size = DirSize(full), IsChecked = confidence == "高" });
            }
            catch { }
        }

        void AddKey(string path, string confidence, string reason)
        {
            if (!RegistryHelper.KeyExists(path)) return;
            if (result.Any(r => r.IsRegistry && string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            result.Add(new Leftover { Path = path, IsRegistry = true, Confidence = confidence, Reason = reason, IsChecked = confidence == "高" });
        }

        // 1) 安装目录本身
        if (!string.IsNullOrEmpty(p.InstallLocation) && p.InstallLocation.Length > 4)
            AddDir(Environment.ExpandEnvironmentVariables(p.InstallLocation), "高", "登记的安装目录");

        // 2) 常见数据目录
        var bases = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"),
        }.Where(b => !string.IsNullOrEmpty(b)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var b in bases)
        {
            foreach (var t in tokens)
            {
                AddDir(Path.Combine(b, t), "高", "名称与软件名一致");
                if (pub.Length > 0) AddDir(Path.Combine(b, pub, t), "高", "位于发布者目录下，名称一致");
            }
            // 发布者目录：只有当其中只剩这一个软件相关的子目录（或为空）时才建议删除
            if (pub.Length > 0)
            {
                var pd = Path.Combine(b, pub);
                try
                {
                    if (Directory.Exists(pd))
                    {
                        var subs = Directory.GetDirectories(pd);
                        var files = Directory.GetFiles(pd);
                        if (files.Length == 0 && subs.All(s => tokens.Any(t => string.Equals(Path.GetFileName(s), t, StringComparison.OrdinalIgnoreCase))))
                            AddDir(pd, "中", "发布者目录，内部只剩该软件的数据");
                    }
                }
                catch { }
            }
            // 前缀匹配（如「Foo Bar 2」对应「Foo Bar」），可信度中
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(b))
                {
                    var n = Path.GetFileName(dir);
                    if (tokens.Any(t => t.Length >= 5 && n.StartsWith(t, StringComparison.OrdinalIgnoreCase) && !string.Equals(n, t, StringComparison.OrdinalIgnoreCase)))
                        AddDir(dir, "中", "名称以软件名开头");
                }
            }
            catch { }
        }

        // 3) 注册表
        var regRoots = new[] { @"HKCU\Software", @"HKLM\SOFTWARE", @"HKLM\SOFTWARE\WOW6432Node" };
        foreach (var r in regRoots)
        {
            foreach (var t in tokens)
            {
                AddKey($@"{r}\{t}", "高", "名称与软件名一致");
                if (pub.Length > 0) AddKey($@"{r}\{pub}\{t}", "高", "位于发布者键下，名称一致");
            }
            if (pub.Length > 0)
            {
                var pk = $@"{r}\{pub}";
                var subs = RegistryHelper.SubKeyNames(pk);
                if (RegistryHelper.KeyExists(pk) && RegistryHelper.ValueNames(pk).Count == 0 &&
                    subs.All(s => tokens.Any(t => string.Equals(s, t, StringComparison.OrdinalIgnoreCase))))
                    AddKey(pk, "中", "发布者键，内部只剩该软件的设置");
            }
        }
        // 4) 卸载信息本身仍残留
        if (p.RegistryKey.Length > 0) AddKey(p.RegistryKey, "高", "卸载信息仍在注册表中");

        return result.OrderBy(r => r.IsRegistry).ThenBy(r => r.Confidence == "高" ? 0 : 1).ToList();
    });

    private static bool IsProtectedPath(string full)
    {
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Path.GetPathRoot(full) ?? "",
        };
        if (roots.Any(r => r.Length > 0 && string.Equals(r.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase))) return true;
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (full.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(full);
        return Generic.Contains(name);
    }

    /// <summary>
    /// v1.7.0：实测安装目录大小。只测登记了安装目录、且目录确实存在的程序；系统目录、盘符根目录、通用共享目录
    /// （如 Common Files）不测，避免把别的软件算进来。最多 4 个并发，可随时取消。
    /// </summary>
    public static async Task MeasureSizesAsync(IReadOnlyList<InstalledProgram> programs, Action<InstalledProgram> onMeasured, CancellationToken ct)
    {
        var targets = programs.Where(p => !p.IsStoreApp && p.InstallLocation.Length > 3).ToList();
        using var gate = new SemaphoreSlim(4);
        var tasks = targets.Select(async p =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                var dir = Environment.ExpandEnvironmentVariables(p.InstallLocation).TrimEnd('\\');
                string full;
                try { full = Path.GetFullPath(dir); } catch { return; }
                if (!Directory.Exists(full) || IsProtectedPath(full)) return;
                var size = await Task.Run(() => DirSize(full, ct), ct).ConfigureAwait(false);
                if (size > 0) { p.MeasuredBytes = size; onMeasured(p); }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Logger.Warn($"实测「{p.Name}」目录大小失败：{e.Message}"); }
            finally { gate.Release(); }
        }).ToList();
        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch (OperationCanceledException) { }
    }

    private static long DirSize(string dir, CancellationToken ct)
    {
        long s = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                ct.ThrowIfCancellationRequested();
                try { s += new FileInfo(f).Length; } catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return s;
    }

    private static long DirSize(string dir)
    {
        long s = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                try { s += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return s;
    }

    /// <summary>删除选中的残留：注册表先快照 + 导出 .reg（可在操作历史撤销），文件夹移入回收站。</summary>
    public static async Task<(int Ok, List<string> Errors)> DeleteLeftoversAsync(string appName, IReadOnlyList<Leftover> items)
    {
        var errors = new List<string>();
        var ok = 0;
        var keys = items.Where(i => i.IsRegistry).Select(i => i.Path).ToList();
        if (keys.Count > 0)
        {
            try
            {
                await TweakEngine.RecordRegistryChangeAsync($"清理残留注册表：{appName}（{keys.Count} 项）", "存在", "已删除",
                    keys.Select(RegTarget.Tree), () => Task.Run(() =>
                    {
                        foreach (var k in keys)
                        {
                            try { RegistryHelper.DeleteKeyTree(k); }
                            catch (Exception e) { lock (errors) errors.Add($"{k}：{e.Message}"); }
                        }
                    }));
                ok += keys.Count - errors.Count;
            }
            catch (Exception e)
            {
                errors.Add("注册表：" + e.Message);
            }
        }
        var dirs = items.Where(i => !i.IsRegistry).Select(i => i.Path).ToList();
        if (dirs.Count > 0)
        {
            var code = await Task.Run(() => NativeEx.MoveToRecycleBin(dirs));
            var left = dirs.Where(Directory.Exists).ToList();
            ok += dirs.Count - left.Count;
            foreach (var d in left) errors.Add($"{d}：无法移入回收站（错误码 {code}，可能正在使用）");
            if (dirs.Count > left.Count)
                HistoryService.Add(new HistoryEntry
                {
                    Kind = "oneway", Title = $"清理残留文件夹：{appName}（{dirs.Count - left.Count} 个，已移入回收站）",
                    FromLabel = "存在", ToLabel = "回收站",
                });
        }
        Logger.Success($"残留清理 - {appName}：成功 {ok} 项，失败 {errors.Count} 项");
        return (ok, errors);
    }

    /// <summary>导出已安装软件列表（v1.6.0）：.csv（UTF-8 带 BOM，Excel 直接打开不乱码）或 .html（本地表格）。</summary>
    public static void ExportList(IEnumerable<InstalledProgram> programs, string file)
    {
        var list = programs.ToList();
        static string Csv(string v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
        if (file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("名称,发布者,版本,类型,大小(字节),安装日期,安装目录,官网");
            foreach (var p in list)
                sb.AppendLine(string.Join(",", Csv(p.Name), Csv(p.Publisher), Csv(p.Version), Csv(p.KindText), p.EffectiveSize.ToString(),
                    Csv(p.InstallDate?.ToString("yyyy-MM-dd") ?? ""), Csv(p.InstallLocation), Csv(p.HomeUrl)));
            File.WriteAllText(file, sb.ToString(), new System.Text.UTF8Encoding(true));
            return;
        }
        static string H(string v) => System.Net.WebUtility.HtmlEncode(v ?? "");
        var h = new System.Text.StringBuilder();
        h.Append("<!doctype html><html lang=\"zh-CN\"><meta charset=\"utf-8\"><title>已安装软件</title><style>body{font-family:'HarmonyOS Sans SC','Microsoft YaHei UI',sans-serif;margin:24px;color:#1f2937}")
         .Append("table{border-collapse:collapse;width:100%;font-size:13px}th,td{border-bottom:1px solid #e5e7eb;padding:6px 8px;text-align:left}th{background:#eff6ff}</style>")
         .Append($"<h2>已安装软件（{list.Count} 个）</h2><p>由一维PC工具箱导出于 {DateTime.Now:yyyy-MM-dd HH:mm}，电脑：{H(Environment.MachineName)}</p>")
         .Append("<table><tr><th>名称</th><th>发布者</th><th>版本</th><th>类型</th><th>大小</th><th>安装日期</th><th>安装目录</th></tr>");
        foreach (var p in list)
            h.Append($"<tr><td>{(p.HomeUrl.Length > 0 ? $"<a href=\"{H(p.HomeUrl)}\">{H(p.Name)}</a>" : H(p.Name))}</td><td>{H(p.Publisher)}</td><td>{H(p.Version)}</td><td>{H(p.KindText)}</td><td>{H(p.SizeText)}</td><td>{H(p.DateText)}</td><td>{H(p.InstallLocation)}</td></tr>");
        h.Append("</table></html>");
        File.WriteAllText(file, h.ToString(), new System.Text.UTF8Encoding(false));
    }

    /// <summary>在注册表编辑器中定位到卸载信息所在的键。</summary>
    public static void OpenInRegedit(string key)
    {
        var full = RegistryHelper.LongRootName(key);
        RegistryHelper.SetRaw(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", "LastKey", (CultureInfo.CurrentUICulture.Name.StartsWith("zh") ? "计算机\\" : "Computer\\") + full, RegistryValueKind.String);
        ProcessRunner.ShellOpen("regedit.exe", "/m");
    }

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) throw new FriendlyException("安装目录不存在或未登记。");
        ProcessRunner.ShellOpen("explorer.exe", ProcessRunner.QuoteArg(path));
    }
}
