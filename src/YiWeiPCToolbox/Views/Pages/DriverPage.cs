using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Views;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>驱动管理：已安装驱动、问题设备、通过 Windows 更新检测与安装驱动更新。</summary>
public sealed class DriverPage : ToolPage
{
    private readonly OperationConsole _console = new();
    private TextBlock _stInstalled = null!, _stProblem = null!, _stUpdates = null!, _stChecked = null!;
    private TextBlock _stInstalledSub = null!, _stProblemSub = null!, _stUpdatesSub = null!, _stCheckedSub = null!;
    private readonly ContentControl _problemHost = Host();
    private readonly ContentControl _updateHost = Host();
    private readonly ContentControl _driverHost = Host();
    private readonly CheckBox _restorePoint = new() { Content = "安装前先创建系统还原点（推荐）", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    private List<InstalledDriver> _drivers = new();
    private List<DriverUpdate> _updates = new();
    private List<ProblemDevice> _problems = new();
    private List<StorePackage> _store = new();
    private bool _searchedThisSession;
    /// <summary>本次运行里已修复但要重启才生效的设备：不再算作问题，显示「已修复，重启后生效」。</summary>
    private static readonly HashSet<string> RebootPending = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _problemList = new();
    private FrameworkElement? _problemStatCard;
    private readonly StackPanel _ignoredHost = new() { Margin = new Thickness(0, 4, 0, 8) };

    /// <summary>被用户忽略的设备（不计入角标与问题数，可恢复）。</summary>
    private static bool IsIgnored(ProblemDevice p) => AppSettings.Current.IgnoredDevices.Contains(p.DeviceId, StringComparer.OrdinalIgnoreCase);
    private string _filter = "";
    private bool _onlyProblem;
    private int _showLimit = 150;

    public DriverPage() : base("驱动检测与更新", Glyphs.Devices,
        "发现有问题的设备并一键修复；驱动更新只来自 Windows 更新（微软官方渠道），不使用任何第三方驱动库",
        Row(Btn("创建还原点", Glyphs.UpdateRestore, Shell.CreateRestorePointAsync),
            Btn("驱动备份", Glyphs.Save, () => Shell.Navigate(typeof(MaintenancePage))),
            Btn("设备管理器", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("devmgmt.msc"))))
    {
        Header.Accent = Palette.Gradient(Palette.Driver);
        // v1.11.0：执行日志默认折叠；失败原因只写在设备卡片上，日志标题栏不再重复整句
        _console.CollapsibleLog = true;
        _console.CompactEnd = true;
        Add(Cols(4,
            Stat("已安装驱动", out _stInstalled, out _stInstalledSub, Glyphs.Devices),
            (_problemStatCard = Stat("问题设备", out _stProblem, out _stProblemSub, Glyphs.Warning)),
            Stat("可用驱动更新", out _stUpdates, out _stUpdatesSub, Glyphs.Download),
            Stat("上次检查更新", out _stChecked, out _stCheckedSub, Glyphs.Clock)));
        var s = AppSettings.Current;
        _stUpdates.Text = s.DriverUpdateCount >= 0 ? s.DriverUpdateCount.ToString() : "未检查";
        _stUpdatesSub.Text = s.DriverUpdateCount >= 0 ? "上次检查的结果" : "点击「检查驱动更新」";
        _stChecked.Text = s.DriverLastChecked?.ToString("MM-dd HH:mm") ?? "从未";
        _stCheckedSub.Text = "数据来自 Windows 更新";
        // v1.11.0：角标构成说明改为悬停提示（挂在「问题设备」统计卡上），不再占一整行

        // v1.10.0：问题设备每项都有对应的修复按钮；顶部「一键修复全部」按顺序处理，修好的项自动消失
        var head = new Grid { Margin = new Thickness(0, Sp.S5, 0, Sp.S2) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var secTitle = Section("有问题的设备");
        secTitle.Margin = new Thickness(0);
        secTitle.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(secTitle);
        var headBtns = Row(Btn("重新扫描", Glyphs.Refresh, () => LoadAsync(quiet: false), BtnKind.Subtle),
            Btn("一键修复全部", Glyphs.Repair, FixAllAsync, BtnKind.Primary));
        headBtns.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(headBtns, 1);
        head.Children.Add(headBtns);
        Add(head);
        Add(_problemHost);
        Add(_ignoredHost);

        Add(_console);
        Add(Section("驱动更新（来自 Windows 更新）"));
        Add(Info("说明", "通过 Windows 自带的「Windows 更新代理」搜索微软为本机硬件提供的驱动（与「设置 › Windows 更新 › 可选更新」同源）。" +
                       "显卡等驱动若想用最新版，也可以到硬件厂商官网下载。安装驱动有一定风险，建议先创建还原点并备份驱动。"));
        Add(Card(Stack(
            Wrap(Btn("检查驱动更新", Glyphs.Search, SearchAsync, primary: true),
                Btn("安装选中的更新", Glyphs.Download, InstallAsync),
                Btn("打开系统的可选更新", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen(SystemActions.OsBuild >= 19041 ? "ms-settings:windowsupdate-optionalupdates" : "ms-settings:windowsupdate"))),
            _restorePoint), padding: new Thickness(16, 12, 16, 12)));
        Add(_updateHost);

        Add(Section("已安装的驱动"));
        var onlyProblem = new CheckBox { Content = "只看有问题的设备", Margin = new Thickness(0, 0, 0, 12) };
        onlyProblem.Click += (_, _) => { _onlyProblem = onlyProblem.IsChecked == true; _showLimit = 150; RenderDrivers(); };
        Add(Search("搜索设备名称、厂商、版本或 INF 文件名", t => { _filter = t.Trim(); _showLimit = 150; RenderDrivers(); }));
        Add(onlyProblem);
        Add(_driverHost);
    }

    protected override async Task OnFirstShownAsync()
    {
        // 上次检查到、还没安装的驱动更新（和角标数字一致）；安装前会重新向 Windows 更新确认
        _updates = DriverUpdateService.LoadCache();
        if (_updates.Count > 0) RenderUpdates(fromCache: true);
        await LoadAsync(quiet: false);
    }

    private async Task LoadAsync(bool quiet)
    {
        if (!quiet)
        {
            _driverHost.Content = Skeleton.CardList(6);
            if (_problems.Count == 0) _problemHost.Content = Skeleton.CardList(1);
            // v1.11.0：读取中不再显示「—」
            if (_problems.Count == 0) { _stInstalled.Text = "读取中…"; _stProblem.Text = "读取中…"; }
        }
        try
        {
            var loadStore = DeviceRepairService.EnumDriverStoreAsync();
            var (drivers, problems) = await DriverUpdateService.LoadAsync();
            try { _store = await loadStore; } catch { _store = new(); }
            _drivers = drivers;
            _problems = problems;
            _stInstalled.Text = drivers.Count.ToString();
            _stInstalledSub.Text = $"{drivers.Select(d => d.DeviceClass).Distinct().Count()} 类设备";
            RenderProblems();
            RenderDrivers();
        }
        catch (Exception e)
        {
            _driverHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "无法读取驱动列表", Description = e.Message };
            _problemHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "无法读取设备状态", Description = e.Message };
            _stInstalled.Text = "无法读取";
            _stProblem.Text = "无法读取";
            _stProblemSub.Text = "";
        }
    }

