using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// 病毒查杀：调用 Windows 自带的 Microsoft Defender（MpCmdRun）进行快速 / 全盘 / 指定位置扫描，更新病毒库，查看威胁记录。
/// 本程序不带病毒库；Defender 被第三方杀毒软件接管时如实提示并引导使用那款软件。
/// </summary>
public sealed class VirusScanPage : ToolPage
{
    private readonly RadarScan _radar = new(190);
    private readonly TextBlock _title = Text("准备就绪", Fs.Stat, true);
    private readonly TextBlock _sub = Caption("选择扫描方式开始。扫描由 Microsoft Defender 完成，本程序只负责调用和展示结果。");
    private readonly TextBlock _elapsed = Caption("");
    private readonly StackPanel _status = new();
    private readonly StackPanel _threats = new();
    private readonly OperationConsole _console = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly WrapPanel _buttons;
    private CancellationTokenSource? _cts;
    private System.Windows.Threading.DispatcherTimer? _tick;

    public VirusScanPage() : base("病毒查杀", Glyphs.Shield, "使用 Windows 自带的 Microsoft Defender 扫描病毒和恶意软件，并查看历史威胁记录")
    {
        _buttons = Wrap(
            Btn("快速扫描", Glyphs.Play, () => ScanAsync(1, null), primary: true),
            Btn("全盘扫描", Glyphs.HardDrive, () => ScanAsync(2, null)),
            Btn("扫描指定位置", Glyphs.Folder, async () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择要扫描的文件夹" };
                if (dlg.ShowDialog() == true) await ScanAsync(3, dlg.FolderName);
            }),
            Btn("停止", Glyphs.Stop, () => _cts?.Cancel()),
            Btn("更新病毒库", Glyphs.Sync, UpdateSigAsync));
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.Children.Add(_radar);
        var right = Stack(_title, _sub, _elapsed, _buttons);
        right.Margin = new Thickness(28, 0, 0, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        _buttons.Margin = new Thickness(0, 16, 0, 0);
        Grid.SetColumn(right, 1);
        hero.Children.Add(right);
        var heroCard = Card(hero, padding: new Thickness(24, 20, 24, 20));
        heroCard.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        Add(heroCard);
        Add(_status);
        Add(_console);
        Add(Section("威胁记录"));
        Add(_threats);
    }

    protected override async Task OnFirstShownAsync() { await RefreshStatusAsync(); await LoadThreatsAsync(); }

    private async Task RefreshStatusAsync()
    {
        _status.Children.Clear();
        var av = await Task.Run(SecurityExtras.ReadAntivirus);
        var d = await SecurityExtras.ReadDefenderAsync();
        var others = av.Where(a => !a.IsDefender && a.RealtimeOn).ToList();
        if (!d.Available)
        {
            _status.Children.Add(Info("无法使用 Microsoft Defender", (d.Error ?? "") + (others.Count > 0 ? $"。当前由「{string.Join("、", others.Select(o => o.Name))}」负责防护，请用它进行查杀。" : ""), InfoBarSeverity.Warning));
            _buttons.IsEnabled = false;
            return;
        }
        if (d.Mode != "Normal" && others.Count > 0)
            _status.Children.Add(Info("Defender 处于被动模式", $"实时防护由「{string.Join("、", others.Select(o => o.Name))}」负责。Defender 仍可手动扫描，但建议以你安装的杀毒软件为准。", InfoBarSeverity.Informational));
        _status.Children.Add(Cols(3,
            StatCard("运行模式", SecurityExtras.ModeText(d.Mode), d.Realtime switch { true => "实时防护：开启", false => "实时防护：关闭", _ => "实时防护：无法读取" }),
            StatCard("病毒库版本", d.SignatureVersion.Length > 0 ? d.SignatureVersion : "无法读取", d.SignatureUpdated is { } t ? $"更新于 {t:yyyy-MM-dd HH:mm}" : "更新时间无法读取"),
            StatCard("上次扫描", d.QuickScanEnd is { } q ? $"快速 {q:MM-dd HH:mm}" : "没有快速扫描记录", d.FullScanEnd is { } f ? $"全盘 {f:MM-dd HH:mm}" : "没有全盘扫描记录")));
    }

