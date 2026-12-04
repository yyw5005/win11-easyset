using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class CleanupPage : Page
{
    private readonly List<CleanupItem> _items = CleanupService.CreateItems();
    private bool _busy, _scanned;

    public CleanupPage()
    {
        InitializeComponent();
        foreach (var i in _items) i.IsChecked = i.DefaultChecked;
        List.ItemsSource = _items;
    }

    private void UpdateTotal()
    {
        var total = _items.Where(i => i.IsChecked && i.Size > 0).Sum(i => i.Size);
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
        await Task.WhenAll(_items.Select(i => CleanupService.ScanAsync(i)));
        _scanned = true;
        _busy = false;
        HintText.Text = $"扫描完成 · 共发现 {SystemInfoService.FormatBytes(_items.Where(i => i.Size > 0).Sum(i => i.Size))} 可清理内容";
        UpdateTotal();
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
        Shell.Toast.Success("磁盘清理", $"共释放 {SystemInfoService.FormatBytes(freed)}");
        UpdateTotal();
    }
}
