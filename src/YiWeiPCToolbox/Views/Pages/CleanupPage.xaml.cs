using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class CleanupPage : Page
{
    private readonly List<CleanupItem> _items = CleanupService.CreateItems();
    private bool _busy, _scanned;
    /// <summary>扫描徽章：扫描时光束旋转、按完成项数推进进度环（系统关闭动画效果时静止）。</summary>
    private readonly ScanBadge _badge = new(130);

    public CleanupPage()
    {
        InitializeComponent();
        foreach (var i in _items) i.IsChecked = i.DefaultChecked;
        List.ItemsSource = _items;
        _badge.SetScore(null, "未扫描");
        BadgeHost.Content = _badge;
    }

    private void UpdateTotal()
    {
        var total = _items.Where(i => i.IsChecked && i.Size > 0).Sum(i => i.Size);
        Motion.StopCountUp(TotalText);
        TotalText.Text = _scanned ? SystemInfoService.FormatBytes(total) : "—";
        CleanButton.IsEnabled = _scanned && !_busy && _items.Any(i => i.IsChecked);
        ScanButton.IsEnabled = !_busy;
    }

    private void OnCheck(object sender, RoutedEventArgs e) => UpdateTotal();

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        _busy = true;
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
        foreach (var i in selected)
        {
            HintText.Text = $"正在清理：{i.Title}…";
            try { freed += await CleanupService.CleanAsync(i); }
            catch (Exception ex) { Shell.ShowError(i.Title, ex); }
        }
        _busy = false;
        HintText.Text = $"清理完成，共释放 {SystemInfoService.FormatBytes(freed)}";
        _badge.SetProgress(100, "已清理");
        Shell.Toast.Success("磁盘清理", $"共释放 {SystemInfoService.FormatBytes(freed)}");
        UpdateTotal();
    }
}