    /// <summary>需要处理的问题（不含已禁用 / 未连接 / 已修复待重启）——和角标同一口径。</summary>
    private IEnumerable<ProblemDevice> RealProblems => _problems.Where(p => !p.IsSoft && !RebootPending.Contains(p.DeviceId) && !IsIgnored(p));

    private void UpdateCounts()
    {
        var real = RealProblems.Count();
        IssueCounts.SetDriverProblems(real);
        _stProblem.Text = real.ToString();
        var soft = _problems.Count(p => p.IsSoft);
        _stProblemSub.Text = real == 0 ? (soft > 0 ? $"另有 {soft} 个已禁用 / 未连接" : "所有设备工作正常") : "需要处理";
        var upd = Math.Max(0, IssueCounts.DriverUpdates);
        if (_problemStatCard != null)
            _problemStatCard.ToolTip = $"导航角标 {IssueCounts.DriverBadge} = 问题设备 {real} + 驱动更新 {upd}（已禁用、未连接、已忽略的设备不计入）";
        RenderIgnored();
    }

    private void RenderProblems()
    {
        _problemList.Children.Clear();
        var ordered = _problems.Where(p => !IsIgnored(p)).OrderBy(p => RebootPending.Contains(p.DeviceId) ? 2 : p.IsSoft ? 1 : 0).ThenBy(p => p.Name).ToList();
        foreach (var p in ordered) _problemList.Children.Add(ProblemCard(p));
        _problemHost.Content = _problemList;
        ShowProblemEmptyIfNeeded();
        UpdateCounts();
        FadeIn(_problemList);
    }

    private void ShowProblemEmptyIfNeeded()
    {
        if (_problemList.Children.Count > 0) return;
        _problemHost.Content = ResultLine(SymbolRegular.CheckmarkCircle24, Palette.Health, "没有问题设备了", "所有设备工作正常。可以接着「检查驱动更新」看看有没有更新的驱动。");
    }

