using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

public partial class UninstallPage : Page
{
    private List<InstalledProgram> _all = new();
    private bool _loaded, _busy;
    private CancellationTokenSource? _measureCts;

    public UninstallPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await LoadAsync();
        };
    }

    private async Task LoadAsync()
    {
        Host.Content = Skeleton.CardList(6, 60);
        List.Visibility = Visibility.Collapsed;
        try
        {
            var win32Task = UninstallService.LoadWin32Async();
            List<InstalledProgram> store;
            try { store = await UninstallService.LoadStoreAsync(); }
            catch (Exception e)
            {
                store = new();
                Logger.Warn("读取应用商店应用失败：" + e.Message);
            }
            var win32 = await win32Task;
            _all = win32.Concat(store).ToList();
            Win32Count.Text = win32.Count.ToString();
            StoreCount.Text = store.Count.ToString();
            TotalSize.Text = SystemInfoService.FormatBytes(win32.Sum(p => p.EffectiveSize));
            StartMeasure(win32);
            BrokenCount.Text = win32.Count(p => p.IsBroken).ToString();
            ApplyFilter();
            if (_all.Count == 0)
            {
                Host.Content = new EmptyState { Glyph = Glyphs.Package, Title = "没有读取到已安装的程序", Description = "可能是权限不足，请以管理员身份运行后点击「刷新列表」。" };
            }
            else
            {
                Host.Content = null;
                List.Visibility = Visibility.Visible;
                UiKit.FadeIn(List);
            }
        }
        catch (Exception e)
        {
            Host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }
    }

    /// <summary>v1.7.0：后台实测安装目录大小，测完一个更新一个；合计每秒最多刷新一次。离开页面不取消（测完即止），刷新列表时取消上一轮。</summary>
    private void StartMeasure(List<InstalledProgram> win32)
    {
        _measureCts?.Cancel();
        var cts = _measureCts = new CancellationTokenSource();
        var last = DateTime.MinValue;
        _ = UninstallService.MeasureSizesAsync(win32, _ =>
        {
            if ((DateTime.Now - last).TotalMilliseconds < 1000) return;
            last = DateTime.Now;
            Shell.RunOnUi(() => { if (!cts.IsCancellationRequested) TotalSize.Text = SystemInfoService.FormatBytes(win32.Sum(p => p.EffectiveSize)); });
        }, cts.Token).ContinueWith(_ => Shell.RunOnUi(() =>
        {
            if (cts.IsCancellationRequested) return;
            TotalSize.Text = SystemInfoService.FormatBytes(win32.Sum(p => p.EffectiveSize));
            if (SortBox.SelectedIndex == 1) ApplyFilter();
        }), TaskScheduler.Default);
    }

    private IEnumerable<InstalledProgram> Filtered()
    {
        var q = FilterBox.Text?.Trim() ?? "";
        IEnumerable<InstalledProgram> src = ScopeBox.SelectedIndex switch
        {
            1 => _all.Where(p => !p.IsStoreApp),
            2 => _all.Where(p => p.IsStoreApp),
            3 => _all.Where(p => p.IsBroken),
            4 => _all.Where(p => p.InstallDate is { } d && d >= DateTime.Today.AddDays(-30)),
            _ => _all,
        };
        if (q.Length > 0) src = src.Where(p => Pinyin.Match(p.Name, q) || p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase));
        return SortBox.SelectedIndex switch
        {
            1 => src.OrderByDescending(p => p.EffectiveSize),
            2 => src.OrderByDescending(p => p.InstallDate ?? DateTime.MinValue),
            3 => src.OrderBy(p => p.Publisher, StringComparer.CurrentCulture).ThenBy(p => p.Name),
            _ => src.OrderBy(p => p.IsStoreApp).ThenBy(p => p.Name, StringComparer.CurrentCulture),
        };
    }

    private void ApplyFilter()
    {
        if (!IsInitialized || List == null) return;
        List.ItemsSource = Filtered().ToList();
        UpdateSelection();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();

    private void UpdateSelection()
    {
        var n = _all.Count(p => p.IsSelected);
        SelectedText.Text = n == 0 ? "未选择" : $"已选择 {n} 个";
        BatchButton.IsEnabled = n > 0 && !_busy;
    }

    private void OnItemCheck(object sender, RoutedEventArgs e) => UpdateSelection();

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        var on = SelectAll.IsChecked == true;
        foreach (var p in (List.ItemsSource as IEnumerable<InstalledProgram>) ?? Enumerable.Empty<InstalledProgram>()) p.IsSelected = on;
        UpdateSelection();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void OnUninstall(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not InstalledProgram p) return;
        if (p.IsBroken) { await ForceRemoveAsync(p); return; }
        if (!await Shell.Dialogs.ConfirmAsync("卸载软件", $"确定要卸载「{p.Name}」吗？\n\n将运行该软件自带的卸载程序。卸载完成后可扫描残留文件。", "开始卸载", danger: true)) return;
        await UninstallOneAsync(p, QuietBox.IsChecked == true, ScanAfterBox.IsChecked == true, null);
    }

    private async Task<bool> UninstallOneAsync(InstalledProgram p, bool quiet, bool scanAfter, OperationConsole? log)
    {
        p.IsBusy = true;
        try
        {
            void Report(string s)
            {
                Shell.RunOnUi(() => p.State = s);
                log?.Append($"[{p.Name}] {s}");
            }
            var removed = await UninstallService.UninstallAsync(p, quiet && p.HasQuiet, Report);
            Report(removed ? "已卸载" : "卸载信息仍在（可能已取消，或需要重启后才能完成）");
            if (removed)
            {
                _all.Remove(p);
                ApplyFilter();
            }
            if (scanAfter && !p.IsStoreApp) await ShowLeftoversAsync(p);
            return removed;
        }
        catch (Exception ex)
        {
            p.State = "失败：" + ex.Message;
            log?.Append($"[{p.Name}] 失败：{ex.Message}");
            if (log == null) Shell.ShowError(p.Name, ex);
            return false;
        }
        finally
        {
            p.IsBusy = false;
        }
    }

    private async void OnBatchUninstall(object sender, RoutedEventArgs e)
    {
        var selected = _all.Where(p => p.IsSelected).ToList();
        if (selected.Count == 0) return;
        var quiet = QuietBox.IsChecked == true;
        var msg = $"将依次卸载 {selected.Count} 个程序：\n\n{string.Join("\n", selected.Take(12).Select(p => "• " + p.Name))}{(selected.Count > 12 ? "\n…" : "")}\n\n" +
                  (quiet ? "支持静默卸载的程序会自动完成，其余程序仍会弹出卸载向导。" : "每个程序都会弹出自己的卸载向导，请逐个完成。");
        if (!await Shell.Dialogs.ConfirmAsync("批量卸载", msg, "开始卸载", danger: true)) return;

        _busy = true;
        UpdateSelection();
        var ct = Console.Begin($"批量卸载 {selected.Count} 个程序");
        var ok = 0;
        var removed = new List<InstalledProgram>();
        foreach (var p in selected)
        {
            if (ct.IsCancellationRequested) { Console.Append("已取消剩余的卸载。"); break; }
            if (p.IsBroken) { Console.Append($"[{p.Name}] 卸载程序已丢失，已跳过（请单独使用「强制删除」）"); continue; }
            Console.Append($"开始卸载：{p.Name}");
            if (await UninstallOneAsync(p, quiet, false, Console)) { ok++; removed.Add(p); }
            p.IsSelected = false;
        }
        Console.End(ok == selected.Count, $"完成：成功 {ok} 个，共 {selected.Count} 个");
        _busy = false;
        UpdateSelection();
        if (ScanAfterBox.IsChecked == true)
            foreach (var p in removed.Where(p => !p.IsStoreApp)) await ShowLeftoversAsync(p);
    }

    /// <summary>导出当前列表（筛选后的结果）为 CSV 或 HTML（v1.6.0）。</summary>
    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出已安装软件列表", FileName = $"已安装软件_{DateTime.Now:yyyyMMdd}", Filter = "网页表格 (*.html)|*.html|Excel 可打开的表格 (*.csv)|*.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var items = Filtered().ToList();
            UninstallService.ExportList(items, dlg.FileName);
            Shell.Toast.Success("已导出", $"{items.Count} 个软件已导出到 {dlg.FileName}");
        }
        catch (Exception ex) { Shell.ShowError("导出列表", ex); }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not InstalledProgram p) return;
        var menu = new ContextMenu { PlacementTarget = fe };
        void Add(string header, string glyph, Func<Task> act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, Icon = UiKit.Icon(glyph), IsEnabled = enabled };
            mi.Click += async (_, _) =>
            {
                try { await act(); }
                catch (Exception ex) { Shell.ShowError(header, ex); }
            };
            menu.Items.Add(mi);
        }
        Add("静默卸载", Glyphs.Delete, async () =>
        {
            if (await Shell.Dialogs.ConfirmAsync("静默卸载", $"将不弹窗直接卸载「{p.Name}」。确定吗？", "卸载", danger: true))
                await UninstallOneAsync(p, true, ScanAfterBox.IsChecked == true, null);
        }, p.HasQuiet && !p.IsStoreApp);
        Add("扫描残留", Glyphs.Search, () => ShowLeftoversAsync(p), !p.IsStoreApp);
        Add("强制删除（卸载程序损坏时使用）", Glyphs.Warning, () => ForceRemoveAsync(p), !p.IsStoreApp);
        menu.Items.Add(new Separator());
        Add("打开安装目录", Glyphs.FolderOpen, () => { UninstallService.OpenFolder(p.InstallLocation); return Task.CompletedTask; },
            !string.IsNullOrEmpty(p.InstallLocation));
        Add("在注册表中定位", Glyphs.Code, () => { UninstallService.OpenInRegedit(p.RegistryKey); return Task.CompletedTask; }, p.RegistryKey.Length > 0);
        Add("打开官网", Glyphs.Globe, () => { ProcessRunner.ShellOpen(p.HomeUrl); return Task.CompletedTask; }, p.HomeUrl.Length > 0);
        Add("在线搜索这个软件", Glyphs.Search, () =>
        {
            ProcessRunner.ShellOpen("https://cn.bing.com/search?q=" + Uri.EscapeDataString(p.Name + (p.Publisher.Length > 0 ? " " + p.Publisher : "")));
            return Task.CompletedTask;
        });
        Add("复制卸载命令", Glyphs.Copy, () =>
        {
            Clipboard.SetText(p.UninstallString.Length > 0 ? p.UninstallString : p.QuietUninstallString);
            Shell.Toast.Success("已复制", "卸载命令已复制到剪贴板");
            return Task.CompletedTask;
        }, p.UninstallString.Length + p.QuietUninstallString.Length > 0);
        menu.IsOpen = true;
    }

    private async Task ForceRemoveAsync(InstalledProgram p)
    {
        if (!await Shell.Dialogs.ConfirmAsync("强制删除",
                $"「{p.Name}」将不运行卸载程序，直接：\n1. 删除它在「已安装程序」中的登记信息（会先导出 .reg 备份，可在操作历史撤销）；\n2. 扫描残留的文件夹和注册表，由你确认后删除。\n\n只在正常卸载失败或卸载程序已丢失时使用。",
                "强制删除", danger: true)) return;
        try
        {
            // 先扫描（需要登记信息里的安装目录），再删除登记
            var leftovers = await UninstallService.ScanLeftoversAsync(p);
            await UninstallService.ForceRemoveEntryAsync(p);
            _all.Remove(p);
            ApplyFilter();
            Shell.Toast.Success("强制删除", $"已删除「{p.Name}」的登记信息。");
            leftovers.RemoveAll(l => l.IsRegistry && string.Equals(l.Path, p.RegistryKey, StringComparison.OrdinalIgnoreCase));
            await ReviewLeftoversAsync(p.Name, leftovers);
        }
        catch (Exception ex)
        {
            Shell.ShowError("强制删除", ex);
        }
    }

    private async Task ShowLeftoversAsync(InstalledProgram p)
    {
        p.State = "正在扫描残留…";
        try
        {
            var list = await UninstallService.ScanLeftoversAsync(p);
            // 程序仍安装时，不建议删除安装目录与卸载信息
            if (RegistryHelper.KeyExists(p.RegistryKey))
                foreach (var l in list) l.IsChecked = false;
            p.State = list.Count == 0 ? "未发现残留" : $"发现 {list.Count} 项可能的残留";
            await ReviewLeftoversAsync(p.Name, list, RegistryHelper.KeyExists(p.RegistryKey));
        }
        catch (Exception ex)
        {
            p.State = "";
            Shell.ShowError("扫描残留", ex);
        }
    }

    private static async Task ReviewLeftoversAsync(string appName, List<Leftover> list, bool stillInstalled = false)
    {
        if (list.Count == 0)
        {
            Shell.Toast.Success("残留扫描", $"没有发现「{appName}」的残留。");
            return;
        }
        var root = new StackPanel { MinWidth = 600, MaxWidth = 720 };
        root.Children.Add(UiKit.Caption(stillInstalled
            ? "⚠ 该程序仍处于安装状态，以下项目可能正在使用，默认不勾选。"
            : "以下是按名称在常见位置找到的可能残留。可信度「高」的已默认勾选；「中」需要你自己判断。\n注册表会先导出 .reg 备份（可在操作历史撤销），文件夹会移入回收站。"));
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var l in list)
        {
            var cb = new System.Windows.Controls.CheckBox { IsChecked = l.IsChecked, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            cb.Checked += (_, _) => l.IsChecked = true;
            cb.Unchecked += (_, _) => l.IsChecked = false;
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(cb);
            var info = UiKit.Stack(UiKit.Text(l.Path, Fs.BodySmall, false, wrap: true), UiKit.Caption($"{l.KindText} · {l.Reason}{(l.IsRegistry ? "" : " · " + l.SizeText)}"));
            Grid.SetColumn(info, 1);
            g.Children.Add(info);
            var pill = new Pill { Text = "可信度 " + l.Confidence, Tone = l.Confidence == "高" ? PillTone.Success : PillTone.Caution, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(pill, 2);
            g.Children.Add(pill);
            panel.Children.Add(g);
        }
        root.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var r = await Shell.Dialogs.ShowAsync($"「{appName}」的残留", root, "删除所选", "关闭");
        if (r != ContentDialogResult.Primary) return;
        var chosen = list.Where(l => l.IsChecked).ToList();
        if (chosen.Count == 0) return;
        var (ok, errors) = await UninstallService.DeleteLeftoversAsync(appName, chosen);
        if (errors.Count > 0) Shell.Toast.Warning("清理残留", $"成功 {ok} 项，失败 {errors.Count} 项：\n{string.Join("\n", errors.Take(3))}");
        else Shell.Toast.Success("清理残留", $"已清理 {ok} 项。注册表已备份，可在「操作历史」中撤销；文件夹在回收站中。");
    }
}
