using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class StartupPage : Page, IRefreshable
{
    private List<StartupItem> _all = new();
    private bool _loaded;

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
            _all = (await StartupService.LoadAsync(ShowMsTasks.IsChecked == true))
                .OrderByDescending(i => i.Enabled).ThenBy(i => i.Kind).ThenBy(i => i.Name).ToList();
        }
        catch (Exception e)
        {
            Shell.ShowError("读取启动项", e);
            _all = new();
        }
        Apply();
    }

    private void Apply()
    {
        var q = FilterBox.Text?.Trim() ?? "";
        var items = string.IsNullOrEmpty(q)
            ? _all
            : _all.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Command.Contains(q, StringComparison.OrdinalIgnoreCase)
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

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton ts || ts.DataContext is not StartupItem item) return;
        var desired = ts.IsChecked == true;
        item.IsBusy = true;
        try
        {
            await StartupService.SetEnabledAsync(item, desired);
            Shell.Toast.Success("启动项", $"已{(desired ? "启用" : "禁用")}「{item.Name}」");
            EnabledCount.Text = _all.Count(i => i.Enabled).ToString();
            DisabledCount.Text = _all.Count(i => !i.Enabled).ToString();
        }
        catch (Exception ex)
        {
            Shell.ShowError("启动项", ex);
        }
        finally
        {
            item.IsBusy = false;
            ts.SetCurrentValue(ToggleButton.IsCheckedProperty, item.Enabled);
        }
    }

    private void OnOpenLocation(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not StartupItem item) return;
        try { StartupService.OpenLocation(item); }
        catch (Exception ex) { Shell.ShowError("打开位置", ex); }
    }
}
