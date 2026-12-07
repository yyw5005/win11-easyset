using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>软件更新：检测已安装软件的版本，列出 winget 提供的可用更新，单个 / 一键全部更新，忽略列表。</summary>
public sealed class SoftwareUpdatePage : ToolPage
{
    private readonly OperationConsole _console = new();
    private TextBlock _stUpdates = null!, _stIgnored = null!, _stInstalled = null!, _stChecked = null!;
    private TextBlock _stUpdatesSub = null!, _stIgnoredSub = null!, _stInstalledSub = null!, _stCheckedSub = null!;
    private readonly ContentControl _updateHost = Host();
    private readonly ContentControl _installedHost = Host();
    private List<SoftwareUpdateItem> _updates = new();
    /// <summary>v1.11.0：每个可更新软件对应的行，更新成功后淡出移除（修好即移除）。</summary>
    private readonly Dictionary<SoftwareUpdateItem, Border> _rowOf = new();
    private List<InstalledProgram> _installed = new();
    private string _filter = "";
    private int _limit = 120;
    private bool _checked, _shown;

    public SoftwareUpdatePage() : base("软件更新", Glyphs.Sync,
        "检测电脑上已安装软件的版本，并通过 Windows 包管理器（winget）获取官方新版本，支持单个更新和一键全部更新")
    {
        Header.Accent = Palette.Gradient(Palette.Software);
        WingetService.AvailabilityChanged += () => { if (_shown) _ = OnWingetAvailabilityChangedAsync(); };
        Add(Cols(4,
            Stat("可更新", out _stUpdates, out _stUpdatesSub, Glyphs.Download),
            Stat("已忽略", out _stIgnored, out _stIgnoredSub, Glyphs.Hide),
            Stat("已安装软件", out _stInstalled, out _stInstalledSub, Glyphs.AllApps),
            Stat("上次检查", out _stChecked, out _stCheckedSub, Glyphs.Clock)));
        var s = AppSettings.Current;
        _stUpdates.Text = s.SoftwareUpdateCount >= 0 ? s.SoftwareUpdateCount.ToString() : "未检查";
        _stUpdatesSub.Text = "不含已忽略的软件";
        _stIgnored.Text = s.IgnoredSoftwareUpdates.Count.ToString();
        _stIgnoredSub.Text = "忽略的软件不会提醒、不会被一键更新";
        SetChecked();

        var startup = new Wpf.Ui.Controls.ToggleSwitch { IsChecked = s.CheckSoftwareUpdatesOnStartup };
        startup.Click += (_, _) =>
        {
            AppSettings.Current.CheckSoftwareUpdatesOnStartup = startup.IsChecked == true;
            AppSettings.Current.Save();
        };
        Add(Card(Wrap(
            Btn("检查更新", Glyphs.Search, () => CheckAsync(), primary: true),
            Btn("一键全部更新", Glyphs.Download, UpgradeAllAsync),
            Btn("清空忽略列表", Glyphs.Undo, ClearIgnoredAsync),
            Btn("检查商店应用更新", Glyphs.Shop, async () => Shell.Toast.Info("微软商店", await SoftwareUpdateService_Store()))), padding: new Thickness(16, 12, 16, 12)));
        Add(Caption("来源：winget（含 winget 官方源与微软商店源）；本机装了 Scoop / Chocolatey 时一并检查（只查，给出更新命令）；装机必备里的开源软件对比官方 GitHub 发布版本（只给官方下载页）。版本号只比较共有位数，3.9.12.17 与 3.9.12 视为同一版本。"));
        Add(SettingRow(Glyphs.Ringer, "启动时自动检查", "每次启动本程序后在后台检查一次，有更新时在导航栏显示数量，并在托盘弹出提示", startup));
        Add(_console);
        Add(Section("可用更新"));
        Add(_wingetHint);
        Add(_updateHost);
        _updateHost.Content = new EmptyState { Glyph = Glyphs.Sync, Title = "还没有检查", Description = "点击「检查更新」，大约需要 10 秒到 1 分钟。" };

        Add(Section("已安装的软件"));
        Add(Caption("读取自注册表的卸载信息（与「软件卸载」页面相同）。带「可更新」标记的软件在上方列表中可以直接更新。"));
        Add(Search("搜索软件名称或发布者", t => { _filter = t.Trim(); _limit = 120; RenderInstalled(); }));
        Add(_installedHost);
    }

