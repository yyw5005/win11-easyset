using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>系统维护：组件存储、系统修复、驱动、已安装更新、更新缓存、休眠与虚拟内存。</summary>
public sealed class MaintenancePage : ToolPage
{
    private readonly OperationConsole _console = new();
    private TextBlock _csActual = null!, _csExplorer = null!, _csReclaim = null!, _csLast = null!;
    private TextBlock _csActualSub = null!, _csExplorerSub = null!, _csReclaimSub = null!, _csLastSub = null!;
    private readonly ContentControl _driverHost = Host();
    private readonly ContentControl _updateHost = Host();
    private readonly ObservableCollection<DriverPackage> _drivers = new();
    private TextBlock _hibDesc = null!, _pageDesc = null!, _wuDesc = null!;
    private Wpf.Ui.Controls.ToggleSwitch _hibToggle = null!;
    private bool _suppress;

    public MaintenancePage() : base("系统维护", Glyphs.Repair,
        "调用 Windows 自带的 DISM（部署映像服务）、SFC（系统文件检查）、pnputil（驱动工具）完成清理与修复，全程显示实时输出")
    {
        Add(Info("提示", "以下操作需要管理员权限。长时间操作进行中请不要关闭本程序；清理类操作不可撤销，会在操作历史中留下记录。"));
        Add(_console);

        // ── 组件存储 ──
        Add(Section("组件存储（WinSxS 文件夹）"));
        Add(Cols(4,
            Stat("实际占用", out _csActual, out _csActualSub, Glyphs.HardDrive),
            Stat("资源管理器显示大小", out _csExplorer, out _csExplorerSub, Glyphs.Folder),
            Stat("可回收的旧组件包", out _csReclaim, out _csReclaimSub, Glyphs.Package),
            Stat("上次清理时间", out _csLast, out _csLastSub, Glyphs.Clock)));
        _csActualSub.Text = "点击「分析」后显示实测数据";
        Add(Card(Wrap(
            Btn("分析组件存储", Glyphs.Search, AnalyzeAsync, primary: true),
            Btn("清理旧组件", Glyphs.Broom, () => CleanupAsync(false)),
            Btn("深度清理（ResetBase）", Glyphs.Warning, () => CleanupAsync(true), danger: true)),
            padding: new Thickness(16, 12, 16, 12)));
        Add(Caption("「深度清理」会让当前所有已安装的更新无法再卸载，只建议在系统稳定后使用。"));

        // ── 系统修复 ──
        Add(Section("系统修复"));
        Add(SettingRow(Glyphs.Shield, "SFC 系统文件检查", "扫描并修复受保护的系统文件（sfc /scannow），约 10~30 分钟", Btn("开始检查", Glyphs.Play, RunSfcAsync)));
        Add(SettingRow(Glyphs.Diagnostic, "DISM 检查系统映像", "只检查组件存储是否损坏（ScanHealth），不做修改", Btn("开始检查", Glyphs.Play, () => RunDismAsync(false))));
        Add(SettingRow(Glyphs.Health, "DISM 修复系统映像", "通过 Windows 更新下载正常文件修复损坏的组件（RestoreHealth），需要联网", Btn("开始修复", Glyphs.Repair, () => RunDismAsync(true))));

        // ── 驱动 ──
        Add(Section("驱动管理"));
        Add(Card(Wrap(
            Btn("读取驱动列表", Glyphs.Refresh, LoadDriversAsync, primary: true),
            Btn("备份全部驱动…", Glyphs.Save, BackupDriversAsync),
            Btn("从备份还原…", Glyphs.UpdateRestore, RestoreDriversAsync),
            Btn("创建还原点", Glyphs.History, Shell.CreateRestorePointAsync),
            Btn("删除勾选的旧驱动", Glyphs.Delete, DeleteDriversAsync, danger: true),
            Btn("驱动检测与更新", Glyphs.Go, () => Shell.Navigate(typeof(DriverPage)))),
            padding: new Thickness(16, 12, 16, 12)));
        Add(Caption("只列出第三方驱动包。同名驱动存在多个版本时，未在使用的旧版本会被标记并默认勾选；正在使用的驱动系统会拒绝删除。"));
        Add(_driverHost);

        // ── 更新 ──
        Add(Section("Windows 更新"));
        Add(SettingRow(Glyphs.Broom, "更新缓存", "Windows 更新下载后留下的安装包（SoftwareDistribution\\Download）", Row(
            Btn("计算大小", Glyphs.Search, ScanWuCacheAsync), Btn("清理", Glyphs.Delete, CleanWuCacheAsync)), out _wuDesc));
        Add(Card(Wrap(Btn("读取已安装的更新", Glyphs.Refresh, LoadUpdatesAsync)), padding: new Thickness(16, 12, 16, 12)));
        Add(_updateHost);

        // ── 休眠与虚拟内存 ──
        Add(Section("休眠与虚拟内存"));
        _hibToggle = new Wpf.Ui.Controls.ToggleSwitch();
        _hibToggle.Checked += async (_, _) => await ToggleHibernateAsync(true);
        _hibToggle.Unchecked += async (_, _) => await ToggleHibernateAsync(false);
        Add(SettingRow(Glyphs.PowerButton, "休眠", "读取中…", _hibToggle, out _hibDesc));
        Add(SettingRow(Glyphs.Ram, "虚拟内存（页面文件）", "读取中…", Row(
            Btn("恢复为系统自动管理", Glyphs.Undo, SetPageAutoAsync),
            Btn("高级设置", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen(Path.Combine(ProcessRunner.System32, "SystemPropertiesPerformance.exe")))), out _pageDesc));
        Add(Caption("不建议完全关闭虚拟内存：内存不足时程序可能直接崩溃。如需自定义大小请使用「高级设置」打开系统窗口。"));
    }