    private static Border StatCard(string cap, string main, string sub) => Card(Stack(Caption(cap), Text(main, Fs.Subtitle, true), Caption(sub)), new Thickness(4));

    private async Task ScanAsync(int type, string? path)
    {
        if (_console.IsRunning) return;
        _cts = new CancellationTokenSource();
        var ct = _console.Begin(type switch { 1 => "快速扫描", 2 => "全盘扫描", _ => "扫描：" + path }, false);
        _title.Text = type switch { 1 => "正在快速扫描…", 2 => "正在全盘扫描…", _ => "正在扫描指定位置…" };
        _sub.Text = type == 2 ? "全盘扫描会检查所有文件，通常需要 30 分钟以上，期间可以正常使用电脑。" : "正在检查常见的病毒藏身位置（内存、启动项、系统目录等）。";
        _radar.Start();
        var start = DateTime.Now;
        _tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var rnd = new Random();
        _tick.Tick += (_, _) =>
        {
            _elapsed.Text = $"已用时 {(DateTime.Now - start):mm\\:ss}";
            if (rnd.NextDouble() < 0.5) _radar.Blip(false); // 扫描进行中的装饰光点（不代表发现威胁）
        };
        _tick.Start();
        try
        {
            var found = await SecurityExtras.ScanAsync(type, path, l => Shell.RunOnUi(() => _console.Append(l)), _cts.Token);
            foreach (var _ in found) _radar.Blip(true);
            _title.Text = found.Count == 0 ? "没有发现威胁" : $"发现 {found.Count} 个威胁";
            _sub.Text = found.Count == 0 ? "本次扫描没有发现病毒或恶意软件。" : "Defender 已按默认策略处理（隔离或删除），详情见下方威胁记录。";
            _console.End(true, _title.Text);
            await LoadThreatsAsync();
            await RefreshStatusAsync();
        }
        catch (Exception e)
        {
            _title.Text = _cts.IsCancellationRequested ? "扫描已停止" : "扫描失败";
            _sub.Text = e.Message;
            _console.End(false, e.Message);
        }
        finally
        {
            _tick?.Stop();
            _radar.Stop();
        }
    }

