using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using ContextMenuService = YiWeiPCToolbox.Services.ContextMenuService;

namespace YiWeiPCToolbox.Views.Pages;

public partial class ContextMenuPage : Page, IRefreshable
{
    private List<ContextMenuEntry> _all = new();
    private bool _loaded;

    public ContextMenuPage()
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
        Host.Content = Skeleton.CardList(6, 64);
        Host.Visibility = Visibility.Visible;
        List.Visibility = Visibility.Collapsed;
        try { _all = await ContextMenuService.LoadAsync(); }
        catch (Exception e) { Shell.ShowError("读取右键菜单", e); _all = new(); }
        Apply();
    }

    private void Apply()
    {
        if (KindBox == null || List == null || Host == null || FilterBox == null) return;
        var q = FilterBox.Text?.Trim() ?? "";
        var items = _all.Where(e => KindBox.SelectedIndex switch
            {
                1 => e.Kind == MenuEntryKind.Verb,
                2 => e.Kind == MenuEntryKind.Handler,
                3 => !e.Enabled,
                _ => true,
            })
            .Where(e => q.Length == 0 || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Location.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || e.Detail.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (items.Count == 0)
        {
            Host.Content = new EmptyState { Glyph = Glyphs.BulletedList, Title = "没有匹配的菜单项", Description = "换个关键词或筛选条件试试。" };
            Host.Visibility = Visibility.Visible;
            List.Visibility = Visibility.Collapsed;
            return;
        }
        List.ItemsSource = items;
        Host.Visibility = Visibility.Collapsed;
        List.Visibility = Visibility.Visible;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Apply();
    private void OnKindChanged(object sender, SelectionChangedEventArgs e) => Apply();
    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void OnClassicMenu(object sender, RoutedEventArgs e) => Shell.Navigate(typeof(ExplorerPage), "explorer.classic_context_menu");

    private async void OnRestartExplorer(object sender, RoutedEventArgs e)
    {
        try { await SystemActions.RestartExplorerAsync(); }
        catch (Exception ex) { Shell.ShowError("重启资源管理器", ex); }
    }

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton ts || ts.DataContext is not ContextMenuEntry entry) return;
        var desired = ts.IsChecked == true;
        entry.IsBusy = true;
        try
        {
            await ContextMenuService.SetEnabledAsync(entry, desired);
            Shell.Toast.Success("右键菜单", $"已{(desired ? "恢复" : "隐藏")}「{entry.Name}」", "重启资源管理器", SystemActions.RestartExplorerAsync);
            if (entry.Kind == MenuEntryKind.Handler)
            {
                // 外壳扩展按 CLSID 生效，同步其它位置的同一扩展
                foreach (var other in _all.Where(o => o.Clsid != null && string.Equals(o.Clsid, entry.Clsid, StringComparison.OrdinalIgnoreCase)))
                    other.Enabled = desired;
            }
        }
        catch (Exception ex)
        {
            Shell.ShowError("右键菜单", ex);
        }
        finally
        {
            entry.IsBusy = false;
            ts.SetCurrentValue(ToggleButton.IsCheckedProperty, entry.Enabled);
        }
    }
}