    protected override Task OnFirstShownAsync()
    {
        RefreshPower();
        return Task.CompletedTask;
    }

    protected override Task OnReshownAsync()
    {
        RefreshPower();
        return Task.CompletedTask;
    }

    private bool Busy()
    {
        if (!_console.IsRunning) return false;
        Shell.Toast.Warning("请稍候", "上一个操作还在进行中。");
        return true;
    }

    private async Task AnalyzeAsync()
    {
        if (Busy()) return;
        var ct = _console.Begin("分析组件存储");
        try
        {
            var (rep, summary) = await MaintenanceService.AnalyzeComponentStoreAsync(_console.Append, ct);
            _console.Append("—— " + summary);
            if (rep != null)
            {
                _csActual.Text = rep.ActualSize;
                _csActualSub.Text = $"共享 {rep.SharedWithWindows} · 备份 {rep.Backups} · 缓存 {rep.Cache}";
                _csExplorer.Text = rep.ExplorerSize;
                _csExplorerSub.Text = "包含与系统共享的硬链接，偏大";
                _csReclaim.Text = rep.Reclaimable?.ToString() ?? "无法读取";
                _csReclaimSub.Text = rep.CleanupRecommended == true ? "建议清理" : rep.CleanupRecommended == false ? "暂不需要清理" : "";
                _csLast.Text = rep.LastCleanup;
            }
            _console.End(rep != null, summary);
        }
        catch (Exception e)
        {
            _console.End(false, e.Message);
        }
    }

