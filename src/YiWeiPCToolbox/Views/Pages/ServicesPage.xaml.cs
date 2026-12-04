using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Views.Pages;

public partial class ServicesPage : Page, IRefreshable, IHighlightable
{
    private List<ServiceItem> _items = new();
    private bool _loaded;
    private string? _pendingHighlight;

    public ServicesPage()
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
        Host.Content = Skeleton.CardList(6);
        Host.Visibility = Visibility.Visible;
        List.Visibility = Visibility.Collapsed;
        try
        {
            _items = (await ServiceOptimizer.LoadAsync()).OrderByDescending(i => i.IsInstalled).ToList();
        }
        catch (Exception e)
        {
            Shell.ShowError("读取服务", e);
        }
        List.ItemsSource = _items;
        Host.Visibility = Visibility.Collapsed;
        List.Visibility = Visibility.Visible;
        if (_pendingHighlight != null) Highlight(_pendingHighlight);
    }

    public void Highlight(string id)
    {
        var item = _items.FirstOrDefault(i => i.Name.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (item == null)
        {
            _pendingHighlight = id;
            return;
        }
        _pendingHighlight = null;
        if (List.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe) fe.BringIntoView();
        item.IsSelected = true;
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() => item.IsSelected = false));
    }

    private async void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox cb || cb.DataContext is not ServiceItem item) return;
        if (!cb.IsLoaded || !(cb.IsDropDownOpen || cb.IsKeyboardFocusWithin)) return;
        var mode = ServiceOptimizer.ModeFromIndex(cb.SelectedIndex);
        if (mode == item.Mode || mode == StartMode.Unknown) return;
        await ChangeAsync(item, mode, cb);
    }

    private async Task ChangeAsync(ServiceItem item, StartMode mode, ComboBox? cb = null)
    {
        if (item.Risk == RiskLevel.Risky && mode == StartMode.Disabled &&
            !await Shell.Dialogs.ConfirmAsync($"禁用「{item.Title}」？", item.Impact, "仍然禁用", "取消", danger: true))
        {
            cb?.SetCurrentValue(ComboBox.SelectedIndexProperty, item.ModeIndex);
            return;
        }
        item.IsBusy = true;
        try
        {
            await ServiceOptimizer.SetModeAsync(item, mode);
            Shell.Toast.Success("服务优化", $"「{item.Title}」已设为{ServiceOptimizer.ModeText(mode)}");
        }
        catch (Exception ex)
        {
            Shell.ShowError("服务优化", ex);
        }
        finally
        {
            item.IsBusy = false;
            cb?.SetCurrentValue(ComboBox.SelectedIndexProperty, item.ModeIndex);
        }
    }

    private async void OnRestoreOne(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ServiceItem item) await ChangeAsync(item, item.Def.Default);
    }

    private async void OnApplySuggested(object sender, RoutedEventArgs e)
    {
        var todo = _items.Where(i => i.IsInstalled && i.Risk == RiskLevel.Safe && i.Mode != i.Def.Suggested).ToList();
        await BatchAsync("应用服务建议", todo, i => i.Def.Suggested);
    }

    private async void OnRestoreAll(object sender, RoutedEventArgs e)
    {
        var todo = _items.Where(i => i.IsInstalled && i.Mode != i.Def.Default).ToList();
        await BatchAsync("服务全部还原默认", todo, i => i.Def.Default);
    }

    private async Task BatchAsync(string title, List<ServiceItem> todo, Func<ServiceItem, StartMode> target)
    {
        if (todo.Count == 0)
        {
            Shell.Toast.Info(title, "没有需要修改的服务。");
            return;
        }
        var lines = string.Join("\n", todo.Select(i => $"• {i.Title}：{ServiceOptimizer.ModeText(i.Mode)} → {ServiceOptimizer.ModeText(target(i))}"));
        if (!await Shell.Dialogs.ConfirmAsync(title, $"将修改以下 {todo.Count} 个服务的启动类型：\n\n{lines}\n\n所有修改都可以在「操作历史」中撤销。", "应用"))
            return;
        var ok = 0;
        foreach (var i in todo)
        {
            i.IsBusy = true;
            try
            {
                await ServiceOptimizer.SetModeAsync(i, target(i));
                ok++;
            }
            catch (Exception ex)
            {
                Shell.ShowError(i.Title, ex);
            }
            finally
            {
                i.IsBusy = false;
            }
        }
        Shell.Toast.Success(title, $"已修改 {ok} 个服务，部分服务重启后才会完全停止。");
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();
}
