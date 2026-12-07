using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>v1.11.0 新增 Locked：被系统锁定、本工具不能自动修改的项——不扣分、单独标注。</summary>
public enum CheckStatus { Good, Warn, Bad, Unknown, Locked }

/// <summary>体检的一项结果。所有数值都来自本次实际读取；读不到时状态为 Unknown，不扣分。</summary>
public sealed partial class HealthItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Title { get; init; }
    public required string Glyph { get; init; }
    /// <summary>扣分规则（展示给用户）。</summary>
    public required string Rule { get; init; }

    [ObservableProperty] private string _measured = "尚未检测";
    [ObservableProperty] private CheckStatus _status = CheckStatus.Unknown;
    [ObservableProperty] private int _deduction;
    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private bool _canAutoFix;
    [ObservableProperty] private string _fixText = "";

    /// <summary>自动修复动作（可安全自动执行的项目）。</summary>
    public Func<Task<string>>? AutoFix { get; set; }
    /// <summary>需要用户自己处理的项目：跳转到对应页面或系统设置。</summary>
    public Action? Navigate { get; set; }
    /// <summary>v1.11.0：修复后重新读取真实状态（而不是直接标成正常）。部分项可能被系统锁定，需要按实际结果显示。</summary>
    public bool RecheckAfterFix { get; set; }

    public string StatusText => Status switch
    {
        CheckStatus.Good => "正常",
        CheckStatus.Warn => "建议处理",
        CheckStatus.Bad => "需要处理",
        CheckStatus.Locked => "系统已锁定",
        _ => IsDone ? "无法读取" : "检测中",
    };
    public string DeductionText => Deduction > 0 ? $"−{Deduction} 分" : "不扣分";
    partial void OnStatusChanged(CheckStatus value) => OnPropertyChanged(nameof(StatusText));
    partial void OnIsDoneChanged(bool value) => OnPropertyChanged(nameof(StatusText));
    partial void OnDeductionChanged(int value) => OnPropertyChanged(nameof(DeductionText));
}

/// <summary>
/// 一键体检：逐项读取真实系统状态并按公开的规则扣分，满分 100。
/// 自动修复只包含安全、可撤销或系统自带的操作；其余项目给出跳转入口由用户决定。
/// </summary>
public static class HealthCheckService
{
    public static List<HealthItem> CreateItems() => new()
    {
        new HealthItem { Id = "junk", Group = "清理", Title = "垃圾文件", Glyph = Glyphs.Broom, Rule = "可清理 ≥ 1 GB 扣 10 分；≥ 200 MB 扣 5 分" },
        new HealthItem { Id = "sysdisk", Group = "清理", Title = "系统盘剩余空间", Glyph = Glyphs.HardDrive, Rule = "剩余 < 10% 扣 15 分；< 20% 扣 5 分" },
        new HealthItem { Id = "startup", Group = "速度", Title = "开机启动项", Glyph = Glyphs.PowerButton, Rule = "已启用 > 15 个扣 10 分；> 8 个扣 5 分" },
        new HealthItem { Id = "diskhealth", Group = "硬件", Title = "硬盘健康状态", Glyph = Glyphs.Health, Rule = "任一硬盘「警告」扣 15 分；「不健康」扣 30 分；读不到不扣分" },
        new HealthItem { Id = "uac", Group = "安全", Title = "用户账户控制（UAC）", Glyph = Glyphs.Admin, Rule = "已关闭扣 15 分" },
        new HealthItem { Id = "firewall", Group = "安全", Title = "Windows 防火墙", Glyph = Glyphs.Shield, Rule = "任一网络配置文件关闭扣 10 分" },
        new HealthItem { Id = "av", Group = "安全", Title = "病毒防护", Glyph = Glyphs.Shield, Rule = "没有任何已启用的杀毒软件实时防护扣 15 分；读不到不扣分" },
        new HealthItem { Id = "guest", Group = "安全", Title = "来宾（Guest）账户", Glyph = Glyphs.Contact, Rule = "已启用扣 5 分" },
        new HealthItem { Id = "rdp", Group = "安全", Title = "远程桌面", Glyph = Glyphs.Devices, Rule = "已开启扣 3 分（如果你确实在用，可以忽略）" },
        new HealthItem { Id = "privacy", Group = "体验", Title = "隐私与体验推荐项", Glyph = Glyphs.Lock, Rule = "每有 1 项未按推荐方案设置扣 1 分，最多扣 10 分" },
        new HealthItem { Id = "ads", Group = "体验", Title = "系统广告与推荐", Glyph = Glyphs.Megaphone, Rule = "每有 1 项未拦截扣 1 分，最多扣 8 分" },
        new HealthItem { Id = "updates", Group = "更新", Title = "待安装的系统更新", Glyph = Glyphs.Sync, Rule = "有需要安装的更新扣 5 分（可选更新、病毒库定义更新不扣分）；有等待重启的更新扣 3 分；读不到不扣分" },
    };

