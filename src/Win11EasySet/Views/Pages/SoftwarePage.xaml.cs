using System.Windows;
using System.Windows.Controls;
using Win11EasySet.Services;

namespace Win11EasySet.Views.Pages;

public partial class SoftwarePage : Page, IRefreshable, IHighlightable
{
    private bool _loaded;

    public SoftwarePage()
    {
        InitializeComponent();
        Groups.ItemsSource = WingetService.Catalog.GroupBy(s => s.Category).ToList();
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await RefreshAsync();
        };
    }

    public async Task RefreshAsync()
    {
        if (!WingetService.IsAvailable)
        {
            NoWingetBar.IsOpen = true;
            StatusText.Text = "winget 不可用，无法安装或检测软件。";
            foreach (var s in WingetService.Catalog) s.Installed = null;
            return;
        }
        NoWingetBar.IsOpen = false;
        StatusText.Text = "正在通过 winget 检测已安装的软件（首次可能需要 10~30 秒）…";
        foreach (var s in WingetService.Catalog) s.Installed = null;
        try
        {
            var ids = await WingetService.GetInstalledIdsAsync();
            foreach (var s in WingetService.Catalog) s.Installed = ids.Contains(s.Id);
            StatusText.Text = $"已安装 {WingetService.Catalog.Count(s => s.Installed == true)} / {WingetService.Catalog.Count} 款。安装过程静默进行，请勿关闭本程序。";
        }
        catch (Exception e)
        {
            StatusText.Text = "检测失败：" + e.Message;
        }
    }

    public void Highlight(string id)
    {
        var item = WingetService.Catalog.FirstOrDefault(s => s.Id == id);
        if (item == null) return;
        item.IsSelected = true;
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() => item.IsSelected = false));
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void OnOpenStore(object sender, RoutedEventArgs e)
    {
        try { WingetService.OpenAppInstallerInStore(); }
        catch (Exception ex) { Shell.ShowError("打开商店", ex); }
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SoftwareItem item) return;
        if (!WingetService.IsAvailable)
        {
            NoWingetBar.IsOpen = true;
            return;
        }
        var uninstall = item.Installed == true;
        if (uninstall && !await Shell.Dialogs.ConfirmAsync("卸载软件", $"确定要卸载「{item.Name}」吗？", "卸载", danger: true)) return;

        item.IsBusy = true;
        item.Progress = uninstall ? "正在卸载…" : "正在下载并安装…";
        try
        {
            void Report(string line) => Dispatcher.BeginInvoke(() => item.Progress = line);
            if (uninstall) await WingetService.UninstallAsync(item, Report);
            else await WingetService.InstallAsync(item, Report);
            item.Installed = !uninstall;
            item.Progress = uninstall ? "已卸载" : "安装完成";
            Shell.Toast.Success("常用软件", $"{item.Name} {(uninstall ? "已卸载" : "安装完成")}");
        }
        catch (Exception ex)
        {
            item.Progress = "失败";
            Shell.ShowError(item.Name, ex);
        }
        finally
        {
            item.IsBusy = false;
        }
    }
}