    /// <summary>一个问题设备：名称、类别、问题代码与中文解释、建议操作、对应的修复按钮、状态行（进度 / 失败原因）。</summary>
    private Border ProblemCard(ProblemDevice p)
    {
        var pending = RebootPending.Contains(p.DeviceId);
        var warn = !p.IsSoft && !pending;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = pending ? SymbolTile(SymbolRegular.ArrowClockwise24, Palette.Brand, 36)
            : warn ? SymbolTile(SymbolRegular.Warning24, Palette.Warning, 36) : SymbolTile(SymbolRegular.Info24, Palette.Brand, 36);
        tile.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(tile);

        var title = Row(Text(p.Name, Fs.Body, true, wrap: false));
        ((TextBlock)title.Children[0]).TextTrimming = TextTrimming.CharacterEllipsis;
        title.Children.Add(MakePill(pending ? "已修复，重启后生效" : $"代码 {p.Code}", pending ? PillTone.Success : warn ? PillTone.Caution : PillTone.Neutral));
        var cls = p.ClassName.Length > 0 ? DriverUpdateService.ClassName(p.ClassName) + " · " : "";
        var status = Caption("");
        status.Visibility = Visibility.Collapsed;
        status.Margin = new Thickness(0, 6, 0, 0);
        var mid = Stack(title, Caption(cls + p.CodeText), Caption(pending ? "重启电脑后设备会按新驱动工作。" : p.Advice), status);
        mid.Margin = new Thickness(Sp.S4, 0, Sp.S3, 0);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);

