using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class AppsPage : Page, IRefreshable
{
    private List<AppxItem> _all = new();
    private bool _loaded, _busy;

    public AppsPage()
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
        Host.Content = Skeleton.CardList(7, 60);
        Host.Visibility = Visibility.Visible;
        List.Visibility = Visibility.Collapsed;
        try
        {
            _all = await AppxService.LoadAsync();
        }
        catch (Exception e)
        {
            Shell.ShowError("读取应用列表", e);
            _all = new();
        }
        Apply();
    }

    private void Apply()
    {
        var q = FilterBox.Text?.Trim() ?? "";
        var items = _all.Where(a => ShowProtected.IsChecked == true || !a.IsProtected)
            .Where(a => q.Length == 0 || a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        SummaryText.Text = $"共 {_all.Count} 个应用，其中 {_all.Count(a => a.IsProtected)} 个为受保护的系统组件，{_all.Count(a => a.IsCommonBloat)} 个为常见预装应用。" +
                           "卸载后可在 Microsoft Store 中重新安装。";
        if (items.Count == 0)
        {
            Host.Content = new EmptyState { Glyph = Glyphs.Package, Title = "没有匹配的应用", Description = "换个关键词，或勾选「显示受保护组件」。" };
            Host.Visibility = Visibility.Visible;
            List.Visibility = Visibility.Collapsed;
        }
        else
        {
            List.ItemsSource = items;
            Host.Visibility = Visibility.Collapsed;
            List.Visibility = Visibility.Visible;
        }
        UpdateButton();
    }

    private void UpdateButton()
    {
        var n = _all.Count(a => a.IsSelected);
        UninstallButton.Content = n > 0 ? $"卸载所选（{n}）" : "卸载所选";
        UninstallButton.IsEnabled = n > 0 && !_busy;
    }

    private void OnCheck(object sender, RoutedEventArgs e) => UpdateButton();
    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Apply();
    private void OnFilterClick(object sender, RoutedEventArgs e) => Apply();
    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void OnSelectBloat(object sender, RoutedEventArgs e)
    {
        foreach (var a in _all.Where(a => a.IsCommonBloat && !a.IsProtected)) a.IsSelected = true;
        UpdateButton();
    }

    private async void OnUninstall(object sender, RoutedEventArgs e)
    {
        var selected = _all.Where(a => a.IsSelected && !a.IsProtected).ToList();
        if (selected.Count == 0) return;
        var names = string.Join("、", selected.Take(12).Select(a => a.Title)) + (selected.Count > 12 ? $" 等 {selected.Count} 个" : "");
        var prov = RemoveProvisioned.IsChecked == true;
        if (!await Shell.Dialogs.ConfirmAsync("卸载应用", $"将为当前用户卸载：{names}。\n\n{(prov ? "同时移除预配包，新用户也不会再安装。\n\n" : "")}卸载的应用可以在 Microsoft Store 中重新安装，但应用数据会被删除。确定继续吗？",
                "卸载", "取消", danger: true))
            return;

        _busy = true;
        UpdateButton();
        var ok = 0;
        foreach (var a in selected)
        {
            a.State = "正在卸载…";
            try
            {
                await AppxService.UninstallAsync(a, prov);
                a.State = "已卸载";
                a.IsSelected = false;
                ok++;
            }
            catch (Exception ex)
            {
                a.State = "失败";
                Shell.ShowError(a.Title, ex);
            }
        }
        _busy = false;
        _all.RemoveAll(a => a.State == "已卸载");
        Shell.Toast.Success("预装应用", $"已卸载 {ok} 个应用。");
        Apply();
    }
}