    protected override async Task OnFirstShownAsync()
    {
        _shown = true;
        _installedHost.Content = Skeleton.CardList(5);
        try
        {
            _installed = (await UninstallService.LoadWin32Async()).OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
            _stInstalled.Text = _installed.Count.ToString();
            _stInstalledSub.Text = "传统桌面软件（不含应用商店应用）";
            RenderInstalled();
        }
        catch (Exception e)
        {
            _stInstalled.Text = "无法读取";
            _installedHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "无法读取已安装软件", Description = e.Message };
        }
        // v1.11.0：没有 winget 也能检查（官网、官方 GitHub、Scoop、Chocolatey），只在上方提示可以安装 winget
        var st = await WingetLocator.EnsureAsync();
        if (!st.Ready) ShowNoWinget();
        if (AppSettings.Current.SoftwareUpdateCount != 0) await CheckAsync(true);
    }

    private readonly ContentControl _wingetHint = Host();

    /// <summary>v1.11.0：没有 winget 只是一条可关闭的提示（「不再提示」），不挡住检查结果。</summary>
    private void ShowNoWinget()
    {
        var st = WingetLocator.Current;
        if (st.Ready || AppSettings.Current.WingetHintDismissed) { _wingetHint.Content = null; return; }
        var broken = st.State is WingetState.NotRegistered or WingetState.Broken;
        var bar = Info(broken ? st.Title : "可安装 winget 获得更多软件",
            broken ? st.Detail : "没有 winget 时仍会检查软件官网、官方 GitHub、Scoop、Chocolatey 的新版本；装上 winget 可以检查本机全部软件。", InfoBarSeverity.Informational);
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (broken) row.Children.Add(Btn("修复注册", Glyphs.Repair, async () => { await WingetLocator.RepairRegistrationAsync(_console.Append); }, BtnKind.Primary));
        else if (WingetInstaller.IsSupported) row.Children.Add(Btn("安装官方 winget", Glyphs.Download, async () => { await Views.WingetInstallUi.RunAsync(_console); }, BtnKind.Primary));
        row.Children.Add(Btn("重新检测", Glyphs.Sync, async () => { await WingetInstaller.RedetectAsync(null); ShowNoWinget(); }, BtnKind.Subtle));
        row.Children.Add(Btn("不再提示", Glyphs.Hide, () => { AppSettings.Current.WingetHintDismissed = true; AppSettings.Current.Save(); _wingetHint.Content = null; return Task.CompletedTask; }, BtnKind.Subtle));
        foreach (FrameworkElement b in row.Children) b.Margin = new Thickness(0, 0, 8, 4);
        _wingetHint.Content = Stack(bar, row);
    }

    private async Task OnWingetAvailabilityChangedAsync()
    {
        ShowNoWinget();
        if (WingetLocator.Current.Ready && _shown) await CheckAsync(true);
    }

    private async Task CheckAsync(bool quiet = false)
    {
        if (_console.IsRunning) { if (!quiet) Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var ct = _console.Begin("检查软件更新", reveal: !quiet);
        _updateHost.Content = Skeleton.CardList(3);
        try
        {
            _updates = await SoftwareUpdateService.CheckAsync(_console.Append, ct);
            _checked = true;
            FixTruncatedNames();
            RenderUpdates();
            RenderInstalled();
            UpdateStats();
            _console.End(true, $"检查完成：{_updates.Count(u => !u.IsIgnored)} 个软件可以更新。");
        }
        catch (Exception e)
        {
            _updateHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "检查失败", Description = e.Message };
            _console.End(false, e.Message);
        }
    }

    /// <summary>把 winget 的结果与本机卸载信息对应起来（用于补全名称和读取真实图标）。</summary>
    private InstalledProgram? MatchInstalled(SoftwareUpdateItem u)
    {
        // winget 对没有清单的软件给出 ARP\Machine\X64\{注册表键名} 形式的 ID，可以直接对上注册表项
        if (u.Id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase))
        {
            var keyName = u.Id[(u.Id.LastIndexOf('\\') + 1)..];
            var byKey = _installed.FirstOrDefault(p => p.RegistryKey.EndsWith("\\" + keyName, StringComparison.OrdinalIgnoreCase));
            if (byKey != null) return byKey;
        }
        var name = u.Name.TrimEnd('…').Trim();
        if (name.Length == 0) return null;
        return _installed.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
               ?? _installed.FirstOrDefault(p => p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
               ?? (name.Length >= 4 ? _installed.FirstOrDefault(p => name.StartsWith(p.Name, StringComparison.OrdinalIgnoreCase) && p.Name.Length >= 4) : null);
    }

    /// <summary>winget 在窄表格中会截断软件名（以「…」结尾），用注册表中的完整名称补全显示。</summary>
    private void FixTruncatedNames()
    {
        for (var i = 0; i < _updates.Count; i++)
        {
            var u = _updates[i];
            var match = MatchInstalled(u);
            if (match == null) continue;
            u.Publisher = match.Publisher;
            u.IconSrc = match.IconSrc;
            if (!u.Name.EndsWith('…')) continue;
            _updates[i] = new SoftwareUpdateItem
            {
                Name = match.Name, Id = u.Id, InstalledVersion = u.InstalledVersion, AvailableVersion = u.AvailableVersion, Source = u.Source,
                Publisher = match.Publisher, IsIgnored = u.IsIgnored, IsChecked = u.IsChecked, IconSrc = match.IconSrc,
            };
        }
    }

    /// <summary>「上次检查」：今天只显示时刻，其它日期只显示月日（卡片窄，「12-07 08:33」会被截断），完整时间放在小字里。</summary>
    private void SetChecked()
    {
        var t = AppSettings.Current.SoftwareLastChecked;
        _stChecked.Text = t is not { } v ? "从未" : v.Date == DateTime.Today ? v.ToString("HH:mm") : v.ToString("M月d日");
        _stCheckedSub.Text = t is { } v2 ? $"{v2:yyyy-MM-dd HH:mm} · 多个来源" : "winget、软件官网、官方 GitHub 等";
    }

    private void UpdateStats()
    {
        var n = _updates.Count(u => !u.IsIgnored);
        _stUpdates.Text = n.ToString();
        _stIgnored.Text = AppSettings.Current.IgnoredSoftwareUpdates.Count.ToString();
        SetChecked();
        Shell.RaiseBadgesChanged();
    }

    private void RenderUpdates()
    {
        if (_updates.Count == 0)
        {
            _updateHost.Content = ResultLine(SymbolRegular.CheckmarkCircle24, Palette.Health, "软件都是最新版本", "只统计能通过 winget 管理的软件");
            return;
        }
        var panel = new StackPanel();
        _rowOf.Clear();
        var shownIgnoredHeader = false;
        foreach (var u in _updates.OrderBy(x => x.IsIgnored).ThenBy(x => x.Name, StringComparer.CurrentCulture))
        {
            if (u.IsIgnored && !shownIgnoredHeader)
            {
                shownIgnoredHeader = true;
                var h = Caption("已忽略");
                h.FontWeight = FontWeights.SemiBold;
                h.Margin = new Thickness(4, 12, 0, 6);
                panel.Children.Add(h);
            }
            var row = UpdateRow(u);
            _rowOf[u] = row;
            panel.Children.Add(row);
        }
        var unknownIds = _updates.Count(u => !u.CanUpgrade);
        if (unknownIds > 0)
            panel.Children.Add(Caption($"有 {unknownIds} 个软件不能在这里直接更新（Scoop / Chocolatey / 官方发布页来源，或 winget ID 被截断），请用右侧的命令或官方下载页更新。"));
        _updateHost.Content = panel;
        FadeIn(panel);
    }

    private static Task<string> SoftwareUpdateService_Store() => ExtraUpdateSources.StoreScanAsync(CancellationToken.None);

    private Border UpdateRow(SoftwareUpdateItem u)
    {
        var g = new Grid { Opacity = u.IsIgnored ? 0.6 : 1 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var cb = new CheckBox { IsChecked = u.IsChecked, IsEnabled = !u.IsIgnored && u.CanUpgrade, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
        cb.Click += (_, _) => u.IsChecked = cb.IsChecked == true;
        g.Children.Add(cb);
        var tile = new AppIcon { Source = u.IconSrc, Text = u.Name, Size = 34 };
        tile.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(tile, 1);
        g.Children.Add(tile);
        var title = Row(Text(u.Name, Fs.Body, true, wrap: false));
        title.Children.Add(MakePill("来源：" + u.SourceText, u.Source == "msstore" ? PillTone.Info : PillTone.Neutral));
        var status = Caption(u.Status);
        void Tint() => status.SetResourceReference(TextBlock.ForegroundProperty,
            u.Status.StartsWith("更新失败") || u.Status.StartsWith(LockedSettings.ShortText) ? "SystemFillColorCriticalBrush" : "AccentTextFillColorPrimaryBrush");
        Tint();
        status.Visibility = u.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        u.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SoftwareUpdateItem.Status)) return;
            status.Text = u.Status;
            status.Visibility = u.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Tint();
        };
        var mid = Stack(title, Caption($"{u.VersionText}{(u.Id.Length > 0 ? "  ·  " + u.Id : "")}{(u.Publisher.Length > 0 ? "  ·  " + u.Publisher : "")}"), status);
        mid.Margin = new Thickness(16, 0, 12, 0);
        Grid.SetColumn(mid, 2);
        g.Children.Add(mid);
        var actions = Row();
        actions.VerticalAlignment = VerticalAlignment.Center;
        if (!u.IsIgnored && u.CanUpgrade) actions.Children.Add(Btn("更新", Glyphs.Download, () => UpgradeOneAsync(u), primary: true));
        if (u.Command.Length > 0)
            actions.Children.Add(Btn("复制更新命令", Glyphs.Copy, () =>
            {
                try { System.Windows.Clipboard.SetText(u.Command); Shell.Toast.Success("已复制", u.Command + "\n在终端（PowerShell）里粘贴运行即可。"); } catch { }
                return Task.CompletedTask;
            }));
        if (u.Url.Length > 0)
            actions.Children.Add(Btn("官方下载页", Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen(u.Url); return Task.CompletedTask; }));
        if (u.CanUpgrade)
            actions.Children.Add(Btn(u.IsIgnored ? "取消忽略" : "忽略", u.IsIgnored ? Glyphs.View : Glyphs.Hide, () =>
            {
                SoftwareUpdateService.SetIgnored(u, !u.IsIgnored);
                RenderUpdates();
                UpdateStats();
                return Task.CompletedTask;
            }));
        Grid.SetColumn(actions, 3);
        g.Children.Add(actions);
        return HoverLift(Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12)));
    }

    private async Task UpgradeOneAsync(SoftwareUpdateItem u)
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var ct = _console.Begin($"更新 {u.Name}");
        try
        {
            u.Status = "正在更新…";
            await SoftwareUpdateService.UpgradeAsync(u, _console.Append, ct);
            u.Status = "已更新到 " + u.AvailableVersion;
            _console.End(true, $"「{u.Name}」已更新到 {u.AvailableVersion}。");
            AfterUpgrade(new[] { u });
        }
        catch (Exception e)
        {
            u.Status = FailText(e);
            _console.End(false, e.Message);
        }
    }

    private async Task UpgradeAllAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        if (!_checked) { await CheckAsync(); if (!_checked) return; }
        var sel = _updates.Where(u => u.IsChecked && !u.IsIgnored && u.CanUpgrade && !u.Status.StartsWith("已更新")).ToList();
        if (sel.Count == 0) { Shell.Toast.Info("软件更新", "没有需要更新的软件（已勾选且未忽略）。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("一键全部更新",
                $"将依次静默更新 {sel.Count} 个软件：\n{string.Join("、", sel.Take(8).Select(x => x.Name))}{(sel.Count > 8 ? " 等" : "")}\n\n更新前请保存这些软件中正在编辑的内容，部分软件会被自动关闭。", "开始更新"))
            return;
        var ct = _console.Begin($"一键更新 {sel.Count} 个软件");
        var ok = new List<SoftwareUpdateItem>();
        var fails = new List<string>();
        var i = 0;
        foreach (var u in sel)
        {
            if (ct.IsCancellationRequested) break;
            i++;
            _console.Append($"—— 第 {i}/{sel.Count} 个：{u.Name}");
            u.Status = "正在更新…";
            try
            {
                await SoftwareUpdateService.UpgradeAsync(u, _console.Append, ct);
                u.Status = "已更新到 " + u.AvailableVersion;
                ok.Add(u);
            }
            catch (Exception e)
            {
                u.Status = FailText(e);
                fails.Add(e.Message);
                _console.Append(e.Message);
            }
        }
        _console.End(fails.Count == 0, $"完成：成功 {ok.Count} 个，失败 {fails.Count} 个。");
        AfterUpgrade(ok);
    }

    /// <summary>失败原因写在该行下面（红色），「更新」按钮保留即可重试；权限 / 组策略拒绝标注「系统已锁定」。</summary>
    private static string FailText(Exception e) =>
        LockedSettings.IsLockError(e) ? LockedSettings.ShortText + "（权限或组策略不允许更新这个软件）" : "更新失败：" + e.Message + "。可以再点「更新」重试。";

    private void AfterUpgrade(IEnumerable<SoftwareUpdateItem> done)
    {
        var set = done.ToHashSet();
        if (set.Count == 0) return;
        var remain = _updates.Count(u => !u.IsIgnored && !set.Contains(u) && !u.Status.StartsWith("已更新"));
        SoftwareUpdateService.SetCount(remain);
        _stUpdates.Text = remain.ToString();
        Shell.RaiseBadgesChanged();
        // 修好即移除：更新成功的软件淡出，全部更新完显示「都是最新版本」
        foreach (var u in set)
        {
            _updates.Remove(u);
            if (_rowOf.Remove(u, out var row)) RemoveAnimated(row, () => { if (_updates.Count == 0) RenderUpdates(); });
        }
        if (_updates.Count == 0 && _rowOf.Count == 0) RenderUpdates();
        RenderInstalled();
    }

    private async Task ClearIgnoredAsync()
    {
        if (AppSettings.Current.IgnoredSoftwareUpdates.Count == 0) { Shell.Toast.Info("忽略列表", "忽略列表是空的。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("清空忽略列表", $"将不再忽略这 {AppSettings.Current.IgnoredSoftwareUpdates.Count} 个软件的更新。", "清空")) return;
        SoftwareUpdateService.ClearIgnored();
        foreach (var u in _updates) { u.IsIgnored = false; u.IsChecked = u.CanUpgrade; }
        SoftwareUpdateService.SetCount(_updates.Count);
        RenderUpdates();
        UpdateStats();
    }

    private void RenderInstalled()
    {
        var q = _installed.AsEnumerable();
        if (_filter.Length > 0)
            q = q.Where(p => p.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase) || p.Publisher.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                             Pinyin.Initials(p.Name).Contains(_filter, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        if (list.Count == 0)
        {
            _installedHost.Content = new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的软件", Description = _installed.Count == 0 ? "没有读取到已安装的软件。" : "换个关键词试试。" };
            return;
        }
        var byName = _updates.Where(u => !u.IsIgnored).ToList();
        var panel = new StackPanel();
        foreach (var p in list.Take(_limit))
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new AppIcon { Source = p.IconSrc, Text = p.Name, Size = 30 });
            var title = Row(Text(p.Name, Fs.BodySmall, true, wrap: false));
            var up = byName.FirstOrDefault(u => u.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
            if (up != null) title.Children.Add(MakePill("可更新到 " + up.AvailableVersion, PillTone.Accent));
            var mid = Stack(title, Caption(p.SubText.Length > 0 ? p.SubText : "版本：无法读取", false));
            mid.Margin = new Thickness(12, 0, 12, 0);
            Grid.SetColumn(mid, 1);
            g.Children.Add(mid);
            var right = Caption(p.DateText == "—" ? "" : "安装于 " + p.DateText, false);
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            panel.Children.Add(Card(g, new Thickness(0, 0, 0, 4), new Thickness(12, 8, 12, 8)));
        }
        if (list.Count > _limit)
            panel.Children.Add(Btn($"显示更多（还有 {list.Count - _limit} 个）", Glyphs.More, () => { _limit += 200; RenderInstalled(); }));
        _installedHost.Content = panel;
    }
}