    private async Task UpdateSigAsync()
    {
        if (_console.IsRunning) return;
        _console.Begin("更新病毒库", false);
        try
        {
            var msg = await SecurityExtras.UpdateSignaturesAsync(l => Shell.RunOnUi(() => _console.Append(l)));
            _console.End(true, msg);
            await RefreshStatusAsync();
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task LoadThreatsAsync()
    {
        _threats.Children.Clear();
        var list = await SecurityExtras.ReadThreatsAsync();
        if (list.Count == 0)
        {
            _threats.Children.Add(Caption("没有威胁记录（或无法读取 Defender 的保护历史）。"));
            return;
        }
        foreach (var t in list.Take(30))
        {
            var row = SettingRow(Glyphs.Warning, t.Name, $"{(t.Time is { } tm ? tm.ToString("yyyy-MM-dd HH:mm") : "时间未知")} · {t.Action}{(t.Success == false ? "（处理失败）" : "")}\n{t.Resources}", null);
            _threats.Children.Add(row);
        }
        _threats.Children.Add(Wrap(Btn("在 Windows 安全中心查看保护历史", Glyphs.Shield, () => ProcessRunner.ShellOpen("windowsdefender://threat"))));
    }
}

/// <summary>系统劫持检测：只读扫描浏览器快捷方式、映像劫持、Winlogon、全局注入、代理、hosts；确认后逐项修复，修复可撤销。</summary>
public sealed class HijackCheckPage : ToolPage
{
    private readonly StackPanel _list = new();
    private readonly ScanBadge _badge = new(150);
    private readonly TextBlock _title = Text("还没有检测", Fs.Title, true);
    private readonly TextBlock _sub = Caption("检查快捷方式被追加网址、程序被替换启动、登录时被插入程序、系统代理和 hosts 被修改等常见劫持。只读扫描，修复前会让你确认。");

    public HijackCheckPage() : base("系统劫持检测", Glyphs.Shield, "找出被恶意软件或捆绑软件篡改的系统设置，确认后一键恢复")
    {
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _badge.SetScore(null, "未检测");
        hero.Children.Add(_badge);
        var right = Stack(_title, _sub, Wrap(Btn("开始检测", Glyphs.Search, RunAsync, primary: true)));
        right.Margin = new Thickness(24, 0, 0, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)right.Children[2]).Margin = new Thickness(0, 12, 0, 0);
        Grid.SetColumn(right, 1);
        hero.Children.Add(right);
        var card = Card(hero, padding: new Thickness(24, 16, 24, 16));
        card.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        Add(card);
        Add(_list);
    }

    private async Task RunAsync()
    {
        _list.Children.Clear();
        _badge.StartScan();
        _title.Text = "正在检测…";
        try
        {
            var found = await SecurityExtras.ScanHijackAsync(m => Shell.RunOnUi(() => { _sub.Text = m; }));
            var bad = found.Count(f => f.Severity == "bad");
            _title.Text = bad > 0 ? $"发现 {bad} 处被篡改" : found.Count > 0 ? "没有发现明显劫持，有几项需要你确认" : "没有发现劫持";
            _sub.Text = $"共检查 6 类位置，{found.Count} 条结果。";
            _badge.SetScore(Math.Max(0, 100 - bad * 20 - found.Count(f => f.Severity == "warn") * 10), "安全分");
            var i = 0;
            foreach (var f in found)
            {
                var tone = f.Severity switch { "bad" => PillTone.Critical, "warn" => PillTone.Caution, _ => PillTone.Info };
                var label = f.Severity switch { "bad" => "被篡改", "warn" => "需确认", _ => "提示" };
                FrameworkElement? right = null;
                Border? rowRef = null;
                TextBlock? detailRef = null;
                if (f.Fix != null)
                {
                    var fix = f.Fix;
                    right = Btn(f.FixLabel ?? "修复", Glyphs.Repair, async () =>
                    {
                        if (!await Shell.Dialogs.ConfirmAsync(f.Title, f.Detail + "\n\n修改前会备份，可在「操作历史」撤销。", f.FixLabel ?? "修复")) return;
                        try
                        {
                            var msg = await fix();
                            Shell.Toast.Success(f.Title, msg);
                            // v1.11.0「修好就消失」：修复成功的项淡出移除
                            if (rowRef != null) RemoveAnimated(rowRef, () =>
                            {
                                if (_list.Children.OfType<Border>().Any()) return;
                                _list.Children.Add(new EmptyState { Glyph = Glyphs.Completed, Title = "都处理好了", Description = "可以再检测一次确认。" });
                            });
                        }
                        catch (Exception ex)
                        {
                            // 失败的项保留并写明原因；系统锁定的项标注「系统已锁定」
                            if (detailRef != null) detailRef.Text = (LockedSettings.IsLockError(ex) ? LockedSettings.ShortText + "。" : "修复失败：" + ex.Message + "。") + f.Detail;
                            Shell.Toast.Show(f.Title, LockedSettings.IsLockError(ex) ? LockedSettings.ShortText : "修复失败，原因写在该项下面", Wpf.Ui.Controls.InfoBarSeverity.Warning, durationMs: 4000);
                        }
                    }, primary: f.Severity == "bad");
                }
                var row = SettingRow(Glyphs.Shield, $"[{f.Category}] {f.Title}", f.Detail, Row(MakePill(label, tone), right ?? new TextBlock()), out var detail);
                rowRef = row;
                detailRef = detail;
                _list.Children.Add(row);
                Motion.Rise(row, i++ * 40);
            }
            if (found.Count == 0) _list.Children.Add(new EmptyState { Glyph = Glyphs.Completed, Title = "一切正常", Description = "快捷方式、启动替换、登录项、全局注入、代理和 hosts 都没有发现异常。" });
        }
        finally { _badge.StopScan(); }
    }
}

/// <summary>摄像头 / 麦克风 / 位置使用记录：读取系统自己记录的「最近使用时间」，只读。</summary>
public sealed class PrivacyUsagePage : ToolPage
{
    private readonly StackPanel _list = new();