        var card = Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12));
        card.Tag = p;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(actions, 2);
        g.Children.Add(actions);
        if (pending) return card;

        async Task Run(string what, Func<Action<string>, Task<DeviceFixResult>> op)
        {
            if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
            var ct = _console.Begin($"{what}：{p.Name}", canCancel: false);
            status.Visibility = Visibility.Visible;
            status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            status.Text = "正在处理…";
            void Out(string line) { _console.Append(line); Shell.RunOnUi(() => status.Text = line); }
            DeviceFixResult r;
            try { r = await op(Out); }
            catch (Exception e) { r = new DeviceFixResult(false, false, e.Message); }
            _console.End(r.Ok, $"{p.Name}：{r.Message}");
            OnFixed(p, card, status, r);
        }

        var more = new ContextMenu();
        void MenuItem(string header, string glyph, Action a)
        {
            var mi = new System.Windows.Controls.MenuItem { Header = header, Icon = UiKit.Icon(glyph) };
            mi.Click += (_, _) => a();
            more.Items.Add(mi);
        }
        switch (p.Code)
        {
            case 22:
                actions.Children.Add(Btn("启用设备", Glyphs.Play, () => Run("启用设备", _ => DeviceRepairService.EnableAsync(p)), BtnKind.Primary));
                break;
            case 45:
                actions.Children.Add(Btn("清理残留设备", Glyphs.Delete, async () =>
                {
                    if (!await Shell.Dialogs.ConfirmAsync("清理残留设备",
                            $"将从系统里移除「{p.Name}」的设备记录。\n\n这个设备当前没有连接到电脑。移除后它不再出现在设备列表里；以后重新插上，Windows 会自动重新识别并安装驱动。\n此操作无法自动撤销。", "移除", danger: true)) return;
                    await Run("清理残留设备", _ => DeviceRepairService.RemoveAsync(p));
                }));
                break;
            default:
                actions.Children.Add(Btn("自动修复", Glyphs.Repair, () => Run("自动修复", o => AutoFixAsync(p, o)), BtnKind.Primary));
                MenuItem("重新安装驱动（移除设备后重新识别）", Glyphs.Refresh, () => _ = ConfirmReinstall());
                break;
        }
        var older = DeviceRepairService.FindRollbackCandidate(p.CurrentInf, _store);
        if (older != null)
            MenuItem($"回滚驱动到 {older.VersionText}", Glyphs.Undo, () => _ = ConfirmRollback());
        if (!p.IsSoft) MenuItem("忽略此设备（不计入问题数）", Glyphs.Hide, () => Ignore(p, card));
        MenuItem("打开设备属性", Glyphs.OpenInNewWindow, () => OpenDeviceProperties(p.DeviceId));
        MenuItem("复制硬件 ID", Glyphs.Copy, () =>
        {
            try { Clipboard.SetText(string.Join(Environment.NewLine, p.HardwareIds.Length > 0 ? p.HardwareIds : new[] { p.DeviceId })); Shell.Toast.Success("已复制", "可以到硬件厂商官网或微软更新目录按硬件 ID 搜索驱动。"); }
            catch (Exception e) { Shell.ShowError("复制硬件 ID", e); }
        });
        MenuItem("在微软更新目录按硬件 ID 搜索", Glyphs.Search, () =>
            ProcessRunner.ShellOpen("https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(p.FirstHardwareId)));
        var moreBtn = Btn("更多", Glyphs.More, () => { more.PlacementTarget = actions; more.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; more.IsOpen = true; return Task.CompletedTask; }, BtnKind.Subtle);
        moreBtn.Margin = new Thickness(0);
        moreBtn.ToolTip = "更多修复方式、设备属性、复制硬件 ID";
        actions.Children.Add(moreBtn);
        card.ContextMenu = more;
        return card;

        async Task ConfirmReinstall()
        {
            if (!await Shell.Dialogs.ConfirmAsync("重新安装驱动",
                    $"将移除「{p.Name}」，然后重新扫描硬件，让 Windows 从本机驱动库重新匹配驱动。\n\n过程中这个设备会短暂不可用（显卡会黑屏闪一下、网卡会断网几秒）。", "重新安装")) return;
            await Run("重新安装驱动", o => DeviceRepairService.ReinstallAsync(p, o));
        }

        async Task ConfirmRollback()
        {
            if (older == null) return;
            if (!await Shell.Dialogs.ConfirmAsync("回滚驱动",
                    $"将把「{p.Name}」的驱动从当前的 {p.CurrentInf} 换回驱动库里的旧版本 {older.VersionText}。\n\n会先把当前驱动导出备份，之后可在「操作历史」里撤销（重新装回）。设备会短暂不可用。", "回滚")) return;
            await Run("回滚驱动", _ => DeviceRepairService.RollbackAsync(p.Name, p.DeviceId, p.CurrentInf, older));
        }
    }

    private static void OpenDeviceProperties(string id)
    {
        try { ProcessRunner.ShellOpen(Path.Combine(ProcessRunner.System32, "rundll32.exe"), $"devmgr.dll,DeviceProperties_RunDLL /DeviceID \"{id}\""); }
        catch { ProcessRunner.ShellOpen("devmgmt.msc"); }
    }

    /// <summary>修复结果落到界面：成功 → 淡出移除、计数减一；需重启 → 改成「已修复，重启后生效」；失败 → 保留并标红原因，按钮变「重试」。</summary>
    private void OnFixed(ProblemDevice p, Border card, TextBlock status, DeviceFixResult r)
    {
        if (r.Ok && r.CodeAfter != null && r.CodeAfter != 0 && r.CodeAfter != 14 && !r.RebootRequired)
            r = r with { Ok = false };
        if (r.Ok)
        {
            if (r.RebootRequired || r.CodeAfter == 14)
            {
                RebootPending.Add(p.DeviceId);
                var idx = _problemList.Children.IndexOf(card);
                if (idx >= 0) { _problemList.Children[idx] = ProblemCard(p); }
                Shell.ToastWithEffect("设备修复", $"「{p.Name}」已修复，重启电脑后生效。", Tweaks.ApplyEffect.Reboot);
            }
            else
            {
                _problems.Remove(p);
                RemoveAnimated(card, ShowProblemEmptyIfNeeded);
                // 可撤销的操作（启用设备、从 Windows 更新装驱动、回滚）在 Toast 上直接给「撤销」
                var last = Tweaks.HistoryService.Entries.FirstOrDefault();
                if (last != null && last.Kind != "oneway" && (DateTime.Now - last.Time).TotalSeconds < 120)
                    Shell.Toast.Success("设备修复", $"「{p.Name}」{r.Message}。", "撤销", async () =>
                    {
                        await Tweaks.HistoryService.UndoAsync(last);
                        Shell.Toast.Info("设备修复", "已撤销，正在重新扫描…");
                        await LoadAsync(quiet: true);
                    });
                else Shell.Toast.Success("设备修复", $"「{p.Name}」{r.Message}。");
            }
            UpdateCounts();
            _ = RescanLaterAsync();
            return;
        }
        // v1.11.0：失败说明精简为一句原因 + 针对这类设备的具体建议（详细过程在折叠的日志里，不再重复两遍）；
        // 提供「忽略此设备」，按钮变「重试」
        status.Visibility = Visibility.Visible;
        status.Foreground = new SolidColorBrush(Palette.Danger);
        var reason = r.Message;
        var cut = reason.IndexOf("。", StringComparison.Ordinal);
        if (cut > 0 && cut < reason.Length - 1) reason = reason[..cut];
        status.Text = "未能修复：" + reason + "。";
        if (!p.IsSoft && card.Child is Grid g0 && g0.Children.OfType<StackPanel>().FirstOrDefault() is { } mid0 && mid0.Children.OfType<TextBlock>().Count() >= 3)
        {
            var adv = DeviceAdvice.For(p);
            var advice = mid0.Children.OfType<TextBlock>().ElementAt(mid0.Children.OfType<TextBlock>().Count() - 2);
            advice.Text = "建议：" + adv.Text;
        }
        if (card.Child is Grid g && g.Children.OfType<StackPanel>().LastOrDefault() is { } actions)
        {
            if (actions.Children.Count > 0 && actions.Children[0] is Wpf.Ui.Controls.Button primary && primary.Content is string txt && !txt.StartsWith("重试"))
                primary.Content = "重试" + txt;
            if (!p.IsSoft && !actions.Children.OfType<Wpf.Ui.Controls.Button>().Any(b => b.Tag as string == "ignore"))
            {
                var adv = DeviceAdvice.For(p);
                if (adv.Url != null)
                {
                    var site = Btn("厂商驱动页", Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen(adv.Url); return Task.CompletedTask; }, BtnKind.Subtle);
                    site.Margin = new Thickness(8, 0, 0, 0);
                    actions.Children.Insert(1, site);
                }
                var ign = Btn("忽略此设备", Glyphs.Hide, () => { Ignore(p, card); return Task.CompletedTask; }, BtnKind.Subtle);
                ign.Tag = "ignore";
                ign.Margin = new Thickness(8, 0, 8, 0);
                ign.ToolTip = "不再计入问题数和导航角标；可在本页底部或「设置」里恢复";
                actions.Children.Insert(1, ign);
            }
        }
        Shell.Toast.Show("设备修复", $"「{p.Name}」未能修复，原因和建议写在设备卡片上。", Wpf.Ui.Controls.InfoBarSeverity.Warning, durationMs: 4000);
    }

    /// <summary>已忽略的设备：一行说明 + 「恢复」，恢复后重新计入。</summary>
    private void RenderIgnored()
    {
        _ignoredHost.Children.Clear();
        var ignored = _problems.Where(IsIgnored).ToList();
        if (ignored.Count == 0) return;
        var line = Row(Caption($"已忽略 {ignored.Count} 个设备（不计入问题数与角标）：{string.Join("、", ignored.Select(p => p.Name))}"),
            Btn("全部恢复", Glyphs.Undo, () => { foreach (var p in ignored) Unignore(p); return Task.CompletedTask; }, BtnKind.Subtle));
        ((FrameworkElement)line.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)line.Children[1]).Margin = new Thickness(8, 0, 0, 0);
        _ignoredHost.Children.Add(line);
    }

    private void Ignore(ProblemDevice p, Border card)
    {
        if (!IsIgnored(p)) AppSettings.Current.IgnoredDevices.Add(p.DeviceId);
        AppSettings.Current.Save();
        RemoveAnimated(card, ShowProblemEmptyIfNeeded);
        UpdateCounts();
        Shell.Toast.Success("已忽略", $"「{p.Name}」不再计入问题数。", "撤销", () => { Unignore(p); return Task.CompletedTask; });
    }

    private void Unignore(ProblemDevice p)
    {
        AppSettings.Current.IgnoredDevices.RemoveAll(x => string.Equals(x, p.DeviceId, StringComparison.OrdinalIgnoreCase));
        AppSettings.Current.Save();
        RenderProblems();
    }

    private bool _rescanQueued;

    /// <summary>修复后在后台重新扫描一次（不闪骨架屏），确认真实状态并同步计数。</summary>
    private async Task RescanLaterAsync()
    {
        if (_rescanQueued) return;
        _rescanQueued = true;
        await Task.Delay(1500);
        _rescanQueued = false;
        if (_console.IsRunning) return;
        await LoadAsync(quiet: true);
    }

    /// <summary>
    /// 自动修复（代码 28/1/10/18/31/39/43 等）：
    /// ① 在 Windows 更新驱动通道里按硬件 ID 找这台设备的驱动并安装；② 找不到或安装失败 → 重新安装驱动（移除设备 + 重新扫描）；
    /// ③ 仍有问题 → 返回失败并给出硬件 ID 查找建议。
    /// </summary>
    private async Task<DeviceFixResult> AutoFixAsync(ProblemDevice p, Action<string> output)
    {
        if (!_searchedThisSession)
        {
            output("第 1 步：在 Windows 更新驱动通道里查找这台设备的驱动（首次搜索可能需要几分钟）…");
            try
            {
                _updates = await DriverUpdateService.SearchAsync(output, CancellationToken.None);
                _searchedThisSession = true;
                Shell.RunOnUi(() => RenderUpdates(fromCache: false));
            }
            catch (Exception e) { output("搜索 Windows 更新失败：" + e.Message + "，改为重新安装驱动。"); }
        }
        var matches = DriverUpdateService.MatchFor(p, _updates.Where(u => u.Status != "已安装"));
        if (matches.Count > 0)
        {
            output($"找到 {matches.Count} 个适用于这台设备的驱动：{string.Join("、", matches.Select(m => m.Title))}，开始安装…");
            try
            {
                var r = await DriverUpdateService.InstallAsync(matches, output, null, CancellationToken.None);
                if (r.Ok > 0)
                {
                    var code = await DeviceRepairService.QueryCodeAsync(p.DeviceId);
                    if (code == 0) return new(true, r.RebootRequired, "已从 Windows 更新安装驱动，设备工作正常", 0);
                    if (r.RebootRequired || code == 14) return new(true, true, "已从 Windows 更新安装驱动，需重启生效", code);
                    output("驱动已安装，但设备仍有问题，继续尝试重新安装驱动…");
                }
                else output("从 Windows 更新安装失败：" + string.Join("；", r.Messages) + "，继续尝试重新安装驱动…");
            }
            catch (Exception e) { output("从 Windows 更新安装失败：" + e.Message + "，继续尝试重新安装驱动…"); }
        }
        else output("Windows 更新没有提供这台设备的驱动，第 2 步：重新安装驱动（移除设备后重新识别）…");
        var re = await DeviceRepairService.ReinstallAsync(p, output);
        if (re.Ok && (re.CodeAfter == 0 || re.RebootRequired)) return re;
        return new(false, re.RebootRequired, (re.Ok ? re.Message : "重新安装驱动失败：" + re.Message) + "。Windows 更新和本机驱动库里都没有合适的驱动，需要到硬件厂商官网下载", re.CodeAfter);
    }

    /// <summary>一键修复全部：按顺序处理每个问题设备（启用 / 自动修复），逐项显示进度与结果。残留设备需要单独确认，不在这里清理。</summary>
    private async Task FixAllAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var list = _problems.Where(p => p.Code != 45 && !RebootPending.Contains(p.DeviceId)).ToList();
        if (list.Count == 0)
        {
            Shell.Toast.Info("一键修复", _problems.Any(p => p.Code == 45) ? "只剩未连接的残留设备，需要逐个确认后清理。" : "没有需要修复的设备。");
            return;
        }
        var enable = list.Count(p => p.Code == 22);
        if (!await Shell.Dialogs.ConfirmAsync("一键修复全部",
                $"将依次处理 {list.Count} 个设备：" + (enable > 0 ? $"启用 {enable} 个被禁用的设备，" : "") + $"自动修复 {list.Count - enable} 个驱动有问题的设备。\n\n" +
                "自动修复会先从 Windows 更新安装驱动，找不到再重新安装驱动，过程中设备可能短暂不可用（屏幕闪烁、网络断开几秒）。未连接的残留设备不会被清理。", "开始修复"))
            return;
        int ok = 0, fail = 0, reboot = 0;
        var i = 0;
        foreach (var p in list)
        {
            i++;
            var card = _problemList.Children.OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, p));
            _console.Begin($"一键修复（{i}/{list.Count}）：{p.Name}", canCancel: false);
            DeviceFixResult r;
            try { r = p.Code == 22 ? await DeviceRepairService.EnableAsync(p) : await AutoFixAsync(p, _console.Append); }
            catch (Exception e) { r = new DeviceFixResult(false, false, e.Message); }
            _console.End(r.Ok, $"{p.Name}：{r.Message}");
            if (r.Ok && (r.RebootRequired || r.CodeAfter == 14)) reboot++;
            else if (r.Ok && (r.CodeAfter is null or 0)) ok++;
            else fail++;
            if (card != null && card.Child is Grid g && g.Children.OfType<StackPanel>().ElementAtOrDefault(0) is { } mid && mid.Children.OfType<TextBlock>().LastOrDefault() is { } status)
                OnFixed(p, card, status, r);
        }
        var msg = $"处理完成：修好 {ok} 个" + (reboot > 0 ? $"，{reboot} 个重启后生效" : "") + (fail > 0 ? $"，{fail} 个未能修复（原因见各项）" : "") + "。";
        if (fail == 0) Shell.Toast.Success("一键修复", msg); else Shell.Toast.Warning("一键修复", msg);
        await LoadAsync(quiet: true);
    }

    private void RenderDrivers()
    {
        var q = _drivers.AsEnumerable();
        if (_onlyProblem) q = q.Where(d => d.HasProblem);
        if (_filter.Length > 0)
            q = q.Where(d => d.Device.Contains(_filter, StringComparison.OrdinalIgnoreCase) || d.Vendor.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                             d.Version.Contains(_filter, StringComparison.OrdinalIgnoreCase) || d.Inf.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                             d.ClassText.Contains(_filter, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        if (list.Count == 0)
        {
            _driverHost.Content = new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的驱动", Description = _drivers.Count == 0 ? "未读取到驱动信息。" : "换个关键词试试。" };
            return;
        }
        var panel = new StackPanel();
        string? lastClass = null;
        foreach (var d in list.Take(_showLimit))
        {
            if (d.ClassText != lastClass && !d.HasProblem)
            {
                lastClass = d.ClassText;
                var h = Caption(d.ClassText);
                h.Margin = new Thickness(4, 12, 0, 6);
                h.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(h);
            }
            panel.Children.Add(DriverRow(d));
        }
        if (list.Count > _showLimit)
            panel.Children.Add(Btn($"显示更多（还有 {list.Count - _showLimit} 个）", Glyphs.More, () => { _showLimit += 200; RenderDrivers(); }));
        _driverHost.Content = panel;
    }

    private static Border DriverRow(InstalledDriver d)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(SymbolTile(ClassSymbol(d.DeviceClass), d.HasProblem ? Palette.Hardware : Palette.Driver, 34));
        var title = Row(Text(d.Device, Fs.Body, true, wrap: false));
        if (d.HasProblem) title.Children.Add(MakePill("有问题", PillTone.Critical));
        if (d.IsSigned == false) title.Children.Add(MakePill("未签名", PillTone.Caution));
        var mid = Stack(title, Caption(d.SubText), Caption(d.HasProblem ? d.ProblemText : $"{d.SignerText}{(d.Inf.Length > 0 ? " · " + d.Inf : "")}"));
        mid.Margin = new Thickness(16, 0, 12, 0);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        return HoverLift(Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12)));
    }

    private static SymbolRegular ClassSymbol(string cls) => cls.Trim().ToUpperInvariant() switch
    {
        "DISPLAY" => SymbolRegular.Desktop24,
        "MONITOR" => SymbolRegular.DesktopMac24,
        "NET" or "NETSERVICE" or "NETTRANS" or "NETCLIENT" => SymbolRegular.Wifi124,
        "MEDIA" or "AUDIOENDPOINT" => SymbolRegular.Speaker224,
        "USB" or "USBDEVICE" => SymbolRegular.UsbPlug24,
        "HDC" or "SCSIADAPTER" or "DISKDRIVE" or "VOLUME" or "VOLUMESNAPSHOT" => SymbolRegular.HardDrive20,
        "KEYBOARD" => SymbolRegular.Keyboard24,
        "MOUSE" => SymbolRegular.CursorClick24,
        "BLUETOOTH" => SymbolRegular.Bluetooth24,
        "CAMERA" or "IMAGE" => SymbolRegular.Camera24,
        "PRINTER" or "PRINTQUEUE" => SymbolRegular.Print24,
        "BATTERY" => SymbolRegular.Battery524,
        "PROCESSOR" => SymbolRegular.DeveloperBoard24,
        "SECURITYDEVICES" or "BIOMETRIC" => SymbolRegular.ShieldKeyhole24,
        "FIRMWARE" => SymbolRegular.DeveloperBoard24,
        _ => SymbolRegular.PlugConnected24,
    };

    private async Task SearchAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var ct = _console.Begin("检查驱动更新");
        _updateHost.Content = Skeleton.CardList(2);
        try
        {
            _updates = await DriverUpdateService.SearchAsync(_console.Append, ct);
            _searchedThisSession = true;
            _stUpdates.Text = _updates.Count.ToString();
            _stUpdatesSub.Text = _updates.Count == 0 ? "已是最新" : $"共 {SystemInfoService.FormatBytes(_updates.Sum(u => u.Size))}";
            _stChecked.Text = DateTime.Now.ToString("MM-dd HH:mm");
            Shell.RaiseBadgesChanged();
            RenderUpdates(fromCache: false);
            UpdateCounts();
            _console.End(true, _updates.Count == 0 ? "Windows 更新没有为本机提供新的驱动。" : $"找到 {_updates.Count} 个驱动更新。");
        }
        catch (Exception e)
        {
            _updateHost.Content = null;
            _console.End(false, e.Message);
        }
    }

    private readonly StackPanel _updateList = new();

    private void RenderUpdates(bool fromCache)
    {
        _updateList.Children.Clear();
        if (_updates.Count == 0)
        {
            _updateHost.Content = ResultLine(SymbolRegular.CheckmarkCircle24, Palette.Health, "驱动都是最新的", "以 Windows 更新提供的版本为准");
            return;
        }
        var panel = _updateList;
        if (fromCache)
        {
            var note = Caption($"上次检查（{AppSettings.Current.DriverLastChecked:MM-dd HH:mm}）找到的驱动更新。安装前会重新向 Windows 更新确认；也可以点「检查驱动更新」刷新。");
            note.Margin = new Thickness(4, 0, 0, 8);
            panel.Children.Add(note);
        }
        foreach (var u in _updates)
        {
            var cb = new CheckBox { IsChecked = u.IsChecked, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            cb.Click += (_, _) => u.IsChecked = cb.IsChecked == true;
            var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = Fs.Caption };
            status.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            u.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(DriverUpdate.Status)) return;
                status.Text = u.Status;
                if (u.Status == "失败") status.Foreground = new SolidColorBrush(Palette.Danger);
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(cb);
            var tile = SymbolTile(ClassSymbol(u.DriverClass), Palette.Driver, 34);
            tile.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(tile, 1);
            g.Children.Add(tile);
            var title = Row(Text(u.Title, Fs.Body, true));
            if (u.RebootRequired) title.Children.Add(MakePill("需重启", PillTone.Caution));
            var mid = Stack(title, Caption(u.SubText));
            if (u.Description.Length > 0 && u.Description != u.Title) mid.Children.Add(Caption(u.Description));
            mid.Margin = new Thickness(16, 0, 12, 0);
            Grid.SetColumn(mid, 2);
            g.Children.Add(mid);
            Grid.SetColumn(status, 3);
            g.Children.Add(status);
            var ucard = Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12));
            ucard.Tag = u;
            panel.Children.Add(ucard);
        }
        _updateHost.Content = panel;
        FadeIn(panel);
    }

    private async Task InstallAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var sel = _updates.Where(u => u.IsChecked && u.Status != "已安装").ToList();
        if (sel.Count == 0) { Shell.Toast.Info("驱动更新", _updates.Count == 0 ? "请先点击「检查驱动更新」。" : "请先勾选要安装的驱动。"); return; }
        var size = sel.Sum(u => u.Size);
        if (!await Shell.Dialogs.ConfirmAsync("安装驱动更新",
                $"将通过 Windows 更新下载并安装 {sel.Count} 个驱动（约 {SystemInfoService.FormatBytes(size)}）。\n安装过程中屏幕可能闪烁、网络可能短暂中断，请不要关机。", "开始安装"))
            return;
        var ct = _console.Begin($"安装 {sel.Count} 个驱动更新");
        try
        {
            if (_restorePoint.IsChecked == true)
            {
                _console.Append("正在创建系统还原点…");
                try { _console.Append(await SystemActions.CreateRestorePointAsync("一维PC工具箱：安装驱动更新前")); }
                catch (Exception e) { _console.Append("创建还原点失败（将继续安装）：" + e.Message); }
            }
            var r = await DriverUpdateService.InstallAsync(sel, _console.Append, null, ct);
            _console.End(r.Failed == 0, $"安装完成：成功 {r.Ok} 个，失败 {r.Failed} 个。{(r.RebootRequired ? "需要重启电脑才能生效。" : "")}");
            if (r.RebootRequired)
                Shell.ToastWithEffect("驱动更新", $"已安装 {r.Ok} 个驱动。", Tweaks.ApplyEffect.Reboot);
            else if (r.Ok > 0)
                Shell.Toast.Success("驱动更新", $"已安装 {r.Ok} 个驱动。");
            // v1.10.0：装好的驱动从列表里淡出移除，计数与角标同步减少；失败的保留并显示原因
            foreach (var u in sel.Where(u => u.Status == "已安装"))
            {
                _updates.Remove(u);
                if (_updateList.Children.OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, u)) is { } c)
                    RemoveAnimated(c, () => { if (_updates.Count == 0) RenderUpdates(false); });
            }
            _stUpdates.Text = _updates.Count.ToString();
            UpdateCounts();
            if (r.Ok > 0) _ = RescanLaterAsync();
        }
        catch (Exception e)
        {
            _console.End(false, e.Message);
        }
    }
}