    public static int Score(IEnumerable<HealthItem> items) => Math.Clamp(100 - items.Sum(i => i.Deduction), 0, 100);

    public static async Task RunAsync(IReadOnlyList<HealthItem> items, CancellationToken ct)
    {
        var tasks = items.Select(i => RunOneAsync(i, ct)).ToList();
        await Task.WhenAll(tasks);
    }

    private static void Set(HealthItem i, string measured, CheckStatus status, int deduction) => Shell.RunOnUi(() =>
    {
        i.Measured = measured;
        i.Status = status;
        i.Deduction = status is CheckStatus.Unknown or CheckStatus.Locked ? 0 : deduction;
        i.IsDone = true;
    });

    private static void Fix(HealthItem i, string text, Func<Task<string>>? auto = null, Action? nav = null) => Shell.RunOnUi(() =>
    {
        i.FixText = text;
        i.AutoFix = auto;
        i.Navigate = nav;
        i.CanAutoFix = auto != null;
    });

    /// <summary>重新检测单项（修复后确认真实状态）。</summary>
    public static Task RecheckAsync(HealthItem i) => RunOneAsync(i, CancellationToken.None);

    private static async Task RunOneAsync(HealthItem i, CancellationToken ct)
    {
        Fix(i, "");
        Shell.RunOnUi(() => i.Measured = "检测中…");
        try
        {
            switch (i.Id)
            {
                case "junk": await CheckJunkAsync(i, ct); break;
                case "sysdisk": CheckSysDisk(i); break;
                case "startup": await CheckStartupAsync(i); break;
                case "diskhealth": await CheckDiskHealthAsync(i); break;
                case "uac": CheckUac(i); break;
                case "firewall": CheckFirewall(i); break;
                case "av": await CheckAvAsync(i); break;
                case "guest": await CheckGuestAsync(i); break;
                case "rdp": CheckRdp(i); break;
                case "privacy": await CheckPrivacyAsync(i); break;
                case "ads": await CheckAdsAsync(i); break;
                case "updates": await CheckUpdatesAsync(i); break;
            }
        }
        catch (OperationCanceledException) { Set(i, "已取消", CheckStatus.Unknown, 0); }
        catch (Exception e) { Set(i, "无法读取：" + e.Message, CheckStatus.Unknown, 0); }
    }