    public PrivacyUsagePage() : base("隐私使用记录", Glyphs.Lock, "哪些程序最近用过摄像头、麦克风和位置（读取 Windows 自己的记录，只读）")
    {
        var buttons = Wrap(Btn("刷新", Glyphs.Refresh, Refresh, primary: true));
        foreach (var (_, name, uri) in SecurityExtras.Capabilities) buttons.Children.Add(Btn(name + "权限设置", Glyphs.Settings, () => ProcessRunner.ShellOpen(uri)));
        Add(Card(buttons, padding: new Thickness(16, 12, 16, 12)));
        Add(_list);
    }

    protected override Task OnFirstShownAsync() { Refresh(); return Task.CompletedTask; }
    protected override Task OnReshownAsync() { Refresh(); return Task.CompletedTask; }

    private void Refresh()
    {
        _list.Children.Clear();
        List<CapabilityUse> list;
        try { list = SecurityExtras.ReadCapabilityUse(); }
        catch (Exception e) { _list.Children.Add(Info("无法读取", e.Message, InfoBarSeverity.Warning)); return; }
        if (list.Count == 0) { _list.Children.Add(new EmptyState { Glyph = Glyphs.Lock, Title = "没有使用记录", Description = "系统没有记录到任何程序使用摄像头、麦克风或位置。" }); return; }
        foreach (var g in list.GroupBy(x => x.Capability))
        {
            _list.Children.Add(Section(g.Key));
            foreach (var u in g.Take(20))
            {
                var when = u.InUse ? "正在使用" : (u.LastStart is { } ls0 ? $"最近使用 {ls0:yyyy-MM-dd HH:mm}" : "最近使用时间无法读取") + (u.LastStop is { } s && u.LastStart is { } st ? $"，用了 {Dur(s - st)}" : "");
                _list.Children.Add(SettingRow(g.Key == "摄像头" ? Glyphs.View : g.Key == "麦克风" ? Glyphs.Ringer : Glyphs.Globe, u.App, when,
                    u.InUse ? MakePill("正在使用", PillTone.Caution) : null));
            }
        }
    }

    private static string Dur(TimeSpan t) => t.TotalSeconds < 0 ? "—" : t.TotalMinutes < 1 ? $"{t.TotalSeconds:0} 秒" : t.TotalHours < 1 ? $"{t.TotalMinutes:0} 分钟" : $"{t.TotalHours:0.#} 小时";
}

/// <summary>
/// 激活助手（只做合法的事）：查看激活状态 / 版本 / 到期，输入你自己的产品密钥激活，提示数字许可证与绑定微软账户，打开系统激活疑难解答。
/// 不提供、不调用任何 KMS 服务器或破解工具。
/// </summary>
public sealed class ActivationPage : ToolPage
{
    private readonly StackPanel _info = new();
    private readonly OperationConsole _console = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly Wpf.Ui.Controls.TextBox _key = new() { PlaceholderText = "输入你购买的 25 位产品密钥：XXXXX-XXXXX-XXXXX-XXXXX-XXXXX", MinWidth = 420, Margin = new Thickness(0, 0, 8, 0) };