    private async Task CleanupAsync(bool resetBase)
    {
        if (Busy()) return;
        var ok = resetBase
            ? await Shell.Dialogs.ConfirmAsync("深度清理（ResetBase）", "清理后，当前所有已安装的 Windows 更新都将无法卸载。\n只建议在系统稳定运行一段时间后使用。确定继续吗？", "我已了解，继续", danger: true)
            : await Shell.Dialogs.ConfirmAsync("清理旧组件", "将删除已被新版本取代的系统组件，释放磁盘空间，不影响系统使用。可能需要几分钟到几十分钟。", "开始清理");
        if (!ok) return;
        var ct = _console.Begin(resetBase ? "组件存储深度清理" : "清理旧组件");
        try
        {
            var msg = await MaintenanceService.CleanupComponentStoreAsync(resetBase, _console.Append, ct);
            _console.End(!msg.Contains("失败"), msg);
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task RunSfcAsync()
    {
        if (Busy()) return;
        var ct = _console.Begin("SFC 系统文件检查");
        try
        {
            var s = await MaintenanceService.RunSfcAsync(_console.Append, ct);
            _console.Append("—— 结论：" + s);
            _console.End(!s.Contains("失败") && !s.Contains("无法修复"), s);
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task RunDismAsync(bool restore)
    {
        if (Busy()) return;
        var ct = _console.Begin(restore ? "DISM 修复系统映像" : "DISM 检查系统映像");
        try
        {
            var s = await MaintenanceService.RunDismHealthAsync(restore, _console.Append, ct);
            _console.Append("—— 结论：" + s);
            _console.End(!s.Contains("失败"), s);
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task LoadDriversAsync()
    {
        _driverHost.Content = Skeleton.CardList(4, 56);
        try
        {
            var list = await MaintenanceService.LoadDriversAsync();
            _drivers.Clear();
            foreach (var d in list) _drivers.Add(d);
            if (list.Count == 0)
            {
                _driverHost.Content = new EmptyState { Glyph = Glyphs.Devices, Title = "没有第三方驱动包", Description = "系统中只有 Windows 自带的驱动。" };
                return;
            }
            var panel = new StackPanel();
            panel.Children.Add(Caption($"共 {list.Count} 个驱动包，其中正在使用 {list.Count(d => d.InUse)} 个，旧版本 {list.Count(d => d.IsOld)} 个。"));
            foreach (var d in list)
            {
                var cb = new System.Windows.Controls.CheckBox { IsChecked = d.IsChecked, MinWidth = 0, IsEnabled = !d.InUse, VerticalAlignment = VerticalAlignment.Center };
                cb.Checked += (_, _) => d.IsChecked = true;
                cb.Unchecked += (_, _) => d.IsChecked = false;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(cb);
                var mid = Stack(Text(d.Title, Fs.BodySmall, true), Caption(d.Sub));
                Grid.SetColumn(mid, 1);
                g.Children.Add(mid);
                var pill = new Pill { Text = d.StateText, Tone = d.InUse ? PillTone.Success : d.IsOld ? PillTone.Caution : PillTone.Neutral };
                Grid.SetColumn(pill, 2);
                g.Children.Add(pill);
                panel.Children.Add(Card(g, new Thickness(0, 4, 0, 0), new Thickness(12, 8, 12, 8)));
            }
            _driverHost.Content = panel;
            FadeIn(panel);
        }
        catch (Exception e)
        {
            _driverHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }
    }

    /// <summary>v1.6.0：驱动还原并入这里（原在工具中心），装回之前「备份全部驱动」导出的文件夹；先建议创建还原点。</summary>
    private async Task RestoreDriversAsync()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择之前备份的驱动文件夹" };
        if (d.ShowDialog() != true) return;
        if (!await Shell.Dialogs.ConfirmAsync("驱动还原", $"将把「{d.FolderName}」里的全部驱动安装到系统中。请确认这些驱动来自本机之前的备份。\n建议先点「创建还原点」。继续吗？", "开始还原")) return;
        if (_console.IsRunning) return;
        _console.Begin("驱动还原", false);
        try { _console.End(true, await SystemExtras.RestoreDriversAsync(d.FolderName, l => Shell.RunOnUi(() => _console.Append(l)))); }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task BackupDriversAsync()
    {
        if (Busy()) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择驱动备份保存位置（建议放在非系统盘）" };
        if (dlg.ShowDialog() != true) return;
        var folder = Path.Combine(dlg.FolderName, $"驱动备份_{DateTime.Now:yyyyMMdd_HHmm}");
        var ct = _console.Begin("备份驱动");
        try
        {
            var msg = await MaintenanceService.BackupDriversAsync(folder, _console.Append, ct);
            _console.End(!msg.Contains("失败"), msg);
            if (!msg.Contains("失败")) Shell.Toast.Success("驱动备份", msg, "打开文件夹", () => { ProcessRunner.ShellOpen(folder); return Task.CompletedTask; });
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task DeleteDriversAsync()
    {
        if (Busy()) return;
        var chosen = _drivers.Where(d => d.IsChecked && !d.InUse).ToList();
        if (chosen.Count == 0) { Shell.Toast.Info("删除旧驱动", "请先「读取驱动列表」并勾选要删除的驱动。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("删除旧驱动", $"将删除 {chosen.Count} 个未在使用的驱动包。\n建议先「备份全部驱动」。删除后无法撤销，确定继续吗？", "删除", danger: true)) return;
        var ct = _console.Begin($"删除 {chosen.Count} 个旧驱动包");
        try
        {
            var (ok, fail) = await MaintenanceService.DeleteDriversAsync(chosen, _console.Append, ct);
            _console.End(fail == 0, $"成功 {ok} 个，失败 {fail} 个");
            await LoadDriversAsync();
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }

    private async Task LoadUpdatesAsync()
    {
        _updateHost.Content = Skeleton.CardList(3, 48);
        try
        {
            var list = await MaintenanceService.LoadUpdatesAsync();
            if (list.Count == 0) { _updateHost.Content = new EmptyState { Glyph = Glyphs.Sync, Title = "没有读取到已安装的更新" }; return; }
            var panel = new StackPanel();
            panel.Children.Add(Caption($"共 {list.Count} 个（来自 Get-HotFix）。" + (MaintenanceService.IsRebootPending() ? "  ⚠ 有更新等待重启后完成安装。" : "")));
            foreach (var u in list)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Stack(Text(u.Id, Fs.BodySmall, true), Caption($"{u.Description} · 安装于 {(u.InstalledOn.Length > 0 ? u.InstalledOn : "未知")}")));
                var b = Btn("卸载", Glyphs.Delete, async () =>
                {
                    if (await Shell.Dialogs.ConfirmAsync("卸载更新", $"将使用系统自带的 wusa 卸载 {u.Id}，系统会再弹出一次确认。\n卸载安全更新会降低安全性，确定继续吗？", "继续", danger: true))
                        MaintenanceService.UninstallUpdate(u);
                });
                Grid.SetColumn(b, 1);
                g.Children.Add(b);
                panel.Children.Add(Card(g, new Thickness(0, 4, 0, 0), new Thickness(12, 8, 12, 8)));
            }
            _updateHost.Content = panel;
            FadeIn(panel);
        }
        catch (Exception e)
        {
            _updateHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }
    }

    private static CleanupItem WuItem() => CleanupService.CreateItems().First(i => i.Id == "wu_cache");

    private async Task ScanWuCacheAsync()
    {
        var item = WuItem();
        await CleanupService.ScanAsync(item);
        _wuDesc.Text = $"当前大小：{SystemInfoService.FormatBytes(Math.Max(0, item.Size))}（{item.FileCount} 个文件，实测）";
    }

    private async Task CleanWuCacheAsync()
    {
        if (!await Shell.Dialogs.ConfirmAsync("清理更新缓存", "会临时停止 Windows 更新相关服务，删除已下载的更新安装包，完成后自动恢复服务。\n正在下载的更新需要重新下载。", "清理")) return;
        var item = WuItem();
        await CleanupService.ScanAsync(item);
        var freed = await CleanupService.CleanAsync(item);
        Tweaks.HistoryService.Add(new Tweaks.HistoryEntry { Kind = "oneway", Title = "清理 Windows 更新缓存", FromLabel = "—", ToLabel = $"释放 {SystemInfoService.FormatBytes(freed)}" });
        _wuDesc.Text = $"已释放 {SystemInfoService.FormatBytes(freed)}";
        Shell.Toast.Success("更新缓存", $"已释放 {SystemInfoService.FormatBytes(freed)}");
    }

    private void RefreshPower()
    {
        _suppress = true;
        var hib = MaintenanceService.IsHibernateEnabled();
        _hibToggle.IsChecked = hib == true;
        var hsize = MaintenanceService.SystemFileSize("hiberfil.sys");
        _hibDesc.Text = (hib == null ? "状态无法读取" : hib.Value ? "已开启" : "已关闭") +
                        (hsize is { } s ? $" · hiberfil.sys 当前占用 {SystemInfoService.FormatBytes(s)}" : hib == true ? " · hiberfil.sys 大小无法读取" : "") +
                        "。关闭可释放 C 盘空间，但「快速启动」也会失效。";
        _suppress = false;

        _ = Task.Run(MaintenanceService.ReadPageFile).ContinueWith(t =>
        {
            if (t.IsFaulted) { Shell.RunOnUi(() => _pageDesc.Text = "无法读取"); return; }
            var p = t.Result;
            var files = p.Files.Count == 0 ? "未配置页面文件（或无法读取）"
                : string.Join("；", p.Files.Select(f => $"{f.Name} 已分配 {f.AllocatedMb} MB，当前使用 {f.CurrentMb} MB，峰值 {f.PeakMb} MB"));
            Shell.RunOnUi(() => _pageDesc.Text = (p.AutoManaged == true ? "系统自动管理" : p.AutoManaged == false ? "手动设置" : "管理方式无法读取") + " · " + files);
        });
    }

    private async Task ToggleHibernateAsync(bool on)
    {
        if (_suppress) return;
        try
        {
            await MaintenanceService.SetHibernateAsync(on);
            Shell.Toast.Success("休眠", on ? "已开启休眠" : "已关闭休眠，可在操作历史中撤销");
        }
        catch (Exception e) { Shell.ShowError("休眠", e); }
        RefreshPower();
    }

    private async Task SetPageAutoAsync()
    {
        if (!await Shell.Dialogs.ConfirmAsync("虚拟内存", "将虚拟内存改为「自动管理所有驱动器的分页文件大小」，重启电脑后生效。", "确定")) return;
        await MaintenanceService.SetPageFileAutoAsync();
        Shell.Toast.Success("虚拟内存", "已改为系统自动管理，重启后生效");
        RefreshPower();
    }
}