    private static async Task CheckJunkAsync(HealthItem i, CancellationToken ct)
    {
        var items = CleanupService.CreateItems().Where(c => c.DefaultChecked).ToList();
        await Task.WhenAll(items.Select(c => CleanupService.ScanAsync(c, ct)));
        var total = items.Where(c => c.Size > 0).Sum(c => c.Size);
        var st = total >= 1L << 30 ? CheckStatus.Bad : total >= 200L << 20 ? CheckStatus.Warn : CheckStatus.Good;
        Set(i, $"可清理 {SystemInfoService.FormatBytes(total)}（{items.Count} 类默认清理项，实测）", st, st == CheckStatus.Bad ? 10 : st == CheckStatus.Warn ? 5 : 0);
        if (total > 0)
            Fix(i, "清理这些垃圾", async () =>
            {
                long freed = 0;
                foreach (var c in items) freed += await CleanupService.CleanAsync(c);
                HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "一键体检：清理垃圾文件", FromLabel = "—", ToLabel = $"释放 {SystemInfoService.FormatBytes(freed)}" });
                return $"释放 {SystemInfoService.FormatBytes(freed)}";
            });
    }

    private static void CheckSysDisk(HealthItem i)
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var d = new DriveInfo(root);
        var pct = d.TotalSize > 0 ? d.AvailableFreeSpace * 100.0 / d.TotalSize : 100;
        var st = pct < 10 ? CheckStatus.Bad : pct < 20 ? CheckStatus.Warn : CheckStatus.Good;
        Set(i, $"{root.TrimEnd('\\')} 剩余 {SystemInfoService.FormatBytes(d.AvailableFreeSpace)} / {SystemInfoService.FormatBytes(d.TotalSize)}（{pct:0.0}%）", st, st == CheckStatus.Bad ? 15 : st == CheckStatus.Warn ? 5 : 0);
        if (st != CheckStatus.Good) Fix(i, "去空间分析", nav: () => Shell.Navigate(typeof(Views.Pages.SpaceAnalyzerPage)));
    }

    private static async Task CheckStartupAsync(HealthItem i)
    {
        var list = await StartupService.LoadAsync(false);
        var n = list.Count(s => s.Enabled);
        var st = n > 15 ? CheckStatus.Bad : n > 8 ? CheckStatus.Warn : CheckStatus.Good;
        Set(i, $"已启用 {n} 个，已禁用 {list.Count - n} 个", st, st == CheckStatus.Bad ? 10 : st == CheckStatus.Warn ? 5 : 0);
        if (st != CheckStatus.Good) Fix(i, "去管理启动项", nav: () => Shell.Navigate(typeof(Views.Pages.StartupPage)));
    }

    private static async Task CheckDiskHealthAsync(HealthItem i)
    {
        var snap = await DiskToolsService.LoadDisksAsync();
        var known = snap.Physical.Where(p => p.Health is "Healthy" or "Warning" or "Unhealthy").ToList();
        if (known.Count == 0) { Set(i, "无法读取（系统没有报告硬盘健康状态）", CheckStatus.Unknown, 0); return; }
        var bad = known.Count(p => p.Health == "Unhealthy");
        var warn = known.Count(p => p.Health == "Warning");
        var st = bad > 0 ? CheckStatus.Bad : warn > 0 ? CheckStatus.Warn : CheckStatus.Good;
        Set(i, string.Join("；", known.Select(p => $"{p.Name}：{p.HealthText}")), st, bad > 0 ? 30 : warn > 0 ? 15 : 0);
        if (st != CheckStatus.Good) Fix(i, "查看详情并尽快备份数据", nav: () => Shell.Navigate(typeof(Views.Pages.DisksPage)));
    }

    private const string UacKey = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    private static void CheckUac(HealthItem i)
    {
        var v = RegistryHelper.GetDword(UacKey, "EnableLUA");
        if (v == null) { Set(i, "已开启（系统默认）", CheckStatus.Good, 0); return; }
        var on = v != 0;
        Set(i, on ? "已开启" : "已关闭", on ? CheckStatus.Good : CheckStatus.Bad, on ? 0 : 15);
        if (!on)
            Fix(i, "重新开启 UAC（重启后生效）", async () =>
            {
                await TweakEngine.RecordRegistryChangeAsync("开启用户账户控制（UAC）", "关闭", "开启", new[] { RegTarget.Values(UacKey, "EnableLUA") },
                    () => Task.Run(() => RegistryHelper.SetValue(UacKey, "EnableLUA", 1, RegKind.DWord)));
                return "已开启，重启电脑后生效";
            });
    }

    private static void CheckFirewall(HealthItem i)
    {
        const string root = @"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
        var profiles = new (string Key, string Name)[] { ("DomainProfile", "域网络"), ("StandardProfile", "专用网络"), ("PublicProfile", "公用网络") };
        var states = profiles.Select(p => (p.Name, On: RegistryHelper.GetDword($@"{root}\{p.Key}", "EnableFirewall"))).ToList();
        if (states.All(s => s.On == null)) { Set(i, "无法读取", CheckStatus.Unknown, 0); return; }
        var off = states.Where(s => s.On == 0).Select(s => s.Name).ToList();
        Set(i, off.Count == 0 ? "三个网络配置文件均已开启" : $"已关闭：{string.Join("、", off)}", off.Count == 0 ? CheckStatus.Good : CheckStatus.Bad, off.Count == 0 ? 0 : 10);
        if (off.Count > 0)
            Fix(i, "开启防火墙", async () =>
            {
                await ProcessRunner.RunCheckedAsync(Path.Combine(ProcessRunner.System32, "netsh.exe"), "advfirewall set allprofiles state on", "开启防火墙");
                HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "开启 Windows 防火墙（全部网络）", FromLabel = "部分关闭", ToLabel = "开启" });
                return "已开启";
            });
    }

    private static async Task CheckAvAsync(HealthItem i)
    {
        var products = await Task.Run(() => Wmi.Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"));
        if (products.Count == 0) { Set(i, "无法读取（安全中心没有返回杀毒软件信息）", CheckStatus.Unknown, 0); return; }
        // productState 的第 2 个字节：0x10 / 0x11 表示实时防护开启（安全中心公开的状态位约定）
        var list = products.Select(p =>
        {
            var name = Convert.ToString(p.GetValueOrDefault("displayName")) ?? "未知";
            var state = Convert.ToUInt32(p.GetValueOrDefault("productState") ?? 0u);
            var on = ((state >> 8) & 0xF0) == 0x10;
            return (name, on);
        }).ToList();
        var anyOn = list.Any(x => x.on);
        Set(i, string.Join("；", list.Select(x => $"{x.name}：{(x.on ? "实时防护已开启" : "实时防护未开启")}")), anyOn ? CheckStatus.Good : CheckStatus.Bad, anyOn ? 0 : 15);
        if (!anyOn) Fix(i, "打开 Windows 安全中心", nav: () => ProcessRunner.ShellOpen("windowsdefender:"));
    }

    private static async Task CheckGuestAsync(HealthItem i)
    {
        var rows = await Task.Run(() => Wmi.Query(@"root\CIMV2", "SELECT Name, Disabled, SID FROM Win32_UserAccount WHERE LocalAccount=True"));
        var guest = rows.FirstOrDefault(r => (Convert.ToString(r.GetValueOrDefault("SID")) ?? "").EndsWith("-501"));
        if (guest == null) { Set(i, "无法读取", CheckStatus.Unknown, 0); return; }
        var disabled = guest.GetValueOrDefault("Disabled") is true;
        Set(i, disabled ? "已禁用" : "已启用", disabled ? CheckStatus.Good : CheckStatus.Warn, disabled ? 0 : 5);
        if (!disabled)
            Fix(i, "禁用来宾账户", async () =>
            {
                var r = await ProcessRunner.PowerShellAsync("try { Get-LocalUser | Where-Object { $_.SID.Value -like '*-501' } | Disable-LocalUser -ErrorAction Stop; 'OK' } catch { 'ERR:' + $_.Exception.Message }");
                if (!r.StdOut.Contains("OK")) throw new FriendlyException("禁用失败：" + r.StdOut.Trim());
                HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "禁用来宾账户", FromLabel = "启用", ToLabel = "禁用" });
                return "已禁用";
            });
    }

    private static void CheckRdp(HealthItem i)
    {
        var v = RegistryHelper.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
        if (v == null) { Set(i, "无法读取", CheckStatus.Unknown, 0); return; }
        var on = v == 0;
        Set(i, on ? "已开启（其他电脑可以远程连接本机）" : "已关闭", on ? CheckStatus.Warn : CheckStatus.Good, on ? 3 : 0);
        if (on) Fix(i, "打开远程桌面设置", nav: () => ProcessRunner.ShellOpen("ms-settings:remotedesktop"));
    }

    private static async Task CheckPrivacyAsync(HealthItem i)
    {
        var rec = TweakCatalog.Recommended.Where(t => t.IsSupported).ToList();
        var differs = await Task.Run(() => rec.Where(t => { try { return t.ReadState() != t.RecommendedKey; } catch { return false; } }).ToList());
        // v1.11.0：被系统锁定的项（改过但被拒绝）不扣分，单独列出
        var locked = differs.Where(t => LockedSettings.IsLocked("tweak:" + t.Id)).ToList();
        var diff = differs.Count - locked.Count;
        var lockText = locked.Count > 0 ? $"；另有 {locked.Count} 项{LockedSettings.ShortText}（不扣分）：{string.Join("、", locked.Select(t => t.Title))}" : "";
        var st = diff == 0 ? (locked.Count > 0 ? CheckStatus.Locked : CheckStatus.Good) : diff > 5 ? CheckStatus.Bad : CheckStatus.Warn;
        Set(i, $"推荐方案共 {rec.Count} 项，其中 {diff} 项与推荐不一致" + lockText, st, Math.Min(10, diff));
        if (diff > 0) Fix(i, "查看并应用推荐方案", nav: () => _ = Shell.ApplyRecommendedAsync());
    }

    private static async Task CheckAdsAsync(HealthItem i)
    {
        var notBlocked = await Task.Run(() => AdBlockService.Items.Where(a => !a.IsBlocked).ToList());
        // v1.11.0：被系统锁定的子项不扣分、逐条标注；能改的照改
        var locked = notBlocked.Where(a => a.IsLocked).ToList();
        var fixable = notBlocked.Except(locked).ToList();
        var sb = new System.Text.StringBuilder($"共 {AdBlockService.Items.Count} 项，未拦截 {fixable.Count} 项");
        if (locked.Count > 0) sb.Append($"，{locked.Count} 项{LockedSettings.ShortText}（不扣分）");
        foreach (var a in fixable) sb.Append("\n· ").Append(a.Title);
        foreach (var a in locked) sb.Append("\n· [系统已锁定] ").Append(a.Title).Append("（请在系统设置中手动关闭）");
        var st = fixable.Count > 0 ? CheckStatus.Warn : locked.Count > 0 ? CheckStatus.Locked : CheckStatus.Good;
        Set(i, sb.ToString(), st, Math.Min(8, fixable.Count));
        Shell.RunOnUi(() => i.RecheckAfterFix = true);
        if (fixable.Count > 0)
            Fix(i, $"拦截 {fixable.Count} 项（可撤销）", async () =>
            {
                var r = await AdBlockService.SetBlockedEachAsync(fixable, true);
                if (r.Done.Count == 0 && r.Locked.Count > 0) throw new TweakBlockedException(LockedSettings.Explain, r.Locked[0].SettingsUri);
                if (r.Done.Count == 0 && r.Failed.Count > 0) throw new FriendlyException(r.Failed[0].Error);
                var msg = $"已拦截 {r.Done.Count} 项";
                if (r.Locked.Count > 0) msg += $"；{r.Locked.Count} 项被系统锁定，已标注（不扣分）";
                if (r.Failed.Count > 0) msg += $"；{r.Failed.Count} 项失败：{r.Failed[0].Error}";
                return msg;
            });
        else if (locked.Count > 0)
        {
            var uri = locked[0].SettingsUri;
            Fix(i, "打开系统设置", nav: () => ProcessRunner.ShellOpen(uri));
        }
    }

    private static async Task CheckUpdatesAsync(HealthItem i)
    {
        var reboot = MaintenanceService.IsRebootPending();
        var rebootText = reboot ? $"；有更新等待重启（来源：{MaintenanceService.RebootPendingSource()}）" : "";
        var (res, note) = await MaintenanceService.CountPendingUpdatesAsync();
        if (res == null)
        {
            Set(i, note + rebootText, reboot ? CheckStatus.Warn : CheckStatus.Unknown, reboot ? 3 : 0);
        }
        else
        {
            var d = (res.Required > 0 ? 5 : 0) + (reboot ? 3 : 0);
            var sb = new System.Text.StringBuilder($"待安装 {res.Required} 个");
            if (res.Optional > 0) sb.Append($"；另有 {res.Optional} 个可选更新，不扣分");
            if (res.Definitions > 0) sb.Append($"；{res.Definitions} 个病毒库定义更新由系统自动安装，不计入");
            sb.Append(rebootText);
            foreach (var t in res.RequiredTitles) sb.Append("\n· ").Append(t);
            if (res.Required > res.RequiredTitles.Count) sb.Append($"\n· …等共 {res.Required} 个");
            foreach (var t in res.OptionalTitles) sb.Append("\n· [可选] ").Append(t);
            if (res.Optional > res.OptionalTitles.Count) sb.Append($"\n· [可选] …等共 {res.Optional} 个");
            Set(i, sb.ToString(), d == 0 ? CheckStatus.Good : CheckStatus.Warn, d);
        }
        if ((res?.Required ?? 0) > 0 || reboot) Fix(i, "打开 Windows 更新", nav: () => ProcessRunner.ShellOpen("ms-settings:windowsupdate"));
    }
}