    public ActivationPage() : base("激活助手", Glyphs.Permissions, "查看 Windows 激活状态，用你自己的正版密钥激活，或找回数字许可证")
    {
        Add(Info("只支持正版激活", "本工具不提供也不调用任何 KMS 服务器、激活脚本或破解程序。密钥只交给 Windows 自带的 slmgr 处理，激活请求由微软的激活服务完成。", InfoBarSeverity.Informational));
        Add(_info);
        Add(Section("用电脑自带的正版密钥激活"));
        Add(_oem);
        Add(Section("用产品密钥激活"));
        Add(Card(Stack(
            Caption("适用于：购买了零售版密钥、电脑贴有正版标签、或升级到专业版的情况。更换密钥会把当前密钥替换掉，且无法自动换回（需要重新输入原来的完整密钥）。"),
            Wrap(_key, Btn("安装密钥并激活", Glyphs.Accept, InstallAsync, primary: true))), padding: new Thickness(16, 12, 16, 12)));
        ((FrameworkElement)((StackPanel)((Border)Root.Children[^1]).Child).Children[1]).Margin = new Thickness(0, 12, 0, 0);
        Add(Section("数字许可证与疑难解答"));
        Add(SettingRow(Glyphs.Contact, "绑定微软账户", "数字许可证激活的电脑，建议在「设置 → 账户」登录微软账户。以后更换主板等硬件时，可在激活疑难解答里选「我最近更改了此设备上的硬件」找回激活。",
            Btn("打开账户设置", Glyphs.Settings, () => ProcessRunner.ShellOpen("ms-settings:yourinfo"))));
        Add(SettingRow(Glyphs.Repair, "激活疑难解答", "系统自带的激活问题排查工具（在「设置 → 系统 → 激活」页面中，未激活时才显示「疑难解答」按钮）。",
            Btn("打开激活设置", Glyphs.Settings, () => ProcessRunner.ShellOpen("ms-settings:activation"))));
        Add(SettingRow(Glyphs.Info, "详细许可信息", "运行系统自带的 slmgr /dli（基本信息）与 /xpr（到期时间）。",
            Row(Btn("/dli 信息", null, () => SlmgrAsync("/dli")), Btn("/xpr 到期", null, () => SlmgrAsync("/xpr")))));
        Add(_console);
    }

    private readonly ContentControl _oem = Host();

    protected override async Task OnFirstShownAsync() { await RefreshAsync(); await RefreshOemAsync(); }

    /// <summary>v1.6.0：主板内置的正版 OEM 密钥（品牌机出厂预装 Windows 时写在固件里）。只在版本匹配时提供一键激活。</summary>
    private async Task RefreshOemAsync()
    {
        SystemExtras.OemKeyInfo o;
        try { o = await Task.Run(SystemExtras.ReadOemKey); }
        catch (Exception e) { _oem.Content = Info("无法读取", "读取主板内置密钥失败：" + e.Message, InfoBarSeverity.Warning); return; }
        if (o.Key == null)
        {
            _oem.Content = Card(Stack(Text("这台电脑的主板里没有内置 Windows 密钥", Fs.Body, true),
                Caption("只有出厂预装正版 Windows 的品牌台式机 / 笔记本才有（写在主板固件里）。组装机、后来自己装的系统没有，请用下面的产品密钥激活。")), padding: new Thickness(16, 12, 16, 12));
            return;
        }
        var desc = $"主板里有出厂预装的正版密钥（末 5 位 {o.Key[^5..]}），对应版本：{SystemExtras.EditionText(o.EditionOfKey)}；当前系统：{SystemExtras.EditionText(o.CurrentEdition)}。";
        UIElement right;
        if (o.Matches)
            right = Btn("用主板密钥激活", Glyphs.Accept, async () =>
            {
                if (!await Shell.Dialogs.ConfirmAsync("用主板内置密钥激活", "将用电脑出厂自带的正版密钥替换当前密钥（slmgr /ipk）并联网激活（slmgr /ato）。这是合法的正版激活方式。\n\n确定继续吗？", "激活")) return;
                _console.Begin("用主板内置密钥激活", false);
                try { _console.End(true, await SystemExtras.InstallKeyAsync(o.Key, l => Shell.RunOnUi(() => _console.Append(l)))); await RefreshAsync(); }
                catch (Exception e) { _console.End(false, e.Message); }
            }, primary: true);
        else
        {
            desc += o.EditionOfKey.Length == 0 ? " 读不出密钥对应的版本，为避免装错版本不提供一键激活。" : " 版本不一致（例如家庭版密钥、系统装的是专业版），用这个密钥激活会失败或改变系统版本，所以不提供一键激活。可重装对应版本的系统，或购买当前版本的密钥。";
            right = MakePill("版本不符", PillTone.Caution);
        }
        _oem.Content = SettingRow(Glyphs.Permissions, "主板内置正版密钥（OEM）", desc, right);
    }

