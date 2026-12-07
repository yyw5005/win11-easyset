using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;

namespace YiWeiPCToolbox.Views.Pages;

public partial class StartupPage : Page, IRefreshable
{
    private List<StartupItem> _all = new();
    private bool _loaded;
    private CancellationTokenSource? _signCts;

    public StartupPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await RefreshAsync();
        };
    }

    public async Task RefreshAsync()
    {
        Host.Content = Skeleton.CardList(5);
        Host.Visibility = Visibility.Visible;
        List.Visibility = Visibility.Collapsed;
        try
        {
            _all = (await StartupService.LoadAsync(ShowMsTasks.IsChecked == true, ShowServices.IsChecked == true))
                .OrderByDescending(i => i.Enabled).ThenBy(i => i.Kind).ThenBy(i => i.Name).ToList();
        }
        catch (Exception e)
        {
            Shell.ShowError("读取启动项", e);
            _all = new();
        }
        foreach (var i in _all) i.LockText = LockedSettings.IsLocked(i.LockKey) ? "系统已锁定" : "";
        Apply();
        _ = CheckSignaturesAsync(_all);
    }

    /// <summary>v1.7.0：后台检查每个启动项程序的数字签名，查完一起显示。</summary>
    private async Task CheckSignaturesAsync(List<StartupItem> items)
    {
        _signCts?.Cancel();
        var cts = _signCts = new CancellationTokenSource();
        var map = items.Where(i => i.Kind != StartupKind.RunOnce || i.Enabled)
            .ToDictionary(i => i, i => i.Kind == StartupKind.Folder ? i.Command : StartupService.ExtractExe(i.Command) ?? "");
        foreach (var i in map.Keys) i.SignText = "正在检查签名…";
        try
        {
            var res = await Authenticode.CheckAsync(map.Values.Where(v => v.Length > 0), cts.Token);
            if (cts.IsCancellationRequested) return;
            foreach (var (item, path) in map)
            {
                if (path.Length > 0 && res.TryGetValue(path, out var info)) { item.SignText = info.Text; item.SignTone = info.Tone; }
                else { item.SignText = "无法读取签名"; item.SignTone = PillTone.Neutral; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            foreach (var i in map.Keys) i.SignText = "";
            Logger.Warn("检查启动项签名失败：" + e.Message);
        }
    }

    private async void OnDelay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not StartupItem item) return;
        try
        {
            if (item.Kind == StartupKind.Service)
            {
                if (!await Shell.Dialogs.ConfirmAsync("延迟启动", $"把服务「{item.Name}」改为「自动（延迟启动）」？\n\n开机后系统会等其它自动服务启动完、大约 2 分钟后再启动它。可在操作历史撤销。", "改为延迟启动")) return;
                item.IsBusy = true;
                await StartupService.DelayAsync(item, 0);
                Shell.Toast.Success("延迟启动", $"「{item.Name}」已改为自动（延迟启动）");
                await RefreshAsync();
                return;
            }
            var box = new ComboBox { MinWidth = 160, SelectedIndex = 1 };
            foreach (var s in new[] { 15, 30, 60, 120, 300 }) box.Items.Add(new ComboBoxItem { Content = s < 60 ? $"{s} 秒" : $"{s / 60} 分钟", Tag = s });
            var panel = UiKit.Stack(
                UiKit.Text($"「{item.Name}」将不再随开机立即启动，改为登录后等一会儿再启动，让开机时先把桌面和常用程序准备好。", Fs.Body),
                UiKit.Caption("做法：在任务计划程序里建一个「登录时 + 延迟」的任务运行同一条命令，并按任务管理器的方式禁用原启动项（不删除）。可在操作历史里一键撤销。"),
                UiKit.FormField("登录后等待", box));
            panel.Children[1].SetValue(MarginProperty, new Thickness(0, 8, 0, 12));
            if (await Shell.Dialogs.ShowAsync("延迟启动", panel, "改为延迟启动") != Wpf.Ui.Controls.ContentDialogResult.Primary) return;
            var sec = (box.SelectedItem as ComboBoxItem)?.Tag is int v ? v : 30;
            item.IsBusy = true;
            await StartupService.DelayAsync(item, sec);
            Shell.Toast.Success("延迟启动", $"「{item.Name}」改为登录后 {(sec < 60 ? sec + " 秒" : sec / 60 + " 分钟")}再启动");
            await RefreshAsync();
        }
        catch (Exception ex) { Shell.ShowError("延迟启动", ex); }
        finally { item.IsBusy = false; }
    }

    private async void OnCancelDelay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not StartupItem item) return;
        item.IsBusy = true;
        try
        {
            var restored = await StartupService.CancelDelayAsync(item);
            Shell.Toast.Success("取消延迟", restored ? "已删除延迟任务，并恢复原来的启动项。" : "已删除延迟任务。没找到原来的记录，请在列表里手动重新启用原启动项。");
            await RefreshAsync();
        }
        catch (Exception ex) { Shell.ShowError("取消延迟", ex); }
        finally { item.IsBusy = false; }
    }

    private void Apply()
    {
        var q = FilterBox.Text?.Trim() ?? "";
        var state = StateFilter?.SelectedIndex ?? 0;
        var pool = state switch { 1 => _all.Where(i => i.Enabled).ToList(), 2 => _all.Where(i => !i.Enabled).ToList(), _ => _all };
        var items = string.IsNullOrEmpty(q)
            ? pool
            : pool.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Command.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || i.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        EnabledCount.Text = _all.Count(i => i.Enabled).ToString();
        DisabledCount.Text = _all.Count(i => !i.Enabled).ToString();
        if (items.Count == 0)
        {
            Host.Content = new EmptyState { Glyph = Glyphs.PowerButton, Title = _all.Count == 0 ? "没有找到启动项" : "没有匹配的启动项", Description = "开机启动非常干净，或者换个关键词试试。" };
            Host.Visibility = Visibility.Visible;
            List.Visibility = Visibility.Collapsed;
            return;
        }
        List.ItemsSource = items;
        Host.Visibility = Visibility.Collapsed;
        List.Visibility = Visibility.Visible;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Apply();

    private void OnStateFilterChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Apply(); }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton ts || ts.DataContext is not StartupItem item) return;
        await SetAsync(item, ts.IsChecked == true, ts);
    }

    /// <summary>
    /// v1.11.0：启用 / 禁用。成功后 Toast 带「撤销」；在「只看已启用 / 只看已禁用」里，状态变了的项淡出移走（修好即移除）。
    /// 系统拒绝（受保护的键 / 组策略 / 权限）时标注「系统已锁定」，不再弹错误框。
    /// </summary>
    private async Task SetAsync(StartupItem item, bool desired, ToggleButton? ts = null)
    {
        item.IsBusy = true;
        try
        {
            await StartupService.SetEnabledAsync(item, desired);
            LockedSettings.Clear(item.LockKey);
            item.LockText = "";
            Shell.Toast.Success("启动项", $"已{(desired ? "启用" : "禁用")}「{item.Name}」", "撤销", () => SetAsync(item, !desired));
            EnabledCount.Text = _all.Count(i => i.Enabled).ToString();
            DisabledCount.Text = _all.Count(i => !i.Enabled).ToString();
            var state = StateFilter.SelectedIndex;
            if ((state == 1 && !item.Enabled) || (state == 2 && item.Enabled))
            {
                var c = UiKit.ContainerOf(List, item);
                if (c != null) UiKit.CollapseThen(c, Apply); else Apply();
            }
            else if (state != 0) Apply();
        }
        catch (Exception ex) when (LockedSettings.IsLockError(ex))
        {
            LockedSettings.Mark(item.LockKey);
            item.LockText = "系统已锁定";
            Shell.Toast.Warning("启动项", $"「{item.Name}」{LockedSettings.ShortText}。可以在任务管理器的「启动应用」里手动更改。");
        }
        catch (Exception ex)
        {
            Shell.ShowError("启动项", ex);
        }
        finally
        {
            item.IsBusy = false;
            ts?.SetCurrentValue(ToggleButton.IsCheckedProperty, item.Enabled);
        }
    }

    private void OnOpenLocation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not StartupItem item) return;
        try { StartupService.OpenLocation(item); }
        catch (Exception ex) { Shell.ShowError("打开位置", ex); }
    }
}
