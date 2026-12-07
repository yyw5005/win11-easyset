using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class CleanupPage : Page
{
    private readonly List<CleanupItem> _items = CleanupService.CreateItems();
    /// <summary>v1.11.0：列表里显示的项目。清理干净的项淡出后从这里移除（修好即移除），重新扫描时恢复全部。</summary>
    private readonly ObservableCollection<CleanupItem> _visible = new();
    private bool _busy, _scanned;
    /// <summary>扫描徽章：扫描时光束旋转、按完成项数推进进度环（系统关闭动画效果时静止）。</summary>
    private readonly ScanBadge _badge = new(130);

    public CleanupPage()
    {
        InitializeComponent();
        foreach (var i in _items) { i.IsChecked = i.DefaultChecked; _visible.Add(i); }
        List.ItemsSource = _visible;
        _badge.SetScore(null, "未扫描");
        BadgeHost.Content = _badge;
    }

    private void UpdateTotal()
    {
        var total = _items.Where(i => i.IsChecked && i.Size > 0).Sum(i => i.Size);
        Motion.StopCountUp(TotalText);
        TotalText.Text = _scanned ? SystemInfoService.FormatBytes(total) : "未扫描";
        CleanButton.IsEnabled = _scanned && !_busy && _items.Any(i => i.IsChecked);
        ScanButton.IsEnabled = !_busy;
    }

    private void OnCheck(object sender, RoutedEventArgs e) => UpdateTotal();

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        _busy = true;
        // 重新扫描：之前清理干净而移除的项目重新显示
        if (_visible.Count != _items.Count) { _visible.Clear(); foreach (var i in _items) _visible.Add(i); }
        foreach (var i in _items) { i.Result = ""; i.IsError = false; }
        DoneHost.Content = null;
        UpdateTotal();
        HintText.Text = "正在扫描…";
        _badge.SetProgress(0, "扫描中");
        _badge.StartScan();
        var done = 0;
        await Task.WhenAll(_items.Select(async i =>
        {
            await CleanupService.ScanAsync(i);
            done++;
            _badge.SetProgress(done * 100.0 / _items.Count, $"已扫描 {done}/{_items.Count}");
        }));
        _badge.StopScan();
        _scanned = true;
        _busy = false;
        var found = _items.Where(i => i.Size > 0).Sum(i => i.Size);
        HintText.Text = $"扫描完成 · 共发现 {SystemInfoService.FormatBytes(found)} 可清理内容";
        _badge.SetProgress(100, "扫描完成");
        UpdateTotal();
        Motion.CountUpBytes(TotalText, _items.Where(i => i.IsChecked && i.Size > 0).Sum(i => i.Size));
    }

    private async void OnClean(object sender, RoutedEventArgs e)
    {
        var selected = _items.Where(i => i.IsChecked).ToList();
        if (selected.Count == 0) return;
        var warn = selected.Any(i => i.Id == "recycle") ? "\n\n注意：回收站中的文件清空后无法找回。" : "";
        if (!await Shell.Dialogs.ConfirmAsync("清理磁盘", $"将清理 {selected.Count} 个项目，预计释放 {TotalText.Text}。{warn}", "开始清理"))
            return;
        _busy = true;
        UpdateTotal();
        long freed = 0;
        int failed = 0, locked = 0;
        foreach (var i in selected)
        {
            HintText.Text = $"正在清理：{i.Title}…";
            i.IsError = false;
            try
            {
                freed += await CleanupService.CleanAsync(i);
                LockedSettings.Clear("clean:" + i.Id);
                if (i.Size == 0)
                {
                    // 修好即移除：清理干净的项淡出，下方的项上移
                    i.IsChecked = false;
                    var c = UiKit.ContainerOf(List, i);
                    if (c != null) UiKit.CollapseThen(c, () => { _visible.Remove(i); ShowDoneIfEmpty(); });
                    else _visible.Remove(i);
                }
                else if (i.Size > 0)
                    i.Result += $"，剩余 {SystemInfoService.FormatBytes(i.Size)} 正在被使用，已跳过";
            }
            catch (Exception ex) when (LockedSettings.IsLockError(ex))
            {
                locked++;
                LockedSettings.Mark("clean:" + i.Id);
                i.IsError = true;
                i.Result = LockedSettings.ShortText;
            }
            catch (Exception ex)
            {
                failed++;
                i.IsError = true;
                i.Result = "清理失败：" + ex.Message;
            }
        }
        _busy = false;
        HintText.Text = $"清理完成，共释放 {SystemInfoService.FormatBytes(freed)}" + (failed + locked > 0 ? $"；{failed + locked} 项未能清理，原因写在该项下面" : "");
        _badge.SetProgress(100, "已清理");
        if (failed + locked == 0) Shell.Toast.Success("磁盘清理", $"共释放 {SystemInfoService.FormatBytes(freed)}");
        else Shell.Toast.Warning("磁盘清理", $"共释放 {SystemInfoService.FormatBytes(freed)}，{failed + locked} 项未能清理（原因写在该项下面）");
        UpdateTotal();
    }

    private void ShowDoneIfEmpty()
    {
        UpdateTotal();
        if (_visible.Any(i => i.Size != 0)) return;
        DoneHost.Content = new EmptyState { Glyph = Glyphs.Broom, Title = "已经清理干净", Description = "可清理的项目都处理完了。过几天再来扫描一次，或去「C 盘瘦身」看看更大的空间。" };
    }
}