    private async Task RefreshAsync()
    {
        _info.Children.Clear();
        var a = await Task.Run(SystemExtras.ReadActivation);
        var ok = a.LicenseStatus == 1;
        var expire = a.GraceMinutes > 0 ? $"剩余 {a.GraceMinutes / 1440} 天" : ok ? "永久（无到期时间）或见 /xpr" : "—";
        _info.Children.Add(Cols(3,
            Card(Stack(Caption("系统版本"), Text(a.Os, Fs.Subtitle, true), Caption(a.Name)), new Thickness(4)),
            Card(Stack(Caption("激活状态"), Row(Text(a.StatusText, Fs.Subtitle, true), MakePill(ok ? "正版已激活" : "需要处理", ok ? PillTone.Success : PillTone.Caution)), Caption("到期：" + expire)), new Thickness(4)),
            Card(Stack(Caption("许可证类型"), Text(SystemExtras.ChannelText(a.Channel), Fs.BodySmall, true), Caption(a.PartialKey.Length > 0 ? "密钥末 5 位：" + a.PartialKey : "")), new Thickness(4))));
        if (a.Error != null) _info.Children.Add(Info("读取失败", a.Error, InfoBarSeverity.Warning));
        if (ok && a.Channel is "Retail" or "OEM:DM")
            _info.Children.Add(Info("可能是数字许可证", "零售或 OEM 预装渠道激活的电脑通常带有数字许可证。是否显示「已使用数字许可证激活」以「设置 → 系统 → 激活」页面为准，建议绑定微软账户。", InfoBarSeverity.Success));
        if (a.Channel == "Volume:GVLK")
            _info.Children.Add(Info("批量许可（KMS）", "这是单位批量授权使用的通道，需要连接单位内部的 KMS 服务器激活。个人电脑请购买零售密钥或使用电脑自带的正版授权。", InfoBarSeverity.Warning));
    }

    private async Task SlmgrAsync(string arg)
    {
        if (_console.IsRunning) return;
        _console.Begin("slmgr " + arg, false);
        var t = await SystemExtras.SlmgrAsync(arg);
        foreach (var l in t.Split('\n')) _console.Append(l.TrimEnd());
        _console.End(true, "完成");
    }

    private async Task InstallAsync()
    {
        var key = (_key.Text ?? "").Trim();
        if (!SystemExtras.IsValidKeyFormat(key)) { Shell.Toast.Warning("密钥格式不对", "应为 5 组、每组 5 位的字母或数字，用「-」隔开。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("安装产品密钥", "将用这个密钥替换当前的产品密钥并联网激活。\n\n• 更换后无法自动换回原来的密钥（需要你重新输入原来的完整密钥）。\n• 版本不匹配的密钥（例如专业版密钥装在家庭版上）会触发版本升级或安装失败。\n\n确定继续吗？", "安装并激活")) return;
        _console.Begin("安装产品密钥并激活", false);
        try
        {
            var msg = await SystemExtras.InstallKeyAsync(key, l => Shell.RunOnUi(() => _console.Append(l)));
            _console.End(true, msg);
            _key.Text = "";
            await RefreshAsync();
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }
}
